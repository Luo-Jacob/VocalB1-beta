Imports System.Globalization
Imports System.IO
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Input
Imports System.Windows.Media
Imports VocalB1.App.Services
Imports VocalB1.Core.Abstractions
Imports VocalB1.Core.Audio
Imports VocalB1.Core.Models
Imports VocalB1.Engine.Audio

Partial Public Class OtoEditorWindow
    Inherits Window

    Private Enum DragMarker
        None
        Offset
        Consonant
        Cutoff
        Preutterance
        Overlap
    End Enum

    Private ReadOnly _voicebankRoot As String
    Private ReadOnly _playback As IAudioPlayback
    Private ReadOnly _otoFiles As New List(Of String)()
    Private ReadOnly _allEntries As New List(Of OtoEntry)()
    Private ReadOnly _filteredEntries As New List(Of OtoEntry)()
    Private _currentOtoPath As String = String.Empty
    Private _currentEntry As OtoEntry
    Private _waveform As WaveformData = WaveformData.Empty
    Private _durationMs As Double = 1000.0
    Private _dragMarker As DragMarker = DragMarker.None
    Private _suppressTextSync As Boolean

    Public Property SavedAny As Boolean

    Public Sub New(voicebankRoot As String, playback As IAudioPlayback)
        InitializeComponent()
        _voicebankRoot = voicebankRoot
        _playback = playback
        WindowChromeHelper.Attach(Me, OtoEditorRoot)
        AddHandler Loaded, Sub()
                               LanguageService.Apply(Me)
                               MotionHelper.PlayWindowEntrance(OtoEditorRoot)
                               LoadOtoFiles()
                           End Sub
    End Sub

    Private Sub OnCloseClick(sender As Object, e As RoutedEventArgs)
        Close()
    End Sub

    Private Sub LoadOtoFiles()
        _otoFiles.Clear()
        _otoFiles.AddRange(OtoIniParser.FindOtoFiles(_voicebankRoot))
        If _otoFiles.Count = 0 Then
            _otoFiles.Add(Path.Combine(_voicebankRoot, "oto.ini"))
        End If

        OtoFileCombo.ItemsSource = _otoFiles.Select(Function(p) Path.GetRelativePath(_voicebankRoot, p)).ToList()
        If _otoFiles.Count > 0 Then
            OtoFileCombo.SelectedIndex = 0
        End If
    End Sub

    Private Sub OnOtoFileSelectionChanged(sender As Object, e As SelectionChangedEventArgs)
        Dim idx = OtoFileCombo.SelectedIndex
        If idx < 0 OrElse idx >= _otoFiles.Count Then Return
        _currentOtoPath = _otoFiles(idx)
        LoadEntries(_currentOtoPath)
    End Sub

    Private Sub LoadEntries(otoPath As String)
        _allEntries.Clear()
        If File.Exists(otoPath) Then
            _allEntries.AddRange(OtoIniParser.ParseFile(otoPath))
        End If
        If _allEntries.Count = 0 Then
            ScanMissingWavs(Path.GetDirectoryName(otoPath))
        End If
        ApplyFilter()
    End Sub

    Private Sub OnScanWavsClick(sender As Object, e As RoutedEventArgs)
        Dim dir = Path.GetDirectoryName(_currentOtoPath)
        Dim added = ScanMissingWavs(If(String.IsNullOrWhiteSpace(dir), _voicebankRoot, dir))
        ApplyFilter()
        StatusLabel.Text = LanguageService.TranslateFormat("已补充 {0} 个 WAV 条目。", added)
    End Sub

    Private Function ScanMissingWavs(dir As String) As Integer
        If String.IsNullOrWhiteSpace(dir) OrElse Not Directory.Exists(dir) Then Return 0
        Dim existing = New HashSet(Of String)(_allEntries.Select(Function(en) en.FileName), StringComparer.OrdinalIgnoreCase)
        Dim added = 0
        For Each wav In Directory.GetFiles(dir, "*.wav", SearchOption.TopDirectoryOnly).OrderBy(Function(p) p, StringComparer.OrdinalIgnoreCase)
            Dim fn = Path.GetFileName(wav)
            If existing.Contains(fn) Then Continue For
            Dim durMs = 300.0
            Try
                durMs = Math.Max(80.0, WavReader.ReadInfo(wav).DurationSeconds * 1000.0)
            Catch
            End Try
            _allEntries.Add(New OtoEntry With {
                .FileName = fn,
                .FullPath = wav,
                .Alias = Path.GetFileNameWithoutExtension(wav),
                .OffsetMs = Math.Round(Math.Min(35.0, durMs * 0.08), 1),
                .ConsonantMs = Math.Round(Math.Min(110.0, durMs * 0.35), 1),
                .CutoffMs = Math.Round(-Math.Max(60.0, durMs * 0.72), 1),
                .PreutteranceMs = Math.Round(Math.Min(45.0, durMs * 0.14), 1),
                .OverlapMs = Math.Round(Math.Min(18.0, durMs * 0.06), 1)
            })
            added += 1
        Next
        Return added
    End Function

    Private Sub OnSearchChanged(sender As Object, e As TextChangedEventArgs)
        ApplyFilter()
    End Sub

    Private Sub ApplyFilter()
        Dim q = If(SearchBox.Text, String.Empty).Trim()
        _filteredEntries.Clear()
        For Each en In _allEntries
            If String.IsNullOrEmpty(q) OrElse
               en.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) OrElse
               en.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) Then
                _filteredEntries.Add(en)
            End If
        Next
        EntryList.ItemsSource = Nothing
        EntryList.ItemsSource = _filteredEntries
        If _filteredEntries.Count > 0 Then
            EntryList.SelectedIndex = 0
        Else
            _currentEntry = Nothing
            _waveform = WaveformData.Empty
            RedrawWaveform()
        End If
    End Sub

    Private Sub OnEntrySelectionChanged(sender As Object, e As SelectionChangedEventArgs)
        _currentEntry = TryCast(EntryList.SelectedItem, OtoEntry)
        If _currentEntry Is Nothing Then
            _waveform = WaveformData.Empty
            RedrawWaveform()
            Return
        End If

        SyncBoxesFromEntry()
        _waveform = WaveformData.Empty
        _durationMs = 1000.0
        If File.Exists(_currentEntry.FullPath) Then
            Try
                _waveform = WavReader.ReadPeaks(_currentEntry.FullPath, 1024)
                _durationMs = Math.Max(40.0, _waveform.DurationSeconds * 1000.0)
            Catch ex As Exception
                StatusLabel.Text = ex.Message
            End Try
        End If
        RedrawWaveform()
    End Sub

    Private Sub SyncBoxesFromEntry()
        If _currentEntry Is Nothing Then Return
        _suppressTextSync = True
        AliasBox.Text = _currentEntry.Alias
        OffsetBox.Text = _currentEntry.OffsetMs.ToString("0.##", CultureInfo.InvariantCulture)
        ConsonantBox.Text = _currentEntry.ConsonantMs.ToString("0.##", CultureInfo.InvariantCulture)
        CutoffBox.Text = _currentEntry.CutoffMs.ToString("0.##", CultureInfo.InvariantCulture)
        PreutteranceBox.Text = _currentEntry.PreutteranceMs.ToString("0.##", CultureInfo.InvariantCulture)
        OverlapBox.Text = _currentEntry.OverlapMs.ToString("0.##", CultureInfo.InvariantCulture)
        _suppressTextSync = False
    End Sub

    Private Sub OnParamBoxChanged(sender As Object, e As TextChangedEventArgs)
        If _suppressTextSync OrElse _currentEntry Is Nothing Then Return
        _currentEntry.Alias = If(AliasBox.Text, String.Empty).Trim()
        Dim v As Double
        If Double.TryParse(OffsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then _currentEntry.OffsetMs = Math.Max(0.0, v)
        If Double.TryParse(ConsonantBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then _currentEntry.ConsonantMs = Math.Max(0.0, v)
        If Double.TryParse(CutoffBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then _currentEntry.CutoffMs = v
        If Double.TryParse(PreutteranceBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then _currentEntry.PreutteranceMs = Math.Max(0.0, v)
        If Double.TryParse(OverlapBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then _currentEntry.OverlapMs = Math.Max(0.0, v)
        RedrawWaveform()
    End Sub

    Private Sub OnCanvasSizeChanged(sender As Object, e As SizeChangedEventArgs)
        RedrawWaveform()
    End Sub

    Private Function MsToX(ms As Double, width As Double) As Double
        If _durationMs <= 1.0 OrElse width <= 1.0 Then Return 0.0
        Return Math.Clamp(ms / _durationMs, 0.0, 1.0) * width
    End Function

    Private Function XToMs(x As Double, width As Double) As Double
        If width <= 1.0 Then Return 0.0
        Return Math.Clamp(x / width, 0.0, 1.0) * _durationMs
    End Function

    Private Function ResolveCutoffPosMs(entry As OtoEntry) As Double
        If entry.CutoffMs < 0.0 Then
            Return Math.Clamp(entry.OffsetMs - entry.CutoffMs, entry.OffsetMs + 10.0, _durationMs)
        End If
        Return Math.Clamp(_durationMs - entry.CutoffMs, entry.OffsetMs + 10.0, _durationMs)
    End Function

    Private Sub RedrawWaveform()
        WaveformCanvas.Children.Clear()
        Dim w = WaveformCanvas.ActualWidth
        Dim h = WaveformCanvas.ActualHeight
        If w < 10 OrElse h < 10 Then Return

        Dim midY = h * 0.5
        WaveformCanvas.Children.Add(New System.Windows.Shapes.Line With {
            .X1 = 0, .Y1 = midY, .X2 = w, .Y2 = midY,
            .Stroke = New SolidColorBrush(Color.FromArgb(60, 140, 160, 185)),
            .StrokeThickness = 1
        })

        If _waveform IsNot Nothing AndAlso _waveform.Max.Length > 0 Then
            Dim count = _waveform.Max.Length
            Dim strokeBrush = If(TryCast(Application.Current?.TryFindResource("AccentBrush"), Brush), Brushes.DeepSkyBlue)
            Dim poly = New System.Windows.Shapes.Polyline With {
                .Stroke = strokeBrush,
                .StrokeThickness = 1.2
            }
            For i As Integer = 0 To count - 1
                Dim x = (i / Math.Max(1.0, count - 1)) * w
                Dim yTop = midY - Math.Clamp(_waveform.Max(i), -1.0F, 1.0F) * (h * 0.44)
                Dim yBot = midY - Math.Clamp(_waveform.Min(i), -1.0F, 1.0F) * (h * 0.44)
                poly.Points.Add(New Point(x, yTop))
                poly.Points.Add(New Point(x, yBot))
            Next
            WaveformCanvas.Children.Add(poly)
        End If

        If _currentEntry Is Nothing Then Return

        Dim offX = MsToX(_currentEntry.OffsetMs, w)
        Dim conX = MsToX(_currentEntry.OffsetMs + _currentEntry.ConsonantMs, w)
        Dim cutX = MsToX(ResolveCutoffPosMs(_currentEntry), w)
        Dim preX = MsToX(_currentEntry.OffsetMs + _currentEntry.PreutteranceMs, w)
        Dim ovlX = MsToX(_currentEntry.OffsetMs + _currentEntry.OverlapMs, w)

        AddRegion(0, offX, h, Color.FromArgb(72, 59, 130, 246))
        AddRegion(offX, Math.Max(offX, conX), h, Color.FromArgb(68, 236, 72, 153))
        AddRegion(cutX, w, h, Color.FromArgb(72, 59, 130, 246))

        AddMarkerLine(offX, h, Color.FromRgb(59, 130, 246), "Off")
        AddMarkerLine(conX, h, Color.FromRgb(236, 72, 153), "Con")
        AddMarkerLine(cutX, h, Color.FromRgb(59, 130, 246), "Cut")
        AddMarkerLine(ovlX, h, Color.FromRgb(34, 197, 94), "Ovl")
        AddMarkerLine(preX, h, Color.FromRgb(239, 68, 68), "Pre")
    End Sub

    Private Sub AddRegion(x1 As Double, x2 As Double, h As Double, color As Color)
        Dim rw = Math.Max(0.0, x2 - x1)
        If rw < 0.5 Then Return
        Dim rect = New System.Windows.Shapes.Rectangle With {
            .Width = rw,
            .Height = h,
            .Fill = New SolidColorBrush(color)
        }
        Canvas.SetLeft(rect, x1)
        Canvas.SetTop(rect, 0)
        WaveformCanvas.Children.Add(rect)
    End Sub

    Private Sub AddMarkerLine(x As Double, h As Double, color As Color, tag As String)
        Dim brush = New SolidColorBrush(color)
        WaveformCanvas.Children.Add(New System.Windows.Shapes.Line With {
            .X1 = x, .Y1 = 0, .X2 = x, .Y2 = h,
            .Stroke = brush,
            .StrokeThickness = 2
        })
        Dim lbl = New TextBlock With {
            .Text = tag,
            .FontSize = 10,
            .FontWeight = FontWeights.Bold,
            .Foreground = brush,
            .Padding = New Thickness(2, 0, 2, 0)
        }
        Canvas.SetLeft(lbl, Math.Clamp(x + 2, 2, Math.Max(2, WaveformCanvas.ActualWidth - 26)))
        Canvas.SetTop(lbl, 4)
        WaveformCanvas.Children.Add(lbl)
    End Sub

    Private Sub OnCanvasMouseDown(sender As Object, e As MouseButtonEventArgs)
        If _currentEntry Is Nothing Then Return
        Dim w = WaveformCanvas.ActualWidth
        Dim x = e.GetPosition(WaveformCanvas).X
        Dim candidates = New (Marker As DragMarker, PosX As Double)() {
            (DragMarker.Preutterance, MsToX(_currentEntry.OffsetMs + _currentEntry.PreutteranceMs, w)),
            (DragMarker.Overlap, MsToX(_currentEntry.OffsetMs + _currentEntry.OverlapMs, w)),
            (DragMarker.Consonant, MsToX(_currentEntry.OffsetMs + _currentEntry.ConsonantMs, w)),
            (DragMarker.Offset, MsToX(_currentEntry.OffsetMs, w)),
            (DragMarker.Cutoff, MsToX(ResolveCutoffPosMs(_currentEntry), w))
        }
        Dim best = candidates.OrderBy(Function(c) Math.Abs(c.PosX - x)).First()
        If Math.Abs(best.PosX - x) <= 10.0 Then
            _dragMarker = best.Marker
            WaveformCanvas.CaptureMouse()
        End If
    End Sub

    Private Sub OnCanvasMouseMove(sender As Object, e As MouseEventArgs)
        If _dragMarker = DragMarker.None OrElse _currentEntry Is Nothing Then Return
        Dim w = WaveformCanvas.ActualWidth
        Dim ms = XToMs(e.GetPosition(WaveformCanvas).X, w)
        Select Case _dragMarker
            Case DragMarker.Offset
                _currentEntry.OffsetMs = Math.Round(Math.Clamp(ms, 0.0, _durationMs - 20.0), 1)
            Case DragMarker.Consonant
                _currentEntry.ConsonantMs = Math.Round(Math.Max(5.0, ms - _currentEntry.OffsetMs), 1)
            Case DragMarker.Cutoff
                If _currentEntry.CutoffMs < 0.0 Then
                    _currentEntry.CutoffMs = Math.Round(-Math.Max(15.0, ms - _currentEntry.OffsetMs), 1)
                Else
                    _currentEntry.CutoffMs = Math.Round(Math.Max(0.0, _durationMs - ms), 1)
                End If
            Case DragMarker.Preutterance
                _currentEntry.PreutteranceMs = Math.Round(Math.Max(0.0, ms - _currentEntry.OffsetMs), 1)
            Case DragMarker.Overlap
                _currentEntry.OverlapMs = Math.Round(Math.Max(0.0, ms - _currentEntry.OffsetMs), 1)
        End Select
        SyncBoxesFromEntry()
        RedrawWaveform()
    End Sub

    Private Sub OnCanvasMouseUp(sender As Object, e As MouseButtonEventArgs)
        If _dragMarker <> DragMarker.None Then
            _dragMarker = DragMarker.None
            WaveformCanvas.ReleaseMouseCapture()
        End If
    End Sub

    Private Sub OnPreviewClick(sender As Object, e As RoutedEventArgs)
        If _currentEntry Is Nothing OrElse Not File.Exists(_currentEntry.FullPath) Then Return
        Try
            Dim tmp = Path.Combine(Path.GetTempPath(), $"vb1_oto_prev_{Guid.NewGuid():N}.wav")
            BgmMixer.WriteSliceWav(_currentEntry.FullPath, _currentEntry.OffsetMs, _currentEntry.CutoffMs, tmp)
            _playback.Play(tmp, TimeSpan.Zero)
        Catch ex As Exception
            StatusLabel.Text = ex.Message
        End Try
    End Sub

    Private Sub OnSaveClick(sender As Object, e As RoutedEventArgs)
        If String.IsNullOrWhiteSpace(_currentOtoPath) Then Return
        Try
            OtoIniParser.SaveFile(_currentOtoPath, _allEntries)
            SavedAny = True
            StatusLabel.Text = LanguageService.TranslateFormat("已保存：{0}（{1} 条）", Path.GetFileName(_currentOtoPath), _allEntries.Count)
        Catch ex As Exception
            StatusLabel.Text = ex.Message
        End Try
    End Sub
End Class
