Imports System.Buffers.Binary
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports VocalB1.Core.Abstractions

Namespace Services

    ''' <summary>
    ''' WAV playback based on MCI (winmm): supports reading the current position and starting from an arbitrary time offset.
    ''' </summary>
    Public NotInheritable Class MciPlayback
        Implements IAudioPlayback, IDisposable

        Private Const [Alias] As String = "vocalb1"

        <DllImport("winmm.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
        Private Shared Function mciSendString(command As String, ret As StringBuilder, retLen As Integer, hwnd As IntPtr) As Integer
        End Function

        Private _opened As Boolean
        Private _tempWavPath As String

        Public ReadOnly Property IsPlaying As Boolean Implements IAudioPlayback.IsPlaying
            Get
                Return _opened AndAlso Query("mode") = "playing"
            End Get
        End Property

        Public ReadOnly Property Position As TimeSpan Implements IAudioPlayback.Position
            Get
                If Not _opened Then Return TimeSpan.Zero
                Dim text = Query("position")
                Dim ms As Long
                Return If(Long.TryParse(text, ms), TimeSpan.FromMilliseconds(ms), TimeSpan.Zero)
            End Get
        End Property

        Public Event PlaybackStopped As EventHandler Implements IAudioPlayback.PlaybackStopped

        Public Sub Play(wavPath As String, start As TimeSpan) Implements IAudioPlayback.Play
            If Not File.Exists(wavPath) Then
                Throw New FileNotFoundException("找不到音频文件。", wavPath)
            End If

            Close()

            Dim playbackPath = wavPath
            Try
                _tempWavPath = TryCreatePcm16Copy(wavPath)
                If _tempWavPath IsNot Nothing Then
                    playbackPath = _tempWavPath
                End If
            Catch
                DeleteTemp()
            End Try

            Dim openCode = mciSendString($"open ""{playbackPath}"" type waveaudio alias {[Alias]}", Nothing, 0, IntPtr.Zero)
            If openCode <> 0 Then
                DeleteTemp()
                Throw New InvalidOperationException($"系统无法打开该 WAV（MCI 错误码 {openCode}）。")
            End If

            _opened = True

            Dim fromMs = Math.Max(0L, CLng(start.TotalMilliseconds))
            Dim playCode = mciSendString($"play {[Alias]} from {fromMs}", Nothing, 0, IntPtr.Zero)
            If playCode <> 0 Then
                Close()
                Throw New InvalidOperationException($"系统无法播放该 WAV（MCI 错误码 {playCode}）。")
            End If
        End Sub

        Public Sub [Stop]() Implements IAudioPlayback.Stop
            If Not _opened Then Return
            Close()
            RaiseEvent PlaybackStopped(Me, EventArgs.Empty)
        End Sub

        Private Function Query(what As String) As String
            If Not _opened Then Return String.Empty
            Dim buffer = New StringBuilder(64)
            Dim code = mciSendString($"status {[Alias]} {what}", buffer, buffer.Capacity, IntPtr.Zero)
            Return If(code = 0, buffer.ToString().Trim(), String.Empty)
        End Function

        Private Sub Close()
            If _opened Then
                _opened = False
                mciSendString($"close {[Alias]}", Nothing, 0, IntPtr.Zero)
            End If
            DeleteTemp()
        End Sub

        Private Sub DeleteTemp()
            If _tempWavPath Is Nothing Then Return
            Try
                File.Delete(_tempWavPath)
            Catch
            End Try
            _tempWavPath = Nothing
        End Sub

        Private Shared Function TryCreatePcm16Copy(wavPath As String) As String
            Const formatPcm As UShort = 1
            Const formatFloat As UShort = 3
            Const formatExtensible As UShort = &HFFFEUS

            Using source = File.OpenRead(wavPath)
                Dim riff = New Byte(11) {}
                source.ReadExactly(riff, 0, 12)
                If riff(0) <> AscW("R"c) OrElse riff(1) <> AscW("I"c) OrElse riff(2) <> AscW("F"c) OrElse riff(3) <> AscW("F"c) _
                    OrElse riff(8) <> AscW("W"c) OrElse riff(9) <> AscW("A"c) OrElse riff(10) <> AscW("V"c) OrElse riff(11) <> AscW("E"c) Then
                    Return Nothing
                End If

                Dim formatTag As UShort = 0
                Dim channels As Short = 0
                Dim sampleRate As Integer = 0
                Dim blockAlign As Short = 0
                Dim bits As Short = 0
                Dim dataOffset As Long = -1
                Dim dataLength As Long = 0

                Dim chunkHeader = New Byte(7) {}
                While source.Position + 8 <= source.Length
                    source.ReadExactly(chunkHeader, 0, 8)
                    Dim id = Encoding.ASCII.GetString(chunkHeader, 0, 4)
                    Dim size = CLng(BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4)))

                    If id = "fmt " Then
                        Dim fmt = New Byte(CInt(Math.Min(size, 40L)) - 1) {}
                        source.ReadExactly(fmt, 0, fmt.Length)
                        If fmt.Length < 16 Then Return Nothing

                        formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan())
                        channels = BinaryPrimitives.ReadInt16LittleEndian(fmt.AsSpan(2))
                        sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4))
                        blockAlign = BinaryPrimitives.ReadInt16LittleEndian(fmt.AsSpan(12))
                        bits = BinaryPrimitives.ReadInt16LittleEndian(fmt.AsSpan(14))

                        If formatTag = formatExtensible AndAlso fmt.Length >= 26 Then
                            formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(24))
                        End If

                        If size > fmt.Length Then
                            source.Seek(size - fmt.Length, SeekOrigin.Current)
                        End If
                    ElseIf id = "data" Then
                        dataOffset = source.Position
                        dataLength = Math.Min(size, source.Length - dataOffset)
                        Exit While
                    Else
                        source.Seek(size + (size And 1L), SeekOrigin.Current)
                    End If
                End While

                If dataOffset < 0 OrElse channels <= 0 OrElse sampleRate <= 0 OrElse blockAlign <= 0 OrElse bits <= 0 Then Return Nothing
                If formatTag = formatPcm AndAlso bits = 16 Then Return Nothing
                If formatTag <> formatPcm AndAlso formatTag <> formatFloat Then Return Nothing

                Dim bytesPerSample = bits \ 8
                If bytesPerSample <= 0 Then Return Nothing

                Dim frames = dataLength \ blockAlign
                Dim dataBytes = frames * channels * 2L
                If dataBytes > Integer.MaxValue - 36 Then Return Nothing

                Dim temp = Path.Combine(Path.GetTempPath(), "vocalb1-play-" & Guid.NewGuid().ToString("N") & ".wav")
                Using output = File.Create(temp)
                    Using writer = New BinaryWriter(output)
                        writer.Write(Encoding.ASCII.GetBytes("RIFF"))
                        writer.Write(CInt(36 + dataBytes))
                        writer.Write(Encoding.ASCII.GetBytes("WAVE"))
                        writer.Write(Encoding.ASCII.GetBytes("fmt "))
                        writer.Write(16)
                        writer.Write(formatPcm)
                        writer.Write(channels)
                        writer.Write(sampleRate)
                        writer.Write(sampleRate * channels * 2)
                        writer.Write(CShort(channels * 2))
                        writer.Write(CShort(16))
                        writer.Write(Encoding.ASCII.GetBytes("data"))
                        writer.Write(CInt(dataBytes))

                        source.Position = dataOffset
                        Dim isFloat = (formatTag = formatFloat)
                        Dim framesPerChunk = Math.Max(1, 16384 \ Math.Max(1, CInt(blockAlign)))
                        Dim buffer = New Byte(framesPerChunk * blockAlign - 1) {}

                        Dim written As Long = 0
                        While written < frames
                            Dim want = CInt(Math.Min(CLng(framesPerChunk), frames - written))
                            Dim readCount = source.Read(buffer, 0, want * blockAlign)
                            Dim got = readCount \ blockAlign
                            If got = 0 Then Exit While

                            For f As Integer = 0 To got - 1
                                Dim offset = f * blockAlign
                                For ch As Integer = 0 To channels - 1
                                    Dim sample = DecodeSample(buffer, offset + ch * bytesPerSample, bits, isFloat)
                                    writer.Write(CShort(Math.Clamp(CInt(Math.Round(sample * 32767)), Short.MinValue, Short.MaxValue)))
                                Next
                            Next

                            written += got
                        End While
                    End Using
                End Using

                Return temp
            End Using
        End Function

        Private Shared Function DecodeSample(buffer As Byte(), offset As Integer, bits As Integer, isFloat As Boolean) As Single
            Select Case bits
                Case 8
                    Return (buffer(offset) - 128) / 128.0F
                Case 16
                    Return BitConverter.ToInt16(buffer, offset) / 32768.0F
                Case 24
                    Dim value As Integer = CInt(buffer(offset)) Or (CInt(buffer(offset + 1)) << 8) Or (CInt(buffer(offset + 2)) << 16)
                    If (value And &H800000) <> 0 Then
                        value = value Or Not &HFFFFFF
                    End If
                    Return value / 8388608.0F
                Case 32
                    If isFloat Then
                        Return Math.Clamp(BitConverter.ToSingle(buffer, offset), -1.0F, 1.0F)
                    End If
                    Return CSng(BitConverter.ToInt32(buffer, offset) / 2147483648.0)
                Case Else
                    Return 0.0F
            End Select
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            Close()
            ' Clear delegates cleanly
        End Sub
    End Class

End Namespace
