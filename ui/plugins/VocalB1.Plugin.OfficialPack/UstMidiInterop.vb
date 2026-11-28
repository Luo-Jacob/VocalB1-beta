Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Xml.Linq
Imports VocalB1.Core.Models
Imports VocalB1.Core.Pitch

''' <summary>
''' Zero-dependency UTAU (.ust) and Standard MIDI (.mid) importer/exporter for OfficialPackPlugin.
''' </summary>
Friend Module UstMidiInterop
    Private Const DefaultTicksPerBeat As Integer = 480

    Public Function ImportUst(filePath As String) As LyricDocument
        Dim text = ReadTextAutoEncoding(filePath)
        Dim lines = text.Split({vbCrLf, vbLf, vbCr}, StringSplitOptions.None)

        Dim lyric = New LyricDocument With {
            .Name = Path.GetFileNameWithoutExtension(filePath),
            .ResolveFromVoicebank = True
        }

        Dim section As String = String.Empty
        Dim lengthTicks As Integer = DefaultTicksPerBeat
        Dim noteNum As Integer = 60
        Dim noteLyric As String = "あ"
        Dim currentBeat As Double = 1.0

        Dim flushNote = Sub()
                            If Not section.StartsWith("#", StringComparison.Ordinal) Then Return
                            If String.Equals(section, "#SETTING", StringComparison.OrdinalIgnoreCase) OrElse
                               String.Equals(section, "#TRACKEND", StringComparison.OrdinalIgnoreCase) Then
                                Return
                            End If
                            Dim beats = Math.Max(0.0625, lengthTicks / CDbl(DefaultTicksPerBeat))
                            Dim isRest = String.IsNullOrWhiteSpace(noteLyric) OrElse
                                         String.Equals(noteLyric.Trim(), "R", StringComparison.OrdinalIgnoreCase)
                            If Not isRest Then
                                Dim cleanLyric = noteLyric.Trim()
                                Dim pitchName = PitchMath.ToPitchName(noteNum - 60)
                                lyric.Segments.Add(New VoiceSegment With {
                                    .LyricOverride = cleanLyric,
                                    .Phoneme = cleanLyric,
                                    .DstPitch = pitchName,
                                    .SrcPitch = "D4",
                                    .BeatStart = currentBeat,
                                    .BeatEnd = currentBeat + beats
                                })
                            End If
                            currentBeat += beats
                        End Sub

        For Each rawLine In lines
            Dim line = rawLine.Trim()
            If line.Length = 0 Then Continue For
            If line.StartsWith("[", StringComparison.Ordinal) AndAlso line.EndsWith("]", StringComparison.Ordinal) Then
                flushNote()
                section = line.Substring(1, line.Length - 2).Trim()
                lengthTicks = DefaultTicksPerBeat
                noteNum = 60
                noteLyric = "あ"
                Continue For
            End If

            Dim eqIdx = line.IndexOf("="c)
            If eqIdx <= 0 Then Continue For
            Dim key = line.Substring(0, eqIdx).Trim()
            Dim val = line.Substring(eqIdx + 1).Trim()

            If String.Equals(section, "#SETTING", StringComparison.OrdinalIgnoreCase) Then
                If String.Equals(key, "ProjectName", StringComparison.OrdinalIgnoreCase) AndAlso Not String.IsNullOrWhiteSpace(val) Then
                    lyric.Name = val
                End If
            Else
                If String.Equals(key, "Length", StringComparison.OrdinalIgnoreCase) Then
                    Integer.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, lengthTicks)
                ElseIf String.Equals(key, "NoteNum", StringComparison.OrdinalIgnoreCase) Then
                    Integer.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, noteNum)
                ElseIf String.Equals(key, "Lyric", StringComparison.OrdinalIgnoreCase) Then
                    noteLyric = val
                End If
            End If
        Next
        flushNote()

        lyric.Phrase = LyricPhrase.FromSegments(lyric.Segments)
        Return lyric
    End Function

    Public Sub ExportUst(project As ProjectDocument, filePath As String)
        Dim targetLyric = project.Lyrics.FirstOrDefault()
        Dim sb As New StringBuilder()
        sb.AppendLine("[#VERSION]")
        sb.AppendLine("UST Version1.2")
        sb.AppendLine("[#SETTING]")
        sb.AppendLine($"Tempo={project.Bpm.ToString("0.00", CultureInfo.InvariantCulture)}")
        sb.AppendLine("Tracks=1")
        sb.AppendLine($"ProjectName={project.Name}")
        sb.AppendLine("Mode2=True")

        Dim cursorBeat As Double = 1.0
        Dim idx As Integer = 0
        If targetLyric IsNot Nothing Then
            For Each seg In targetLyric.Segments.OrderBy(Function(s) s.BeatStart)
                If seg.BeatStart > cursorBeat + 0.01 Then
                    Dim restTicks = Math.Max(30, CInt(Math.Round((seg.BeatStart - cursorBeat) * DefaultTicksPerBeat)))
                    sb.AppendLine($"[#{idx:0000}]")
                    sb.AppendLine($"Length={restTicks}")
                    sb.AppendLine("Lyric=R")
                    sb.AppendLine("NoteNum=60")
                    idx += 1
                    cursorBeat = seg.BeatStart
                End If

                Dim durBeats = Math.Max(0.125, seg.BeatEnd - seg.BeatStart)
                Dim noteTicks = Math.Max(30, CInt(Math.Round(durBeats * DefaultTicksPerBeat)))
                Dim semi As Double = 0
                If Not PitchMath.TryParseSemitones(seg.DstPitch, semi) Then semi = 0
                Dim midiNote = Math.Clamp(60 + CInt(Math.Round(semi)), 0, 127)
                Dim lyricText = If(String.IsNullOrWhiteSpace(seg.LyricOverride), seg.Phoneme, seg.LyricOverride)
                If String.IsNullOrWhiteSpace(lyricText) Then lyricText = "あ"

                sb.AppendLine($"[#{idx:0000}]")
                sb.AppendLine($"Length={noteTicks}")
                sb.AppendLine($"Lyric={lyricText}")
                sb.AppendLine($"NoteNum={midiNote}")
                sb.AppendLine("Intensity=100")
                sb.AppendLine("Modulation=0")
                idx += 1
                cursorBeat = Math.Max(cursorBeat, seg.BeatEnd)
            Next
        End If

        sb.AppendLine("[#TRACKEND]")
        File.WriteAllText(filePath, sb.ToString(), New UTF8Encoding(False))
    End Sub

    Private Structure MidiRawNote
        Public StartTick As Long
        Public EndTick As Long
        Public NoteNum As Integer
        Public LyricText As String
    End Structure

    Private Structure MidiEventItem
        Public Tick As Long
        Public Order As Integer
        Public Bytes As Byte()
    End Structure

    Public Function ImportMidi(filePath As String) As LyricDocument
        Dim data = File.ReadAllBytes(filePath)
        Dim lyric = New LyricDocument With {
            .Name = Path.GetFileNameWithoutExtension(filePath),
            .ResolveFromVoicebank = True
        }

        If data.Length < 14 OrElse Encoding.ASCII.GetString(data, 0, 4) <> "MThd" Then
            Return lyric
        End If

        Dim trackCount = ReadUInt16BE(data, 10)
        Dim division = ReadUInt16BE(data, 12)
        If division <= 0 Then division = DefaultTicksPerBeat

        Dim offset = 14
        Dim rawNotes As New List(Of MidiRawNote)()

        For t = 0 To trackCount - 1
            If offset + 8 > data.Length Then Exit For
            Dim chunkId = Encoding.ASCII.GetString(data, offset, 4)
            Dim chunkLen = ReadInt32BE(data, offset + 4)
            offset += 8
            If chunkId <> "MTrk" OrElse chunkLen < 0 OrElse offset + chunkLen > data.Length Then
                offset += Math.Max(0, chunkLen)
                Continue For
            End If

            Dim trackEnd = offset + chunkLen
            Dim pos = offset
            Dim absTick As Long = 0
            Dim runningStatus As Byte = 0
            Dim activeNotes As New Dictionary(Of Integer, Long)()
            Dim pendingLyric As String = String.Empty

            While pos < trackEnd
                Dim delta = ReadVlq(data, pos, trackEnd)
                absTick += delta
                If pos >= trackEnd Then Exit While

                Dim status = data(pos)
                If status < &H80 Then
                    status = runningStatus
                Else
                    pos += 1
                    If status < &HF0 Then runningStatus = status
                End If

                If status = &HFF Then
                    If pos + 1 >= trackEnd Then Exit While
                    Dim metaType = data(pos)
                    pos += 1
                    Dim metaLen = ReadVlq(data, pos, trackEnd)
                    Dim safeLen = Math.Min(metaLen, trackEnd - pos)
                    If (metaType = &H5 OrElse metaType = &H1) AndAlso safeLen > 0 Then
                        Dim txt = Encoding.UTF8.GetString(data, pos, safeLen).Trim()
                        If Not String.IsNullOrWhiteSpace(txt) Then pendingLyric = txt
                    End If
                    pos += safeLen
                ElseIf status = &HF0 OrElse status = &HF7 Then
                    Dim sysLen = ReadVlq(data, pos, trackEnd)
                    pos += Math.Min(sysLen, trackEnd - pos)
                Else
                    Dim high = status And &HF0
                    If high = &HC0 OrElse high = &HD0 Then
                        pos += 1
                    Else
                        If pos + 1 >= trackEnd Then Exit While
                        Dim d1 = CInt(data(pos))
                        Dim d2 = CInt(data(pos + 1))
                        pos += 2

                        If high = &H90 AndAlso d2 > 0 Then
                            activeNotes(d1) = absTick
                        ElseIf high = &H80 OrElse (high = &H90 AndAlso d2 = 0) Then
                            Dim startTick As Long = 0
                            If activeNotes.TryGetValue(d1, startTick) Then
                                activeNotes.Remove(d1)
                                Dim lyr = If(String.IsNullOrWhiteSpace(pendingLyric), "あ", pendingLyric)
                                pendingLyric = String.Empty
                                rawNotes.Add(New MidiRawNote With {
                                    .StartTick = startTick,
                                    .EndTick = Math.Max(startTick + 1, absTick),
                                    .NoteNum = d1,
                                    .LyricText = lyr
                                })
                            End If
                        End If
                    End If
                End If
            End While

            offset = trackEnd
        Next

        For Each n In rawNotes.OrderBy(Function(x) x.StartTick)
            Dim bStart = 1.0 + (n.StartTick / CDbl(division))
            Dim bEnd = 1.0 + (n.EndTick / CDbl(division))
            If bEnd <= bStart Then bEnd = bStart + 0.25
            Dim pitchName = PitchMath.ToPitchName(n.NoteNum - 60)
            lyric.Segments.Add(New VoiceSegment With {
                .LyricOverride = n.LyricText,
                .Phoneme = n.LyricText,
                .DstPitch = pitchName,
                .SrcPitch = "D4",
                .BeatStart = bStart,
                .BeatEnd = bEnd
            })
        Next

        lyric.Phrase = LyricPhrase.FromSegments(lyric.Segments)
        Return lyric
    End Function

    Public Sub ExportMidi(project As ProjectDocument, filePath As String)
        Dim targetLyric = project.Lyrics.FirstOrDefault()
        Dim bpm = If(project.Bpm > 10, project.Bpm, 120.0)
        Dim usPerQuarter = Math.Max(100000, CInt(Math.Round(60000000.0 / bpm)))

        Dim events As New List(Of MidiEventItem)()
        events.Add(New MidiEventItem With {
            .Tick = 0,
            .Order = 0,
            .Bytes = New Byte() {&HFF, &H51, &H3, CByte((usPerQuarter >> 16) And &HFF), CByte((usPerQuarter >> 8) And &HFF), CByte(usPerQuarter And &HFF)}
        })

        If targetLyric IsNot Nothing Then
            For Each seg In targetLyric.Segments.OrderBy(Function(s) s.BeatStart)
                Dim startTick = Math.Max(0L, CLng(Math.Round((seg.BeatStart - 1.0) * DefaultTicksPerBeat)))
                Dim endTick = Math.Max(startTick + 30L, CLng(Math.Round((seg.BeatEnd - 1.0) * DefaultTicksPerBeat)))
                Dim semi As Double = 0
                If Not PitchMath.TryParseSemitones(seg.DstPitch, semi) Then semi = 0
                Dim midiNote = CByte(Math.Clamp(60 + CInt(Math.Round(semi)), 0, 127))

                Dim lyr = If(String.IsNullOrWhiteSpace(seg.LyricOverride), seg.Phoneme, seg.LyricOverride)
                If Not String.IsNullOrWhiteSpace(lyr) Then
                    Dim lyrBytes = Encoding.UTF8.GetBytes(lyr)
                    Dim meta = New List(Of Byte) From {&HFF, &H5}
                    WriteVlq(meta, lyrBytes.Length)
                    meta.AddRange(lyrBytes)
                    events.Add(New MidiEventItem With {.Tick = startTick, .Order = 1, .Bytes = meta.ToArray()})
                End If

                events.Add(New MidiEventItem With {.Tick = startTick, .Order = 2, .Bytes = New Byte() {&H90, midiNote, 100}})
                events.Add(New MidiEventItem With {.Tick = endTick, .Order = 0, .Bytes = New Byte() {&H80, midiNote, 0}})
            Next
        End If

        Dim trackBytes As New List(Of Byte)()
        Dim prevTick As Long = 0
        For Each ev In events.OrderBy(Function(e) e.Tick).ThenBy(Function(e) e.Order)
            Dim delta = Math.Max(0L, ev.Tick - prevTick)
            prevTick = ev.Tick
            WriteVlq(trackBytes, CInt(delta))
            trackBytes.AddRange(ev.Bytes)
        Next
        trackBytes.AddRange(New Byte() {&H0, &HFF, &H2F, &H0})

        Using fs As New FileStream(filePath, FileMode.Create, FileAccess.Write)
            Using bw As New BinaryWriter(fs)
                bw.Write(Encoding.ASCII.GetBytes("MThd"))
                WriteInt32BE(bw, 6)
                WriteUInt16BE(bw, 0)
                WriteUInt16BE(bw, 1)
                WriteUInt16BE(bw, CUShort(DefaultTicksPerBeat))

                bw.Write(Encoding.ASCII.GetBytes("MTrk"))
                WriteInt32BE(bw, trackBytes.Count)
                bw.Write(trackBytes.ToArray())
            End Using
        End Using
    End Sub

    Private Function ReadTextAutoEncoding(filePath As String) As String
        Dim raw = File.ReadAllBytes(filePath)
        Try
            Dim utf8Strict = New UTF8Encoding(False, True)
            Return utf8Strict.GetString(raw)
        Catch
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            Return Encoding.GetEncoding(932).GetString(raw)
        End Try
    End Function

    Private Function ReadUInt16BE(data As Byte(), idx As Integer) As Integer
        Return (CInt(data(idx)) << 8) Or CInt(data(idx + 1))
    End Function

    Private Function ReadInt32BE(data As Byte(), idx As Integer) As Integer
        Return (CInt(data(idx)) << 24) Or (CInt(data(idx + 1)) << 16) Or (CInt(data(idx + 2)) << 8) Or CInt(data(idx + 3))
    End Function

    Private Sub WriteUInt16BE(bw As BinaryWriter, value As UShort)
        bw.Write(CByte((value >> 8) And &HFF))
        bw.Write(CByte(value And &HFF))
    End Sub

    Private Sub WriteInt32BE(bw As BinaryWriter, value As Integer)
        bw.Write(CByte((value >> 24) And &HFF))
        bw.Write(CByte((value >> 16) And &HFF))
        bw.Write(CByte((value >> 8) And &HFF))
        bw.Write(CByte(value And &HFF))
    End Sub

    Private Function ReadVlq(data As Byte(), ByRef pos As Integer, limit As Integer) As Integer
        Dim value As Integer = 0
        While pos < limit
            Dim b = data(pos)
            pos += 1
            value = (value << 7) Or (b And &H7F)
            If (b And &H80) = 0 Then Exit While
        End While
        Return value
    End Function

    Private Sub WriteVlq(dst As List(Of Byte), value As Integer)
        Dim v = Math.Max(0, value)
        Dim stack As New Stack(Of Byte)()
        stack.Push(CByte(v And &H7F))
        v >>= 7
        While v > 0
            stack.Push(CByte((v And &H7F) Or &H80))
            v >>= 7
        End While
        While stack.Count > 0
            dst.Add(stack.Pop())
        End While
    End Sub

    Public Function ImportLrc(filePath As String, Optional bpm As Double = 120.0) As LyricDocument
        Dim text = ReadTextAutoEncoding(filePath)
        Dim lyric = New LyricDocument With {
            .Name = Path.GetFileNameWithoutExtension(filePath) & " (LRC)",
            .ResolveFromVoicebank = True
        }

        Dim safeBpm = If(bpm > 20.0, bpm, 120.0)
        Dim beatsPerSec = safeBpm / 60.0
        Dim regex = New Regex("\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\](.*)", RegexOptions.Compiled)
        Dim timedLines As New List(Of KeyValuePair(Of Double, String))()

        For Each rawLine In text.Split({vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
            Dim m = regex.Match(rawLine.Trim())
            If Not m.Success Then Continue For
            Dim mins = Integer.Parse(m.Groups(1).Value, CultureInfo.InvariantCulture)
            Dim secs = Integer.Parse(m.Groups(2).Value, CultureInfo.InvariantCulture)
            Dim msStr = m.Groups(3).Value
            Dim fracSec As Double = 0.0
            If Not String.IsNullOrEmpty(msStr) Then
                Dim val = Integer.Parse(msStr, CultureInfo.InvariantCulture)
                fracSec = If(msStr.Length = 3, val / 1000.0, val / 100.0)
            End If
            Dim content = m.Groups(4).Value.Trim()
            If String.IsNullOrWhiteSpace(content) Then Continue For
            Dim secTotal = mins * 60.0 + secs + fracSec
            timedLines.Add(New KeyValuePair(Of Double, String)(secTotal, content))
        Next

        timedLines.Sort(Function(a, b) a.Key.CompareTo(b.Key))
        For i = 0 To timedLines.Count - 1
            Dim startSec = timedLines(i).Key
            Dim endSec = If(i + 1 < timedLines.Count, Math.Min(timedLines(i + 1).Key, startSec + 4.0), startSec + 2.0)
            If endSec <= startSec + 0.15 Then endSec = startSec + 0.5
            Dim tokens = timedLines(i).Value.Split({" "c, vbTab}, StringSplitOptions.RemoveEmptyEntries)
            If tokens.Length = 1 AndAlso tokens(0).Length > 1 Then
                ' Split individual characters for CJK/Kana lines
                Dim chars = tokens(0).ToCharArray()
                Dim stepBeat = Math.Max(0.25, ((endSec - startSec) * beatsPerSec) / chars.Length)
                Dim b = 1.0 + startSec * beatsPerSec
                For Each ch In chars
                    Dim chStr = ch.ToString()
                    lyric.Segments.Add(New VoiceSegment With {
                        .LyricOverride = chStr,
                        .Phoneme = chStr,
                        .DstPitch = "C4",
                        .SrcPitch = "D4",
                        .BeatStart = b,
                        .BeatEnd = b + stepBeat
                    })
                    b += stepBeat
                Next
            Else
                Dim stepBeat = Math.Max(0.25, ((endSec - startSec) * beatsPerSec) / Math.Max(1, tokens.Length))
                Dim b = 1.0 + startSec * beatsPerSec
                For Each tok In tokens
                    lyric.Segments.Add(New VoiceSegment With {
                        .LyricOverride = tok,
                        .Phoneme = tok,
                        .DstPitch = "C4",
                        .SrcPitch = "D4",
                        .BeatStart = b,
                        .BeatEnd = b + stepBeat
                    })
                    b += stepBeat
                Next
            End If
        Next

        lyric.Phrase = LyricPhrase.FromSegments(lyric.Segments)
        Return lyric
    End Function

    Public Function ImportVsqx(filePath As String) As LyricDocument
        Dim doc = XDocument.Load(filePath)
        Dim lyric = New LyricDocument With {
            .Name = Path.GetFileNameWithoutExtension(filePath) & " (VSQX)",
            .ResolveFromVoicebank = True
        }

        Dim firstTrack = doc.Descendants().FirstOrDefault(Function(e) e.Name.LocalName = "vsTrack" OrElse e.Name.LocalName = "musicalPart")
        Dim scope = If(firstTrack, doc.Root)
        If scope Is Nothing Then Return lyric

        For Each noteEl In scope.Descendants().Where(Function(e) e.Name.LocalName = "note")
            Dim tStr = GetChildValue(noteEl, {"t", "posTick"})
            Dim dStr = GetChildValue(noteEl, {"dur", "durTick"})
            Dim nStr = GetChildValue(noteEl, {"n", "noteNum"})
            Dim yStr = GetChildValue(noteEl, {"y", "lyric"})

            Dim posTick As Double = 0
            Dim durTick As Double = DefaultTicksPerBeat
            Dim noteNum As Integer = 60
            Double.TryParse(tStr, NumberStyles.Float, CultureInfo.InvariantCulture, posTick)
            Double.TryParse(dStr, NumberStyles.Float, CultureInfo.InvariantCulture, durTick)
            Integer.TryParse(nStr, NumberStyles.Integer, CultureInfo.InvariantCulture, noteNum)

            Dim lyrText = If(String.IsNullOrWhiteSpace(yStr), "あ", yStr.Trim())
            Dim bStart = 1.0 + Math.Max(0.0, posTick / CDbl(DefaultTicksPerBeat))
            Dim bEnd = bStart + Math.Max(0.125, durTick / CDbl(DefaultTicksPerBeat))

            lyric.Segments.Add(New VoiceSegment With {
                .LyricOverride = lyrText,
                .Phoneme = lyrText,
                .DstPitch = PitchMath.ToPitchName(noteNum - 60),
                .SrcPitch = "D4",
                .BeatStart = bStart,
                .BeatEnd = bEnd
            })
        Next

        lyric.Phrase = LyricPhrase.FromSegments(lyric.Segments)
        Return lyric
    End Function

    Private Function GetChildValue(parent As XElement, names As String()) As String
        For Each n In names
            Dim el = parent.Elements().FirstOrDefault(Function(e) e.Name.LocalName = n)
            If el IsNot Nothing Then Return el.Value
        Next
        Return String.Empty
    End Function
End Module
