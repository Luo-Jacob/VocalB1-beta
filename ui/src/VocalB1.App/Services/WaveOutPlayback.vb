Imports System.Buffers.Binary
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports VocalB1.Core.Abstractions

Namespace Services

    ''' <summary>
    ''' Zero-dependency Win32 <c>waveOut</c> streaming playback engine.
    ''' Supports 16/24/32-bit PCM & IEEE Float WAVs, instant seeking, and sample-accurate seamless looping.
    ''' </summary>
    Public NotInheritable Class WaveOutPlayback
        Implements IAudioPlayback, IDisposable

        Private Const WAVE_MAPPER As Integer = -1
        Private Const CALLBACK_NULL As Integer = 0
        Private Const WHDR_DONE As Integer = &H1
        Private Const BufferCount As Integer = 4
        Private Const BufferMs As Integer = 25

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WAVEFORMATEX
            Public wFormatTag As UShort
            Public nChannels As UShort
            Public nSamplesPerSec As UInteger
            Public nAvgBytesPerSec As UInteger
            Public nBlockAlign As UShort
            Public wBitsPerSample As UShort
            Public cbSize As UShort
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WAVEHDR
            Public lpData As IntPtr
            Public dwBufferLength As UInteger
            Public dwBytesRecorded As UInteger
            Public dwUser As IntPtr
            Public dwFlags As UInteger
            Public dwLoops As UInteger
            Public lpNext As IntPtr
            Public reserved As IntPtr
        End Structure

        <DllImport("winmm.dll")>
        Private Shared Function waveOutOpen(ByRef phwo As IntPtr, uDeviceID As Integer, ByRef pwfx As WAVEFORMATEX, dwCallback As IntPtr, dwInstance As IntPtr, fdwOpen As Integer) As Integer
        End Function

        <DllImport("winmm.dll")>
        Private Shared Function waveOutClose(hwo As IntPtr) As Integer
        End Function

        <DllImport("winmm.dll")>
        Private Shared Function waveOutReset(hwo As IntPtr) As Integer
        End Function

        <DllImport("winmm.dll")>
        Private Shared Function waveOutPrepareHeader(hwo As IntPtr, ByRef pwh As WAVEHDR, cbwh As Integer) As Integer
        End Function

        <DllImport("winmm.dll")>
        Private Shared Function waveOutUnprepareHeader(hwo As IntPtr, ByRef pwh As WAVEHDR, cbwh As Integer) As Integer
        End Function

        <DllImport("winmm.dll")>
        Private Shared Function waveOutWrite(hwo As IntPtr, ByRef pwh As WAVEHDR, cbwh As Integer) As Integer
        End Function

        Private ReadOnly _sync As New Object()
        Private _pcmBytes As Byte()
        Private _sampleRate As Integer = 44100
        Private _totalFrames As Integer
        Private _cursorFrame As Integer
        Private _playing As Boolean
        Private _stopRequested As Boolean
        Private _loopEnabled As Boolean
        Private _loopStartFrame As Integer
        Private _loopEndFrame As Integer
        Private _streamThread As Thread
        Private _hWaveOut As IntPtr = IntPtr.Zero

        Public ReadOnly Property IsPlaying As Boolean Implements IAudioPlayback.IsPlaying
            Get
                SyncLock _sync
                    Return _playing
                End SyncLock
            End Get
        End Property

        Public ReadOnly Property Position As TimeSpan Implements IAudioPlayback.Position
            Get
                SyncLock _sync
                    If _sampleRate <= 0 Then Return TimeSpan.Zero
                    Return TimeSpan.FromSeconds(CDbl(_cursorFrame) / CDbl(_sampleRate))
                End SyncLock
            End Get
        End Property

        Public Event PlaybackStopped As EventHandler Implements IAudioPlayback.PlaybackStopped

        Public Sub SetLoop(enabled As Boolean, startSeconds As Double, endSeconds As Double)
            SyncLock _sync
                _loopEnabled = enabled
                If _totalFrames > 0 AndAlso _sampleRate > 0 Then
                    _loopStartFrame = Math.Clamp(CInt(Math.Round(startSeconds * _sampleRate)), 0, Math.Max(0, _totalFrames - 1))
                    _loopEndFrame = Math.Clamp(CInt(Math.Round(endSeconds * _sampleRate)), _loopStartFrame + 1, _totalFrames)
                End If
            End SyncLock
        End Sub

        Public Sub Seek(position As TimeSpan)
            SyncLock _sync
                If _totalFrames <= 0 OrElse _sampleRate <= 0 Then Return
                _cursorFrame = Math.Clamp(CInt(Math.Round(position.TotalSeconds * _sampleRate)), 0, Math.Max(0, _totalFrames - 1))
            End SyncLock
        End Sub

        Public Sub Play(wavPath As String, start As TimeSpan) Implements IAudioPlayback.Play
            If Not File.Exists(wavPath) Then
                Throw New FileNotFoundException("找不到音频文件。", wavPath)
            End If

            [Stop](notifyStopped:=False)

            Dim pcm As Byte() = Nothing
            Dim sr As Integer = 44100
            Dim frames As Integer = 0
            DecodeWavToStereoPcm16(wavPath, pcm, sr, frames)
            If frames <= 0 Then
                RaiseEvent PlaybackStopped(Me, EventArgs.Empty)
                Return
            End If

            SyncLock _sync
                _pcmBytes = pcm
                _sampleRate = sr
                _totalFrames = frames
                _cursorFrame = Math.Clamp(CInt(Math.Round(start.TotalSeconds * sr)), 0, Math.Max(0, frames - 1))
                _stopRequested = False
                _playing = True
            End SyncLock

            _streamThread = New Thread(AddressOf StreamWorker) With {
                .IsBackground = True,
                .Name = "VocalB1.WaveOut"
            }
            _streamThread.Start()
        End Sub

        Public Sub [Stop]() Implements IAudioPlayback.Stop
            [Stop](notifyStopped:=True)
        End Sub

        Private Sub [Stop](notifyStopped As Boolean)
            Dim t As Thread = Nothing
            SyncLock _sync
                _stopRequested = True
                _playing = False
                t = _streamThread
                _streamThread = Nothing
                If _hWaveOut <> IntPtr.Zero Then
                    Try
                        waveOutReset(_hWaveOut)
                    Catch
                    End Try
                End If
            End SyncLock

            If t IsNot Nothing AndAlso t IsNot Thread.CurrentThread Then
                t.Join(400)
            End If

            If notifyStopped Then
                RaiseEvent PlaybackStopped(Me, EventArgs.Empty)
            End If
        End Sub

        Private Sub StreamWorker()
            Dim sr As Integer
            SyncLock _sync
                sr = _sampleRate
            End SyncLock

            Dim wfx = New WAVEFORMATEX With {
                .wFormatTag = 1,
                .nChannels = 2,
                .nSamplesPerSec = CUInt(sr),
                .wBitsPerSample = 16,
                .nBlockAlign = 4,
                .nAvgBytesPerSec = CUInt(sr * 4),
                .cbSize = 0
            }

            Dim hwo As IntPtr = IntPtr.Zero
            Dim rc = waveOutOpen(hwo, WAVE_MAPPER, wfx, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL)
            If rc <> 0 OrElse hwo = IntPtr.Zero Then
                SyncLock _sync
                    _playing = False
                End SyncLock
                RaiseEvent PlaybackStopped(Me, EventArgs.Empty)
                Return
            End If

            SyncLock _sync
                _hWaveOut = hwo
            End SyncLock

            Dim framesPerChunk = Math.Max(256, (sr * BufferMs) \ 1000)
            Dim bytesPerChunk = framesPerChunk * 4
            Dim bufs = New Byte(BufferCount - 1)() {}
            Dim pins = New GCHandle(BufferCount - 1) {}
            Dim hdrs = New WAVEHDR(BufferCount - 1) {}
            Dim hdrSize = Marshal.SizeOf(Of WAVEHDR)()
            Dim inFlight = New Boolean(BufferCount - 1) {}

            Try
                For i = 0 To BufferCount - 1
                    bufs(i) = New Byte(bytesPerChunk - 1) {}
                    pins(i) = GCHandle.Alloc(bufs(i), GCHandleType.Pinned)
                    hdrs(i) = New WAVEHDR With {
                        .lpData = pins(i).AddrOfPinnedObject(),
                        .dwBufferLength = CUInt(bytesPerChunk)
                    }
                Next

                Dim eos As Boolean = False
                For i = 0 To BufferCount - 1
                    Dim filled = FillChunk(bufs(i), framesPerChunk, eos)
                    If filled > 0 Then
                        hdrs(i).dwBufferLength = CUInt(filled * 4)
                        waveOutPrepareHeader(hwo, hdrs(i), hdrSize)
                        waveOutWrite(hwo, hdrs(i), hdrSize)
                        inFlight(i) = True
                    End If
                    If eos Then Exit For
                Next

                While True
                    Dim stopNow As Boolean
                    SyncLock _sync
                        stopNow = _stopRequested
                    End SyncLock
                    If stopNow Then Exit While

                    Dim anyPending As Boolean = False
                    For i = 0 To BufferCount - 1
                        If Not inFlight(i) Then Continue For
                        If (hdrs(i).dwFlags And WHDR_DONE) <> 0 Then
                            waveOutUnprepareHeader(hwo, hdrs(i), hdrSize)
                            inFlight(i) = False
                            If Not eos Then
                                Dim filled = FillChunk(bufs(i), framesPerChunk, eos)
                                If filled > 0 Then
                                    hdrs(i).dwBufferLength = CUInt(filled * 4)
                                    hdrs(i).dwFlags = 0
                                    waveOutPrepareHeader(hwo, hdrs(i), hdrSize)
                                    waveOutWrite(hwo, hdrs(i), hdrSize)
                                    inFlight(i) = True
                                    anyPending = True
                                End If
                            End If
                        Else
                            anyPending = True
                        End If
                    Next

                    If eos AndAlso Not anyPending Then Exit While
                    Thread.Sleep(8)
                End While
            Finally
                Try
                    waveOutReset(hwo)
                Catch
                End Try
                For i = 0 To BufferCount - 1
                    If inFlight(i) Then
                        Try
                            waveOutUnprepareHeader(hwo, hdrs(i), hdrSize)
                        Catch
                        End Try
                    End If
                    If pins(i).IsAllocated Then pins(i).Free()
                Next
                Try
                    waveOutClose(hwo)
                Catch
                End Try
                Dim fireStop As Boolean = False
                SyncLock _sync
                    _hWaveOut = IntPtr.Zero
                    If _playing Then
                        _playing = False
                        fireStop = Not _stopRequested
                    End If
                End SyncLock
                If fireStop Then
                    RaiseEvent PlaybackStopped(Me, EventArgs.Empty)
                End If
            End Try
        End Sub

        Private Function FillChunk(dst As Byte(), maxFrames As Integer, ByRef eos As Boolean) As Integer
            SyncLock _sync
                If _stopRequested OrElse _pcmBytes Is Nothing OrElse _totalFrames <= 0 Then
                    eos = True
                    Return 0
                End If

                Dim written = 0
                While written < maxFrames
                    Dim limit = If(_loopEnabled AndAlso _loopEndFrame > _loopStartFrame AndAlso _cursorFrame < _loopEndFrame, _loopEndFrame, _totalFrames)
                    Dim avail = limit - _cursorFrame
                    If avail <= 0 Then
                        If _loopEnabled AndAlso _loopEndFrame > _loopStartFrame Then
                            _cursorFrame = _loopStartFrame
                            Continue While
                        Else
                            eos = True
                            Exit While
                        End If
                    End If

                    Dim take = Math.Min(maxFrames - written, avail)
                    Buffer.BlockCopy(_pcmBytes, _cursorFrame * 4, dst, written * 4, take * 4)
                    _cursorFrame += take
                    written += take

                    If _loopEnabled AndAlso _loopEndFrame > _loopStartFrame AndAlso _cursorFrame >= _loopEndFrame Then
                        _cursorFrame = _loopStartFrame
                    ElseIf _cursorFrame >= _totalFrames Then
                        eos = True
                        Exit While
                    End If
                End While
                Return written
            End SyncLock
        End Function

        Private Shared Sub DecodeWavToStereoPcm16(wavPath As String, ByRef outPcm As Byte(), ByRef outSampleRate As Integer, ByRef outFrames As Integer)
            Using source = File.OpenRead(wavPath)
                Dim riff = New Byte(11) {}
                source.ReadExactly(riff, 0, 12)
                If Encoding.ASCII.GetString(riff, 0, 4) <> "RIFF" OrElse Encoding.ASCII.GetString(riff, 8, 4) <> "WAVE" Then
                    Throw New InvalidDataException("无效的 WAV 文件头。")
                End If

                Dim formatTag As UShort = 1
                Dim channels As Short = 2
                Dim sampleRate As Integer = 44100
                Dim bitsPerSample As Short = 16
                Dim dataOffset As Long = -1
                Dim dataSize As Integer = 0
                Dim chunkHeader = New Byte(7) {}

                While source.Position + 8 <= source.Length
                    source.ReadExactly(chunkHeader, 0, 8)
                    Dim id = Encoding.ASCII.GetString(chunkHeader, 0, 4)
                    Dim size = BinaryPrimitives.ReadInt32LittleEndian(chunkHeader.AsSpan(4, 4))
                    Dim nextPos = source.Position + size + (size And 1)
                    If id = "fmt " AndAlso size >= 16 Then
                        Dim fmt = New Byte(size - 1) {}
                        source.ReadExactly(fmt, 0, size)
                        formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(0, 2))
                        channels = BinaryPrimitives.ReadInt16LittleEndian(fmt.AsSpan(2, 2))
                        sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4, 4))
                        bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(fmt.AsSpan(14, 2))
                        If formatTag = &HFFFEUS AndAlso size >= 40 Then
                            formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(24, 2))
                        End If
                    ElseIf id = "data" Then
                        dataOffset = source.Position
                        dataSize = size
                        Exit While
                    End If
                    source.Position = Math.Min(source.Length, nextPos)
                End While

                If dataOffset < 0 OrElse dataSize <= 0 OrElse channels <= 0 Then
                    outPcm = Array.Empty(Of Byte)()
                    outSampleRate = sampleRate
                    outFrames = 0
                    Return
                End If

                source.Position = dataOffset
                Dim raw = New Byte(dataSize - 1) {}
                source.ReadExactly(raw, 0, dataSize)

                Dim bytesPerSample = Math.Max(1, bitsPerSample \ 8)
                Dim srcFrameBytes = bytesPerSample * channels
                Dim frames = dataSize \ srcFrameBytes
                Dim dst = New Byte(frames * 4 - 1) {}

                If formatTag = 1 AndAlso bitsPerSample = 16 AndAlso channels = 2 Then
                    Buffer.BlockCopy(raw, 0, dst, 0, frames * 4)
                Else
                    For f = 0 To frames - 1
                        Dim fOff = f * srcFrameBytes
                        Dim lNorm = ReadSampleNorm(raw, fOff, formatTag, bitsPerSample)
                        Dim rNorm = If(channels >= 2, ReadSampleNorm(raw, fOff + bytesPerSample, formatTag, bitsPerSample), lNorm)
                        Dim ls = CShort(Math.Round(Math.Clamp(lNorm, -1.0, 1.0) * 32767.0))
                        Dim rs = CShort(Math.Round(Math.Clamp(rNorm, -1.0, 1.0) * 32767.0))
                        BinaryPrimitives.WriteInt16LittleEndian(dst.AsSpan(f * 4, 2), ls)
                        BinaryPrimitives.WriteInt16LittleEndian(dst.AsSpan(f * 4 + 2, 2), rs)
                    Next
                End If

                outPcm = dst
                outSampleRate = Math.Max(8000, sampleRate)
                outFrames = frames
            End Using
        End Sub

        Private Shared Function ReadSampleNorm(raw As Byte(), offset As Integer, formatTag As UShort, bits As Short) As Double
            If formatTag = 3 AndAlso bits = 32 Then
                Return BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(offset, 4))
            ElseIf formatTag = 1 AndAlso bits = 16 Then
                Return BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(offset, 2)) / 32768.0
            ElseIf formatTag = 1 AndAlso bits = 24 Then
                Dim v = CInt(raw(offset)) Or (CInt(raw(offset + 1)) << 8) Or (CInt(CSByte(raw(offset + 2))) << 16)
                Return v / 8388608.0
            ElseIf formatTag = 1 AndAlso bits = 32 Then
                Return BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset, 4)) / 2147483648.0
            ElseIf formatTag = 1 AndAlso bits = 8 Then
                Return (CInt(raw(offset)) - 128) / 128.0
            End If
            Return 0.0
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            [Stop](notifyStopped:=False)
        End Sub
    End Class
End Namespace
