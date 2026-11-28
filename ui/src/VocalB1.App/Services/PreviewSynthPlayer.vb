Imports System.IO
Imports System.Runtime.InteropServices
Imports VocalB1.Engine.Native

Namespace Services

    ''' <summary>
    ''' Zero-latency in-memory audio preview using C11 <c>vb1_synth_preview_note</c> and <c>winmm.dll</c> PlaySound.
    ''' </summary>
    Public NotInheritable Class PreviewSynthPlayer
        Private Const SND_ASYNC As UInteger = &H1UI
        Private Const SND_NODEFAULT As UInteger = &H2UI
        Private Const SND_MEMORY As UInteger = &H4UI

        <DllImport("winmm.dll", SetLastError:=True)>
        Private Shared Function PlaySound(pszSound As Byte(), hmod As IntPtr, fdwSound As UInteger) As Boolean
        End Function

        Private Shared _pinnedBuffer As Byte()

        Public Shared Sub PlayPitch(semitone As Integer, Optional durationSec As Double = 0.22)
            Try
                Dim samples = NativeEngineInterop.SynthPreviewNote(semitone, durationSec, 44100)
                If samples Is Nothing OrElse samples.Length = 0 Then Return
                PlayMonoSamples(samples, 44100, 0.85)
            Catch
            End Try
        End Sub

        Public Shared Sub PlayMetronomeTick(accent As Boolean)
            Try
                Dim semi = If(accent, 33, 21) ' A6 / A5 crisp percussive tick
                Dim samples = NativeEngineInterop.SynthPreviewNote(semi, 0.045, 44100)
                If samples Is Nothing OrElse samples.Length = 0 Then Return
                PlayMonoSamples(samples, 44100, If(accent, 0.75, 0.45))
            Catch
            End Try
        End Sub

        Private Shared Sub PlayMonoSamples(samples As Double(), sampleRate As Integer, gain As Double)
            Dim dataBytes = samples.Length * 2
            Dim wav = New Byte(43 + dataBytes) {}
            Using ms As New MemoryStream(wav)
                Using bw As New BinaryWriter(ms)
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"))
                    bw.Write(36 + dataBytes)
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"))
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "))
                    bw.Write(16)
                    bw.Write(CShort(1))
                    bw.Write(CShort(1))
                    bw.Write(sampleRate)
                    bw.Write(sampleRate * 2)
                    bw.Write(CShort(2))
                    bw.Write(CShort(16))
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("data"))
                    bw.Write(dataBytes)
                    For i = 0 To samples.Length - 1
                        Dim v = Math.Clamp(samples(i) * gain, -1.0, 1.0)
                        bw.Write(CShort(Math.Round(v * 32767.0)))
                    Next
                End Using
            End Using

            _pinnedBuffer = wav
            PlaySound(_pinnedBuffer, IntPtr.Zero, SND_MEMORY Or SND_ASYNC Or SND_NODEFAULT)
        End Sub
    End Class
End Namespace
