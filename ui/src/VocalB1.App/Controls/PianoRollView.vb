Imports System.Globalization
Imports System.Runtime.InteropServices
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Input
Imports System.Windows.Interop
Imports System.Windows.Media
Imports VocalB1.App.Services
Imports VocalB1.Core.Audio
Imports VocalB1.Core.Models
Imports VocalB1.Core.Pitch

Namespace Controls

    ''' <summary>Piano roll edit mode: Note mode edits voice segments only, PitchLine mode edits pitch points only.</summary>
    Public Enum PianoRollMode
        Notes
        PitchLine
    End Enum

    Public NotInheritable Class NoteAddEventArgs
        Inherits EventArgs

        Public Sub New(beat As Double, semitone As Integer)
            Me.Beat = beat
            Me.Semitone = semitone
        End Sub

        Public ReadOnly Property Beat As Double
        Public ReadOnly Property Semitone As Integer
    End Class

    Public NotInheritable Class NoteDrawEventArgs
        Inherits EventArgs

        Public Sub New(beatStart As Double, beatEnd As Double, semitone As Integer)
            Me.BeatStart = beatStart
            Me.BeatEnd = beatEnd
            Me.Semitone = semitone
        End Sub

        Public ReadOnly Property BeatStart As Double
        Public ReadOnly Property BeatEnd As Double
        Public ReadOnly Property Semitone As Integer
    End Class

    Public NotInheritable Class RestRegion
        Public Sub New(beatStart As Double, beatEnd As Double, semitone As Integer)
            Me.BeatStart = beatStart
            Me.BeatEnd = beatEnd
            Me.Semitone = semitone
        End Sub

        Public Property BeatStart As Double
        Public Property BeatEnd As Double
        Public Property Semitone As Integer
    End Class

    ''' <summary>
    ''' Editable piano roll: horizontal axis is beats, vertical axis is pitch.
    ''' </summary>
    Public NotInheritable Class PianoRollView
        Inherits FrameworkElement

        Private Const GutterWidth As Double = 46
        Private Const RulerHeight As Double = 20
        Private Const RightPad As Double = 8
        Private Const BottomPad As Double = 8
        Private Const NodeRadius As Double = 5
        Private Const HitRadius As Double = 8
        Private Const BeatSnap As Double = 0.25
        Private Const MinPxPerBeat As Double = 52
        Private Const PlayheadHitRadius As Double = 7
        Private Const EdgeGrabRadius As Double = 6
        Private Const MinNoteBeats As Double = 0.25
        Private Const BoxSelectThreshold As Double = 4
        Private Const GradientGrabRadius As Double = 6
        Private Const MaxGradientBeats As Double = 4
        Private Const BgmLaneHeight As Double = 24
        Private Const MinBeatZoom As Double = 0.25
        Private Const MaxBeatZoom As Double = 6
        Private Const MaxPitchRows As Integer = 120
        Private Const MaxPitchScroll As Integer = 60
        Private Const FramesPerBeatConstant As Double = 12000.0

        Private Shared ReadOnly TextFace As New Typeface(
            New FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)

        Private _panelFill As Brush = Brushes.Transparent
        Private _labelBrush As Brush = Brushes.Gray
        Private _noteInkBrush As Brush = Brushes.White
        Private _selectedNoteInk As Brush = Brushes.Black
        Private _pitchFill As Brush = Brushes.White
        Private _noteFill As Brush = Brushes.Transparent
        Private _noteSelectedFill As Brush = Brushes.White
        Private _borderPen As New Pen()
        Private _gridPen As New Pen()
        Private _barPen As New Pen()
        Private _accentPen As New Pen()
        Private _playheadPen As New Pen()
        Private _selectionPen As New Pen()
        Private _subGridPen As New Pen()
        Private _selectionFill As Brush = Brushes.Transparent
        Private _bgmFill As Brush = Brushes.Transparent
        Private _bgmLabelBrush As Brush = Brushes.LightBlue
        Private _bgmPen As New Pen()
        Private _paddingFill As Brush = Brushes.Transparent

        Private _drag As DragState
        Private _brushing As Boolean
        Private _brushLastBeat As Double
        Private _brushViewLocked As Boolean
        Private _brushLow As Integer
        Private _brushHigh As Integer
        Private _cursorClipped As Boolean

        Private ReadOnly _selectedSegmentIds As New HashSet(Of String)(StringComparer.Ordinal)
        Private ReadOnly _selectedPoints As New List(Of PitchPoint)()

        Private _viewStartBeat As Double = 1
        Private _pitchScroll As Integer
        Private _panning As Boolean
        Private _panStartRatio As Point
        Private _panStartViewBeat As Double
        Private _panStartPitchScroll As Double
        Private _pitchZoom As Double = 1
        Private _beatZoom As Double = 1

        Public Sub New()
            Focusable = True
            ClipToBounds = True
            RefreshThemeResources()
            AddHandler Loaded, Sub()
                                   AddHandler ThemeManager.Changed, AddressOf OnThemeChanged
                                   AddHandler LanguageService.Changed, AddressOf OnLanguageChanged
                               End Sub
            AddHandler Unloaded, Sub()
                                     RemoveHandler ThemeManager.Changed, AddressOf OnThemeChanged
                                     RemoveHandler LanguageService.Changed, AddressOf OnLanguageChanged
                                     ReleaseCursorClip()
                                 End Sub
        End Sub

        Private Sub OnLanguageChanged(sender As Object, e As EventArgs)
            InvalidateVisual()
        End Sub

        Private Sub OnThemeChanged(sender As Object, e As EventArgs)
            RefreshThemeResources()
            InvalidateVisual()
        End Sub

        Private Sub RefreshThemeResources()
            Dim light = ThemeManager.IsLight

            _panelFill = BrushOf("InputBrush", If(light, Color.FromRgb(&HFF, &HFF, &HFF), Color.FromRgb(&H17, &H17, &H17)))
            _labelBrush = BrushOf("DimBrush", If(light, Color.FromRgb(&H6B, &H6B, &H6B), Color.FromRgb(&H9A, &H9A, &H9A)))
            _noteInkBrush = BrushOf("TextBrush", If(light, Color.FromRgb(&H1C, &H1C, &H1C), Color.FromRgb(&HE4, &HE4, &HE4)))
            _pitchFill = BrushOf("PitchBrush", If(light, Color.FromRgb(&H1F, &H1F, &H1F), Color.FromRgb(&HF0, &HF0, &HF0)))

            _noteFill = Frozen(New SolidColorBrush(If(light, Color.FromArgb(&H30, &H0, &H0, &H0), Color.FromArgb(&H55, &HFF, &HFF, &HFF))))
            _noteSelectedFill = Frozen(New SolidColorBrush(If(light, Color.FromArgb(&HB8, &H0, &H0, &H0), Color.FromArgb(&HC8, &HFF, &HFF, &HFF))))
            _selectedNoteInk = Frozen(New SolidColorBrush(If(light, Color.FromRgb(&HFF, &HFF, &HFF), Color.FromRgb(&H1C, &H1C, &H1C))))

            _borderPen = PenOf("BorderBrush", If(light, Color.FromRgb(&HC8, &HC8, &HC8), Color.FromRgb(&H3A, &H3A, &H3A)), 1)
            _gridPen = PenOf(Nothing, If(light, Color.FromRgb(&HEC, &HEC, &HEC), Color.FromRgb(&H28, &H28, &H28)), 1)
            _subGridPen = PenOf(Nothing, If(light, Color.FromRgb(&HF5, &HF5, &HF5), Color.FromRgb(&H20, &H20, &H20)), 1)
            _barPen = PenOf(Nothing, If(light, Color.FromRgb(&HC9, &HC9, &HC9), Color.FromRgb(&H40, &H40, &H40)), 1)
            _accentPen = PenOf("AccentBrush", If(light, Color.FromRgb(&H3A, &H3A, &H3A), Color.FromRgb(&HD0, &HD0, &HD0)), 1)
            _playheadPen = PenOf("PitchBrush", If(light, Color.FromRgb(&H1F, &H1F, &H1F), Color.FromRgb(&HF0, &HF0, &HF0)), 1.4)

            _selectionPen = New Pen(_accentPen.Brush, 1) With {
                .DashStyle = New DashStyle(New Double() {3, 3}, 0),
                .DashCap = PenLineCap.Flat
            }
            _selectionPen.Freeze()
            _selectionFill = Frozen(New SolidColorBrush(If(light, Color.FromArgb(&H1E, &H0, &H0, &H0), Color.FromArgb(&H24, &HFF, &HFF, &HFF))))

            _bgmLabelBrush = Frozen(New SolidColorBrush(If(light, Color.FromRgb(&H24, &H5F, &HC8), Color.FromRgb(&H8A, &HBB, &HFF))))
            _bgmFill = Frozen(New SolidColorBrush(If(light, Color.FromArgb(&H26, &H24, &H5F, &HC8), Color.FromArgb(&H3A, &H8A, &HBB, &HFF))))
            _bgmPen = New Pen(_bgmLabelBrush, 1)
            _bgmPen.Freeze()

            _paddingFill = Frozen(New SolidColorBrush(If(light, Color.FromArgb(&H26, &H6B, &H6B, &H6B), Color.FromArgb(&H3C, &H6B, &H6B, &H6B))))
        End Sub

        Public Shared ReadOnly LyricProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Lyric), GetType(LyricDocument), GetType(PianoRollView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender, AddressOf OnTrackChanged))

        Private Shared Sub OnTrackChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
            Dim view = TryCast(d, PianoRollView)
            If view Is Nothing Then Return
            view._selectedSegmentIds.Clear()
            view._selectedPoints.Clear()
            view._drag = Nothing
            view._brushing = False
            view._brushViewLocked = False
            view.ReleaseCursorClip()
        End Sub

        Public Shared ReadOnly BpmProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Bpm), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(120.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly BeatsPerBarProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(BeatsPerBar), GetType(Integer), GetType(PianoRollView),
            New FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly ModeProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Mode), GetType(PianoRollMode), GetType(PianoRollView),
            New FrameworkPropertyMetadata(PianoRollMode.Notes, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly IsPencilProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(IsPencil), GetType(Boolean), GetType(PianoRollView),
            New FrameworkPropertyMetadata(False, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly SmoothPitchProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(SmoothPitch), GetType(Boolean), GetType(PianoRollView),
            New FrameworkPropertyMetadata(True, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly GridDivisionProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(GridDivision), GetType(Integer), GetType(PianoRollView),
            New FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly SelectedNoteIndexProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(SelectedNoteIndex), GetType(Integer?), GetType(PianoRollView),
            New FrameworkPropertyMetadata(CType(Nothing, Integer?), FrameworkPropertyMetadataOptions.AffectsRender Or FrameworkPropertyMetadataOptions.BindsTwoWayByDefault))

        Public Shared ReadOnly SelectedPitchIndexProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(SelectedPitchIndex), GetType(Integer?), GetType(PianoRollView),
            New FrameworkPropertyMetadata(CType(Nothing, Integer?), FrameworkPropertyMetadataOptions.AffectsRender Or FrameworkPropertyMetadataOptions.BindsTwoWayByDefault))

        Public Shared ReadOnly RevisionProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Revision), GetType(Integer), GetType(PianoRollView),
            New FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly RestRegionsProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(RestRegions), GetType(IReadOnlyList(Of RestRegion)), GetType(PianoRollView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly HasBgmProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(HasBgm), GetType(Boolean), GetType(PianoRollView),
            New FrameworkPropertyMetadata(False, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly BgmStartBeatProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(BgmStartBeat), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender Or FrameworkPropertyMetadataOptions.BindsTwoWayByDefault))

        Public Shared ReadOnly BgmDurationBeatsProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(BgmDurationBeats), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly PlayheadBeatProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(PlayheadBeat), GetType(Double?), GetType(PianoRollView),
            New FrameworkPropertyMetadata(CType(Nothing, Double?), FrameworkPropertyMetadataOptions.AffectsRender Or FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, AddressOf OnPlayheadChanged))

        Public Shared ReadOnly LoopEnabledProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(LoopEnabled), GetType(Boolean), GetType(PianoRollView),
            New FrameworkPropertyMetadata(False, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly LoopStartBeatProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(LoopStartBeat), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly LoopEndBeatProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(LoopEndBeat), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(5.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly BackgroundWaveformProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(BackgroundWaveform), GetType(WaveformData), GetType(PianoRollView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly WaveformStartBeatProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(WaveformStartBeat), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly WaveformDurationBeatsProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(WaveformDurationBeats), GetType(Double), GetType(PianoRollView),
            New FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Property BackgroundWaveform As WaveformData
            Get
                Return TryCast(GetValue(BackgroundWaveformProperty), WaveformData)
            End Get
            Set(value As WaveformData)
                SetValue(BackgroundWaveformProperty, value)
            End Set
        End Property

        Public Property WaveformStartBeat As Double
            Get
                Return CDbl(GetValue(WaveformStartBeatProperty))
            End Get
            Set(value As Double)
                SetValue(WaveformStartBeatProperty, value)
            End Set
        End Property

        Public Property WaveformDurationBeats As Double
            Get
                Return CDbl(GetValue(WaveformDurationBeatsProperty))
            End Get
            Set(value As Double)
                SetValue(WaveformDurationBeatsProperty, value)
            End Set
        End Property

        Public Property LoopEnabled As Boolean
            Get
                Return CBool(GetValue(LoopEnabledProperty))
            End Get
            Set(value As Boolean)
                SetValue(LoopEnabledProperty, value)
            End Set
        End Property

        Public Property LoopStartBeat As Double
            Get
                Return CDbl(GetValue(LoopStartBeatProperty))
            End Get
            Set(value As Double)
                SetValue(LoopStartBeatProperty, value)
            End Set
        End Property

        Public Property LoopEndBeat As Double
            Get
                Return CDbl(GetValue(LoopEndBeatProperty))
            End Get
            Set(value As Double)
                SetValue(LoopEndBeatProperty, value)
            End Set
        End Property

        Public Property Lyric As LyricDocument
            Get
                Return CType(GetValue(LyricProperty), LyricDocument)
            End Get
            Set(value As LyricDocument)
                SetValue(LyricProperty, value)
            End Set
        End Property

        Public Property BeatsPerBar As Integer
            Get
                Return CInt(GetValue(BeatsPerBarProperty))
            End Get
            Set(value As Integer)
                SetValue(BeatsPerBarProperty, value)
            End Set
        End Property

        Public Property Bpm As Double
            Get
                Return CDbl(GetValue(BpmProperty))
            End Get
            Set(value As Double)
                SetValue(BpmProperty, value)
            End Set
        End Property

        Public Property Mode As PianoRollMode
            Get
                Return CType(GetValue(ModeProperty), PianoRollMode)
            End Get
            Set(value As PianoRollMode)
                SetValue(ModeProperty, value)
            End Set
        End Property

        Public Property IsPencil As Boolean
            Get
                Return CBool(GetValue(IsPencilProperty))
            End Get
            Set(value As Boolean)
                SetValue(IsPencilProperty, value)
            End Set
        End Property

        Public Property SmoothPitch As Boolean
            Get
                Return CBool(GetValue(SmoothPitchProperty))
            End Get
            Set(value As Boolean)
                SetValue(SmoothPitchProperty, value)
            End Set
        End Property

        Public Property GridDivision As Integer
            Get
                Return CInt(GetValue(GridDivisionProperty))
            End Get
            Set(value As Integer)
                SetValue(GridDivisionProperty, value)
            End Set
        End Property

        Public Property SelectedNoteIndex As Integer?
            Get
                Return CType(GetValue(SelectedNoteIndexProperty), Integer?)
            End Get
            Set(value As Integer?)
                SetValue(SelectedNoteIndexProperty, value)
            End Set
        End Property

        Public Property SelectedPitchIndex As Integer?
            Get
                Return CType(GetValue(SelectedPitchIndexProperty), Integer?)
            End Get
            Set(value As Integer?)
                SetValue(SelectedPitchIndexProperty, value)
            End Set
        End Property

        Public Property Revision As Integer
            Get
                Return CInt(GetValue(RevisionProperty))
            End Get
            Set(value As Integer)
                SetValue(RevisionProperty, value)
            End Set
        End Property

        Public Property RestRegions As IReadOnlyList(Of RestRegion)
            Get
                Return CType(GetValue(RestRegionsProperty), IReadOnlyList(Of RestRegion))
            End Get
            Set(value As IReadOnlyList(Of RestRegion))
                SetValue(RestRegionsProperty, value)
            End Set
        End Property

        Public Property HasBgm As Boolean
            Get
                Return CBool(GetValue(HasBgmProperty))
            End Get
            Set(value As Boolean)
                SetValue(HasBgmProperty, value)
            End Set
        End Property

        Public Property BgmStartBeat As Double
            Get
                Return CDbl(GetValue(BgmStartBeatProperty))
            End Get
            Set(value As Double)
                SetValue(BgmStartBeatProperty, value)
            End Set
        End Property

        Public Property BgmDurationBeats As Double
            Get
                Return CDbl(GetValue(BgmDurationBeatsProperty))
            End Get
            Set(value As Double)
                SetValue(BgmDurationBeatsProperty, value)
            End Set
        End Property

        Public Property PlayheadBeat As Double?
            Get
                Return CType(GetValue(PlayheadBeatProperty), Double?)
            End Get
            Set(value As Double?)
                SetValue(PlayheadBeatProperty, value)
            End Set
        End Property

        Private ReadOnly Property PlayheadDisplayBeat As Double
            Get
                Return If(PlayheadBeat.HasValue, PlayheadBeat.Value, 1.0)
            End Get
        End Property

        Public Event EditCommitted As EventHandler
        Public Event EditStarted As EventHandler
        Public Event PlayheadGrabbed As EventHandler
        Public Event NoteAddRequested As EventHandler(Of NoteAddEventArgs)
        Public Event NoteDrawRequested As EventHandler(Of NoteDrawEventArgs)
        Public Event PitchPreviewRequested As EventHandler(Of Integer)
        Public Event LoopRegionRequested As EventHandler(Of Tuple(Of Double, Double))

        Private Shared Sub OnPlayheadChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
            Dim view = TryCast(d, PianoRollView)
            If view Is Nothing Then Return
            If view._drag IsNot Nothing AndAlso view._drag.Kind = DragKind.Playhead Then Return

            If TypeOf e.NewValue Is Double Then
                view.CenterViewOnPlayhead(CDbl(e.NewValue))
            Else
                view.ResetView()
            End If
        End Sub

        Private Sub CenterViewOnPlayhead(beat As Double)
            Dim plotWidth = Math.Max(1.0, ActualWidth - GutterWidth - RightPad)
            _viewStartBeat = beat - plotWidth / PxPerBeatFor(plotWidth) / 2.0
            InvalidateVisual()
        End Sub

        Private Sub ResetView()
            CenterViewOnPlayhead(1.0)
        End Sub

        Protected Overrides Sub OnRenderSizeChanged(sizeInfo As SizeChangedInfo)
            MyBase.OnRenderSizeChanged(sizeInfo)
            If _panning OrElse _brushing OrElse _drag IsNot Nothing Then Return
            CenterViewOnPlayhead(PlayheadDisplayBeat)
        End Sub

        Private Shared Function IsInLeftPadding(layout As RollLayout, position As Point) As Boolean
            Return position.X < layout.X(1)
        End Function

        Protected Overrides Sub OnRender(dc As DrawingContext)
            Dim size = New Size(ActualWidth, ActualHeight)
            If size.Width <= 8 OrElse size.Height <= 8 Then Return

            dc.DrawRoundedRectangle(_panelFill, _borderPen, New Rect(size), 6, 6)
            dc.PushClip(New RectangleGeometry(New Rect(0, 0, size.Width, size.Height)))

            Dim track = Lyric
            Dim segments As IReadOnlyList(Of VoiceSegment) = If(track IsNot Nothing, DirectCast(track.Segments, IReadOnlyList(Of VoiceSegment)), Array.Empty(Of VoiceSegment)())
            Dim raster = track?.PitchRaster
            Dim points As IReadOnlyList(Of PitchPoint) = If(track IsNot Nothing, DirectCast(track.PitchLine, IReadOnlyList(Of PitchPoint)), Array.Empty(Of PitchPoint)())
            Dim curve As IReadOnlyList(Of PitchPoint) = If(raster IsNot Nothing AndAlso raster.HasValues,
                DirectCast(Array.Empty(Of PitchPoint)(), IReadOnlyList(Of PitchPoint)),
                If(track IsNot Nothing, DirectCast(track.BuildRenderPitchLine(), IReadOnlyList(Of PitchPoint)), Array.Empty(Of PitchPoint)()))
            Dim layout = BuildLayout(size, segments, points, raster)
            Dim dpi = VisualTreeHelper.GetDpi(Me).PixelsPerDip

            DrawPitchRows(dc, layout, dpi)
            DrawLeftPadding(dc, layout)
            DrawBackgroundWaveform(dc, layout)
            DrawBeats(dc, layout, dpi)
            If LoopEnabled AndAlso LoopEndBeat > LoopStartBeat Then
                Dim lx0 = Math.Max(layout.Plot.Left, layout.X(LoopStartBeat))
                Dim lx1 = Math.Min(layout.Plot.Right, layout.X(LoopEndBeat))
                If lx1 > lx0 Then
                    Dim loopBrush = New SolidColorBrush(Color.FromArgb(26, 78, 201, 176))
                    loopBrush.Freeze()
                    dc.DrawRectangle(loopBrush, Nothing, New Rect(lx0, layout.Plot.Top, lx1 - lx0, layout.Plot.Height))
                    Dim barBrush = New SolidColorBrush(Color.FromArgb(145, 78, 201, 176))
                    barBrush.Freeze()
                    dc.DrawRectangle(barBrush, Nothing, New Rect(lx0, 2, lx1 - lx0, 4))
                End If
            End If
            DrawBgmLane(dc, layout, dpi)
            DrawNotes(dc, layout, segments, dpi)
            DrawRests(dc, layout, dpi)
            DrawPencilPreview(dc, layout)
            DrawNoteTransitions(dc, layout)
            If raster IsNot Nothing AndAlso raster.HasValues Then
                DrawPitchRaster(dc, layout, raster)
            Else
                DrawPitchLine(dc, layout, curve)
            End If
            DrawNoteLyrics(dc, layout, segments, dpi)
            DrawSelectionBox(dc)
            DrawPlayhead(dc, layout)
            Dim restCount = If(RestRegions IsNot Nothing, RestRegions.Count, 0)
            DrawEmptyHint(dc, layout, segments.Count + restCount, dpi)

            dc.Pop()
        End Sub

        Private Sub DrawBackgroundWaveform(dc As DrawingContext, layout As RollLayout)
            Dim wf = BackgroundWaveform
            If wf Is Nothing OrElse wf.BucketCount <= 0 OrElse WaveformDurationBeats <= 0.01 Then Return

            Dim startBeat = Math.Max(1.0, WaveformStartBeat)
            Dim endBeat = startBeat + WaveformDurationBeats
            Dim x0 = Math.Max(layout.Plot.Left, layout.X(startBeat))
            Dim x1 = Math.Min(layout.Plot.Right, layout.X(endBeat))
            If x1 <= x0 + 2 Then Return

            Dim midY = layout.Plot.Top + layout.Plot.Height * 0.5
            Dim halfH = layout.Plot.Height * 0.42
            Dim wavePen = New Pen(New SolidColorBrush(Color.FromArgb(46, 92, 184, 255)), 1.2)
            wavePen.Freeze()

            dc.PushClip(New RectangleGeometry(layout.Plot))
            Dim stepPx = 2.5
            Dim px = x0
            While px <= x1
                Dim beat = layout.BeatAt(px)
                Dim ratio = (beat - startBeat) / WaveformDurationBeats
                If ratio >= 0.0 AndAlso ratio <= 1.0 Then
                    Dim idx = Math.Clamp(CInt(Math.Floor(ratio * (wf.BucketCount - 1))), 0, wf.BucketCount - 1)
                    Dim lo = Math.Clamp(wf.Min(idx), -1.0F, 1.0F)
                    Dim hi = Math.Clamp(wf.Max(idx), -1.0F, 1.0F)
                    Dim yTop = midY - hi * halfH
                    Dim yBot = midY - lo * halfH
                    If yBot - yTop < 1.0 Then
                        yTop = midY - 0.5
                        yBot = midY + 0.5
                    End If
                    dc.DrawLine(wavePen, New Point(px, yTop), New Point(px, yBot))
                End If
                px += stepPx
            End While
            dc.Pop()
        End Sub

        Private Function BuildLayout(size As Size, segments As IReadOnlyList(Of VoiceSegment), points As IReadOnlyList(Of PitchPoint), raster As PitchRaster) As RollLayout
            Dim barBeats = Math.Max(1, BeatsPerBar)
            Dim total = TotalBeats()
            Dim win = PitchWindow(segments, points, raster)
            Dim laneHeight = If(HasBgm, BgmLaneHeight, 0.0)
            Dim plot = New Rect(GutterWidth, RulerHeight, Math.Max(1.0, size.Width - GutterWidth - RightPad), Math.Max(1.0, size.Height - RulerHeight - BottomPad - laneHeight))
            Dim bgmLane = If(laneHeight > 0, New Rect(plot.Left, plot.Bottom, plot.Width, laneHeight), Rect.Empty)
            Dim pxPerBeat = PxPerBeatFor(plot.Width)
            Return New RollLayout(plot, bgmLane, win.Low, win.High, win.High - win.Low + 1, total, barBeats, segments, points, pxPerBeat, _viewStartBeat)
        End Function

        Private Function PitchWindow(segments As IReadOnlyList(Of VoiceSegment), points As IReadOnlyList(Of PitchPoint), raster As PitchRaster) As (Low As Integer, High As Integer)
            If _brushViewLocked Then Return (_brushLow, _brushHigh)

            Dim autoRange = PitchRange(segments, points, RestRegions, raster)
            Dim baseRows = autoRange.High - autoRange.Low + 1
            Dim rows = Math.Clamp(CInt(Math.Round(baseRows * _pitchZoom)), 6, MaxPitchRows)
            Dim low = autoRange.Low + _pitchScroll - (rows - baseRows) \ 2
            low = Math.Clamp(low, -24, Math.Max(-24, 143 - rows))
            Return (low, low + rows - 1)
        End Function

        Private Function TotalBeats() As Double
            Dim total = 4.0
            If Lyric IsNot Nothing Then
                For Each seg In Lyric.Segments
                    total = Math.Max(total, Math.Max(seg.BeatStart, seg.BeatEnd))
                Next
                For Each pt In Lyric.PitchLine
                    total = Math.Max(total, pt.Beat)
                Next
                If Lyric.PitchRaster IsNot Nothing AndAlso Lyric.PitchRaster.HasValues Then
                    total = Math.Max(total, Lyric.PitchRaster.BeatOfIndex(Lyric.PitchRaster.Values.Count))
                End If
            End If
            If RestRegions IsNot Nothing Then
                For Each rest In RestRegions
                    total = Math.Max(total, Math.Max(rest.BeatStart, rest.BeatEnd))
                Next
            End If
            Return total
        End Function

        Private Sub DrawPitchRows(dc As DrawingContext, layout As RollLayout, dpi As Double)
            Dim stepRows = If(layout.RowHeight < 7, 3, If(layout.RowHeight < 11, 2, 1))
            For semitone As Integer = layout.Low To layout.High
                Dim y = Math.Round(layout.RowTop(semitone)) + 0.5
                Dim isOctave = (((semitone Mod 12) + 12) Mod 12) = 0
                If Not isOctave AndAlso ((semitone - layout.Low) Mod stepRows) <> 0 Then Continue For

                dc.DrawLine(If(isOctave, _barPen, _gridPen), New Point(layout.Plot.Left, y), New Point(layout.Plot.Right, y))

                If (Not isOctave AndAlso stepRows > 1) OrElse (layout.RowHeight < 12 AndAlso Not isOctave) Then Continue For

                Dim txt = New FormattedText(PitchMath.ToPitchName(semitone), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TextFace, Math.Min(10.0, Math.Max(8.0, layout.RowHeight - 2)), _labelBrush, dpi)
                dc.DrawText(txt, New Point(GutterWidth - txt.Width - 6, y + (layout.RowHeight - txt.Height) / 2))
            Next
        End Sub

        Private Sub DrawLeftPadding(dc As DrawingContext, layout As RollLayout)
            Dim edge = layout.X(1)
            Dim w = Math.Min(edge, layout.Plot.Right) - layout.Plot.Left
            If w <= 0.5 Then Return
            Dim h = layout.Plot.Height + If(layout.BgmLane.IsEmpty, 0.0, layout.BgmLane.Height)
            dc.DrawRectangle(_paddingFill, Nothing, New Rect(layout.Plot.Left, layout.Plot.Top, w, h))
        End Sub

        Private Sub DrawBeats(dc As DrawingContext, layout As RollLayout, dpi As Double)
            Dim stepBeats = 1
            While layout.PxPerBeat * stepBeats < 10
                stepBeats *= 2
            End While

            Dim firstBeat = Math.Max(1.0, Math.Floor(layout.ViewStartBeat))
            Dim beat = firstBeat
            While beat <= layout.TotalBeats + 0.001
                If Not layout.IsBarStart(beat) Then
                    Dim x = Math.Round(layout.X(beat)) + 0.5
                    If x > layout.Plot.Right Then Exit While
                    If x >= layout.Plot.Left Then
                        dc.DrawLine(_gridPen, New Point(x, layout.Plot.Top), New Point(x, layout.Plot.Bottom))
                    End If
                End If
                beat += stepBeats
            End While

            Dim bar = 1
            While True
                Dim barBeat = 1 + (bar - 1) * layout.BeatsPerBar
                If barBeat > layout.TotalBeats + 0.001 Then Exit While
                Dim x = Math.Round(layout.X(barBeat)) + 0.5
                If x > layout.Plot.Right Then Exit While
                If x >= layout.Plot.Left Then
                    dc.DrawLine(_barPen, New Point(x, layout.Plot.Top), New Point(x, layout.Plot.Bottom))
                    Dim label = New FormattedText(bar.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TextFace, 9, _labelBrush, dpi)
                    dc.DrawText(label, New Point(x + 3, 3))
                End If
                bar += 1
            End While

            DrawSubBeats(dc, layout)
        End Sub

        Private Sub DrawSubBeats(dc As DrawingContext, layout As RollLayout)
            Dim division = GridDivision
            If division <= 1 OrElse layout.PxPerBeat / division < 4 Then Return

            Dim firstStep = Math.Max(0, CInt(Math.Floor((layout.ViewStartBeat - 1) * division)))
            Dim stepIdx = firstStep
            While True
                Dim beat = 1 + stepIdx / CDbl(division)
                If beat > layout.TotalBeats + 0.001 Then Exit While
                If (stepIdx Mod division) <> 0 Then
                    Dim x = Math.Round(layout.X(beat)) + 0.5
                    If x > layout.Plot.Right Then Exit While
                    If x >= layout.Plot.Left Then
                        dc.DrawLine(_subGridPen, New Point(x, layout.Plot.Top), New Point(x, layout.Plot.Bottom))
                    End If
                End If
                stepIdx += 1
            End While
        End Sub

        Private Sub DrawBgmLane(dc As DrawingContext, layout As RollLayout, dpi As Double)
            Dim lane = layout.BgmLane
            If lane.IsEmpty OrElse lane.Height < 4 Then Return

            dc.DrawLine(_barPen, New Point(lane.Left, lane.Top), New Point(lane.Right, lane.Top))
            Dim label = New FormattedText("BGM", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TextFace, Math.Min(9.0, Math.Max(8.0, lane.Height - 6)), _labelBrush, dpi)
            dc.DrawText(label, New Point(GutterWidth - label.Width - 6, lane.Top + (lane.Height - label.Height) / 2))

            If Not HasBgm OrElse BgmDurationBeats <= 0 Then Return

            Dim startBeat = 1 + BgmStartBeat
            Dim left = Math.Max(lane.Left, layout.X(startBeat))
            Dim right = Math.Min(lane.Right, layout.X(startBeat + BgmDurationBeats))
            If right - left < 1 Then Return

            Dim block = New Rect(left + 1, lane.Top + 4, Math.Max(2.0, right - left - 2), Math.Max(4.0, lane.Height - 9))
            dc.DrawRoundedRectangle(_bgmFill, _bgmPen, block, 3, 3)

            Dim txt = New FormattedText(LanguageService.Translate("BGM 伴奏"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, Math.Min(10.0, Math.Max(8.0, block.Height - 4)), _bgmLabelBrush, dpi)
            If block.Width < txt.Width + 6 Then Return

            dc.PushClip(New RectangleGeometry(block))
            dc.DrawText(txt, New Point(block.X + 4, block.Y + (block.Height - txt.Height) / 2))
            dc.Pop()
        End Sub

        Private Sub DrawPencilPreview(dc As DrawingContext, layout As RollLayout)
            If _drag Is Nothing OrElse _drag.Kind <> DragKind.Pencil Then Return
            Dim startBeat = _drag.OriginalBeat
            Dim endBeat = _drag.DrawEndBeat
            If Lyric IsNot Nothing AndAlso endBeat > startBeat Then
                startBeat = SegmentLayout.FindFreeStart(Lyric, startBeat, endBeat - startBeat)
            End If

            Dim box = layout.NoteBox(startBeat, startBeat + (endBeat - _drag.OriginalBeat), _drag.OriginalSemitone)
            If box.IsEmpty Then Return

            Dim pen = New Pen(_accentPen.Brush, 1) With {
                .DashStyle = New DashStyle(New Double() {3, 3}, 0),
                .DashCap = PenLineCap.Flat
            }
            pen.Freeze()
            dc.DrawRectangle(_selectionFill, pen, box)
        End Sub

        Private Sub DrawNotes(dc As DrawingContext, layout As RollLayout, segments As IReadOnlyList(Of VoiceSegment), dpi As Double)
            Dim highlight As Integer? = If(Mode = PianoRollMode.Notes, SelectedNoteIndex, CType(Nothing, Integer?))
            For i As Integer = 0 To segments.Count - 1
                Dim st = NoteState(i, segments(i))
                Dim box = layout.NoteBox(st.BeatStart, st.BeatEnd, st.Semitone)
                If box.IsEmpty Then Continue For

                Dim selected = (highlight.HasValue AndAlso highlight.Value = i) OrElse _selectedSegmentIds.Contains(segments(i).Id)
                dc.DrawRoundedRectangle(If(selected, _noteSelectedFill, _noteFill), If(selected, _accentPen, Nothing), box, 3, 3)
            Next
        End Sub

        Private Sub DrawRests(dc As DrawingContext, layout As RollLayout, dpi As Double)
            Dim rests = RestRegions
            If rests Is Nothing OrElse rests.Count = 0 Then Return

            Dim pen = New Pen(_labelBrush, 1) With {
                .DashStyle = New DashStyle(New Double() {3, 3}, 0),
                .DashCap = PenLineCap.Flat
            }
            pen.Freeze()

            Dim label = New FormattedText(LanguageService.Translate("休止"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, 10, _labelBrush, dpi)
            For Each rest In rests
                If rest.Semitone < layout.Low OrElse rest.Semitone > layout.High Then Continue For
                Dim box = layout.NoteBox(rest.BeatStart, rest.BeatEnd, rest.Semitone)
                If box.IsEmpty Then Continue For

                dc.DrawRoundedRectangle(Nothing, pen, box, 3, 3)
                If box.Width < label.Width + 4 Then Continue For

                dc.PushClip(New RectangleGeometry(box))
                dc.DrawText(label, New Point(box.X + 3, box.Y + (box.Height - label.Height) / 2))
                dc.Pop()
            Next
        End Sub

        Private Sub DrawNoteTransitions(dc As DrawingContext, layout As RollLayout)
            Dim pen = New Pen(_accentPen.Brush, 1) With {
                .DashStyle = New DashStyle(New Double() {3, 3}, 0),
                .DashCap = PenLineCap.Flat
            }
            pen.Freeze()

            For Each band In GradientBands(layout)
                DrawGradientBand(dc, pen, layout, band.RightEdgeX, band.RightEdgeX + band.LengthX, band.Top, band.Bottom)
                DrawGradientBand(dc, pen, layout, band.LeftEdgeX - band.LengthX, band.LeftEdgeX, band.Top, band.Bottom)
            Next

            For Each handle In GradientHandles(layout)
                DrawGradientHandle(dc, layout, Math.Round(handle.X) + 0.5, handle.Top)
            Next
        End Sub

        Private Shared Iterator Function NeighborPairs(segments As IReadOnlyList(Of VoiceSegment)) As IEnumerable(Of (Previous As Integer, Current As Integer))
            Dim order = New Integer(segments.Count - 1) {}
            For i As Integer = 0 To order.Length - 1
                order(i) = i
            Next
            Array.Sort(order, Function(a, b)
                                  Dim byStart = segments(a).BeatStart.CompareTo(segments(b).BeatStart)
                                  Return If(byStart <> 0, byStart, segments(a).BeatEnd.CompareTo(segments(b).BeatEnd))
                              End Function)
            For k As Integer = 1 To order.Length - 1
                Yield (order(k - 1), order(k))
            Next
        End Function

        Private Shared Function BandBounds(prevBox As Rect, currBox As Rect) As (Top As Double, Bottom As Double)
            If prevBox.IsEmpty Then Return (currBox.Top, currBox.Bottom)
            If currBox.IsEmpty Then Return (prevBox.Top, prevBox.Bottom)
            Return (Math.Min(prevBox.Top, currBox.Top), Math.Max(prevBox.Bottom, currBox.Bottom))
        End Function

        Private Structure GradientBand
            Public SegmentIndex As Integer
            Public LeftEdgeX As Double
            Public RightEdgeX As Double
            Public LengthX As Double
            Public Top As Double
            Public Bottom As Double
        End Structure

        Private Iterator Function GradientBands(layout As RollLayout) As IEnumerable(Of GradientBand)
            Dim segments = layout.Segments
            If segments.Count < 2 Then Return

            For Each pair In NeighborPairs(segments)
                Dim previous = segments(pair.Previous)
                Dim current = segments(pair.Current)
                Dim gradient = SegmentGradientBeats(current)

                Dim prevState = NoteState(pair.Previous, previous)
                Dim currState = NoteState(pair.Current, current)

                If currState.BeatStart - prevState.BeatEnd > 0.000001 Then Continue For

                Dim prevBox = layout.NoteBox(prevState.BeatStart, prevState.BeatEnd, SemitoneOf(previous.DstPitch))
                Dim currBox = layout.NoteBox(currState.BeatStart, current.BeatEnd, SemitoneOf(current.DstPitch))
                Dim bounds = BandBounds(prevBox, currBox)
                If bounds.Bottom <= bounds.Top Then Continue For

                Dim rightEdgeX = layout.X(prevState.BeatEnd)
                Yield New GradientBand With {
                    .SegmentIndex = pair.Current,
                    .LeftEdgeX = layout.X(currState.BeatStart),
                    .RightEdgeX = rightEdgeX,
                    .LengthX = layout.X(prevState.BeatEnd + gradient) - rightEdgeX,
                    .Top = bounds.Top,
                    .Bottom = bounds.Bottom
                }
            Next
        End Function

        Private Shared Sub DrawGradientBand(dc As DrawingContext, pen As Pen, layout As RollLayout, fromX As Double, toX As Double, topY As Double, bottomY As Double)
            Dim left = Math.Min(fromX, toX)
            Dim right = Math.Max(fromX, toX)
            If right - left < 1 OrElse right < layout.Plot.Left OrElse left > layout.Plot.Right Then Return
            dc.DrawRectangle(Nothing, pen, New Rect(left, topY, right - left, bottomY - topY))
        End Sub

        Private Sub DrawGradientHandle(dc As DrawingContext, layout As RollLayout, x As Double, bandTop As Double)
            Dim tip = Math.Max(layout.Plot.Top - 3, bandTop - layout.RowHeight - 3)
            Dim baseY = tip - 8
            dc.DrawLine(_playheadPen, New Point(x, tip), New Point(x, bandTop))
            dc.DrawLine(_playheadPen, New Point(x - 8, baseY - 5), New Point(x + 8, baseY - 5))

            Dim triangle = New StreamGeometry()
            Using ctx = triangle.Open()
                ctx.BeginFigure(New Point(x - 5, baseY), isFilled:=True, isClosed:=True)
                ctx.LineTo(New Point(x + 5, baseY), True, True)
                ctx.LineTo(New Point(x, tip), True, True)
            End Using
            triangle.Freeze()
            dc.DrawGeometry(_pitchFill, Nothing, triangle)
        End Sub

        Private Structure GradientHandle
            Public SegmentIndex As Integer
            Public X As Double
            Public Top As Double
        End Structure

        Private Iterator Function GradientHandles(layout As RollLayout) As IEnumerable(Of GradientHandle)
            For Each band In GradientBands(layout)
                Dim edgeX = Math.Max(band.RightEdgeX + band.LengthX, band.LeftEdgeX)
                Yield New GradientHandle With {.SegmentIndex = band.SegmentIndex, .X = edgeX, .Top = band.Top}
            Next
        End Function

        Private Function HitGradientHandle(layout As RollLayout, position As Point) As GradientHandle?
            For Each handle In GradientHandles(layout)
                If position.Y > handle.Top + 2 OrElse position.Y < handle.Top - layout.RowHeight - 18 Then Continue For
                If Math.Abs(position.X - handle.X) > GradientGrabRadius Then Continue For
                Return handle
            Next
            Return Nothing
        End Function

        Private Function SegmentGradientBeats(segment As VoiceSegment) As Double
            Return If(Bpm <= 0, 0.0, Math.Max(0.0, segment.Transition) * Bpm / FramesPerBeatConstant)
        End Function

        Private Sub UpdateGradientDrag(drag As DragState, layout As RollLayout, position As Point)
            Dim track = Lyric
            If track Is Nothing OrElse drag.Index < 0 OrElse drag.Index >= track.Segments.Count Then Return

            Dim delta = layout.BeatAt(position.X) - drag.OriginalBeat
            Dim beats = Math.Clamp(drag.OriginalBeatEnd + delta, 0, MaxGradientBeats)
            Dim frames = Math.Round(beats * FramesPerBeatConstant / Math.Max(1.0, Bpm))
            Dim segment = track.Segments(drag.Index)
            If Math.Abs(segment.Transition - frames) < 0.5 Then Return

            If Not drag.EditBegun Then
                drag.EditBegun = True
                RaiseEvent EditStarted(Me, EventArgs.Empty)
            End If

            segment.Transition = frames
            InvalidateVisual()
        End Sub

        Private Sub DrawSelectionBox(dc As DrawingContext)
            If _drag Is Nothing OrElse _drag.Kind <> DragKind.Box Then Return
            Dim rect = BoxRect(_drag)
            If rect.Width < 1 OrElse rect.Height < 1 Then Return
            dc.DrawRectangle(_selectionFill, _selectionPen, rect)
        End Sub

        Private Shared Function BoxRect(drag As DragState) As Rect
            Dim x1 = Math.Min(drag.Start.X, drag.Current.X)
            Dim y1 = Math.Min(drag.Start.Y, drag.Current.Y)
            Return New Rect(x1, y1, Math.Abs(drag.Current.X - drag.Start.X), Math.Abs(drag.Current.Y - drag.Start.Y))
        End Function

        Private Sub DrawNoteLyrics(dc As DrawingContext, layout As RollLayout, segments As IReadOnlyList(Of VoiceSegment), dpi As Double)
            Dim textSize = Math.Min(12.0, Math.Max(9.0, layout.RowHeight - 2))
            Dim highlight As Integer? = If(Mode = PianoRollMode.Notes, SelectedNoteIndex, CType(Nothing, Integer?))

            For i As Integer = 0 To segments.Count - 1
                Dim st = NoteState(i, segments(i))
                Dim box = layout.NoteBox(st.BeatStart, st.BeatEnd, st.Semitone)
                If box.IsEmpty OrElse box.Width < 20 Then Continue For

                Dim isSel = (highlight.HasValue AndAlso highlight.Value = i) OrElse _selectedSegmentIds.Contains(segments(i).Id)
                Dim displayLyric = If(segments(i).IsLegato, "⌒ " & segments(i).Lyric, segments(i).Lyric)
                Dim txt = New FormattedText(displayLyric, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, textSize, If(isSel, _selectedNoteInk, _noteInkBrush), dpi)
                dc.PushClip(New RectangleGeometry(box))
                dc.DrawText(txt, New Point(box.X + 3, box.Y + (box.Height - txt.Height) / 2))
                dc.Pop()
            Next
        End Sub

        Private Sub DrawPitchLine(dc As DrawingContext, layout As RollLayout, points As IReadOnlyList(Of PitchPoint))
            Dim pen = New Pen(_pitchFill, 2) With {
                .StartLineCap = PenLineCap.Round,
                .EndLineCap = PenLineCap.Round,
                .LineJoin = PenLineJoin.Round
            }
            pen.Freeze()

            Dim source As IReadOnlyList(Of PitchPoint) = If(Lyric IsNot Nothing, DirectCast(Lyric.PitchLine, IReadOnlyList(Of PitchPoint)), Array.Empty(Of PitchPoint)())
            Dim indexOf = New Dictionary(Of PitchPoint, Integer)(ReferenceEqualityComparer.Instance)
            For i As Integer = 0 To source.Count - 1
                indexOf(source(i)) = i
            Next

            Dim nodes = New Point?(source.Count - 1) {}
            For i As Integer = 0 To source.Count - 1
                Dim st = PointState(i, source(i))
                nodes(i) = If(st.Semitone.HasValue, New Point(layout.X(st.Beat), layout.RowCenter(st.Semitone.Value)), CType(Nothing, Point?))
            Next

            Dim segmentById = New Dictionary(Of String, VoiceSegment)(StringComparer.Ordinal)
            For Each seg In layout.Segments
                segmentById(seg.Id) = seg
            Next

            Dim rampBeats = Math.Max(0.0, 20.0 * Bpm / 60000.0)
            Dim runs = New List(Of List(Of Point))()
            Dim run As List(Of Point) = Nothing
            Dim previousPoint As PitchPoint = Nothing
            Dim lastBeat = Double.NegativeInfinity

            For Each pt In points
                Dim idx As Integer
                Dim st = If(indexOf.TryGetValue(pt, idx), PointState(idx, pt), (Beat:=pt.Beat, Semitone:=PitchSemitone(pt)))
                If Not st.Semitone.HasValue Then
                    run = Nothing
                    previousPoint = Nothing
                    lastBeat = Double.NegativeInfinity
                    Continue For
                End If

                If previousPoint IsNot Nothing AndAlso HasTimeGap(previousPoint, pt, segmentById) Then
                    run = Nothing
                    lastBeat = Double.NegativeInfinity
                End If

                Dim drawBeat = If(st.Beat > lastBeat + 0.0001, st.Beat, lastBeat + Math.Max(0.0001, rampBeats))
                lastBeat = drawBeat

                If run Is Nothing Then
                    run = New List(Of Point)()
                    runs.Add(run)
                End If

                run.Add(New Point(layout.X(drawBeat), layout.RowCenter(st.Semitone.Value)))
                previousPoint = pt
            Next

            For Each runPts In runs
                DrawSmoothRun(dc, pen, runPts)
            Next

            Dim overlaps = SegmentLayout.Overlaps(layout.Segments)
            For i As Integer = 0 To nodes.Length - 1
                If Not nodes(i).HasValue OrElse source(i).IsEdgeAnchor Then Continue For
                Dim nodePt = nodes(i).Value

                Dim selected = (Mode = PianoRollMode.PitchLine AndAlso SelectedPitchIndex.HasValue AndAlso SelectedPitchIndex.Value = i) OrElse _selectedPoints.Contains(source(i))
                If source(i).IsTransition Then
                    DrawDiamond(dc, _pitchFill, _accentPen, nodePt, If(selected, NodeRadius + 1, NodeRadius))
                    Continue For
                End If

                If IsInsideOverlap(overlaps, source(i).Beat) Then Continue For

                DrawDiamond(dc, If(selected, _noteSelectedFill, _pitchFill), If(selected, _accentPen, Nothing), nodePt, If(selected, NodeRadius + 1, NodeRadius))
            Next
        End Sub

        Private Sub DrawPitchRaster(dc As DrawingContext, layout As RollLayout, raster As PitchRaster)
            Dim pen = New Pen(_pitchFill, 2) With {
                .StartLineCap = PenLineCap.Round,
                .EndLineCap = PenLineCap.Round,
                .LineJoin = PenLineJoin.Round
            }
            pen.Freeze()

            Dim first = Math.Max(0, raster.IndexOfBeat(layout.ViewStartBeat) - 1)
            Dim last = Math.Min(raster.Values.Count, raster.IndexOfBeat(layout.ViewStartBeat + layout.Plot.Width / Math.Max(0.000000001, layout.PxPerBeat)) + 2)
            If last <= first Then Return

            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                Dim isOpen = False
                For i As Integer = first To last - 1
                    Dim val = raster.Values(i)
                    If Not val.HasValue OrElse Double.IsNaN(val.Value) Then
                        isOpen = False
                        Continue For
                    End If

                    Dim pt = New Point(layout.X(raster.BeatOfIndex(i)), layout.RowCenter(val.Value))
                    If Not isOpen Then
                        ctx.BeginFigure(pt, isFilled:=False, isClosed:=False)
                        isOpen = True
                    Else
                        ctx.LineTo(pt, isStroked:=True, isSmoothJoin:=False)
                    End If
                Next
            End Using
            geometry.Freeze()
            dc.DrawGeometry(Nothing, pen, geometry)
        End Sub

        Private Shared Function IsInsideOverlap(overlaps As IReadOnlyList(Of SegmentLayout.Overlap), beat As Double) As Boolean
            For Each overlap In overlaps
                If beat > overlap.Start + 0.001 AndAlso beat < overlap.End - 0.001 Then Return True
            Next
            Return False
        End Function

        Private Shared Function HasTimeGap(previous As PitchPoint, current As PitchPoint, segments As IReadOnlyDictionary(Of String, VoiceSegment)) As Boolean
            If previous.SegmentId Is Nothing OrElse current.SegmentId Is Nothing OrElse previous.SegmentId = current.SegmentId Then Return False
            Dim beforeSeg As VoiceSegment = Nothing
            Dim afterSeg As VoiceSegment = Nothing
            If Not segments.TryGetValue(previous.SegmentId, beforeSeg) OrElse Not segments.TryGetValue(current.SegmentId, afterSeg) Then Return False
            Dim gap = Math.Max(afterSeg.BeatStart - beforeSeg.BeatEnd, beforeSeg.BeatStart - afterSeg.BeatEnd)
            Return gap > 0.01
        End Function

        Private Shared Sub DrawSmoothRun(dc As DrawingContext, pen As Pen, runPoints As List(Of Point))
            If runPoints.Count < 2 Then Return
            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                ctx.BeginFigure(runPoints(0), isFilled:=False, isClosed:=False)
                For i As Integer = 0 To runPoints.Count - 2
                    Dim a = runPoints(i)
                    Dim b = runPoints(i + 1)
                    Dim dx = b.X - a.X
                    If dx <= 0 Then Continue For
                    ctx.BezierTo(New Point(a.X + dx / 3, a.Y), New Point(b.X - dx / 3, b.Y), b, isStroked:=True, isSmoothJoin:=True)
                Next
            End Using
            geometry.Freeze()
            dc.DrawGeometry(Nothing, pen, geometry)
        End Sub

        Private Shared Function PitchSemitone(pt As PitchPoint) As Integer?
            If pt.Pitch Is Nothing OrElse String.Equals(pt.Pitch.Trim(), "KEEP", StringComparison.OrdinalIgnoreCase) Then
                Return Nothing
            End If
            Return SemitoneOf(pt.Pitch, 0)
        End Function

        Private Shared Sub DrawDiamond(dc As DrawingContext, fill As Brush, pen As Pen, center As Point, half As Double)
            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                ctx.BeginFigure(New Point(center.X, center.Y - half), isFilled:=True, isClosed:=True)
                ctx.LineTo(New Point(center.X + half, center.Y), True, True)
                ctx.LineTo(New Point(center.X, center.Y + half), True, True)
                ctx.LineTo(New Point(center.X - half, center.Y), True, True)
            End Using
            geometry.Freeze()
            dc.DrawGeometry(fill, pen, geometry)
        End Sub

        Private Sub DrawPlayhead(dc As DrawingContext, layout As RollLayout)
            Dim x = Math.Round(layout.X(PlayheadDisplayBeat)) + 0.5
            If x < layout.Plot.Left OrElse x > layout.Plot.Right Then Return

            Dim tip = layout.Plot.Top - 3
            Dim baseY = tip - 8
            dc.DrawLine(_playheadPen, New Point(x, tip), New Point(x, layout.Plot.Bottom))
            dc.DrawLine(_playheadPen, New Point(x - 8, baseY - 5), New Point(x + 8, baseY - 5))

            Dim triangle = New StreamGeometry()
            Using ctx = triangle.Open()
                ctx.BeginFigure(New Point(x - 5, baseY), isFilled:=True, isClosed:=True)
                ctx.LineTo(New Point(x + 5, baseY), True, True)
                ctx.LineTo(New Point(x, tip), True, True)
            End Using
            triangle.Freeze()
            dc.DrawGeometry(_pitchFill, Nothing, triangle)
        End Sub

        Private Sub DrawEmptyHint(dc As DrawingContext, layout As RollLayout, count As Integer, dpi As Double)
            If count > 0 Then Return
            Dim hintText = If(Mode = PianoRollMode.Notes,
                LanguageService.Translate("暂无发音段：右键添加音块，或从左侧声库「加入工程」"),
                LanguageService.Translate("暂无音高线：请先在音符模式添加音块"))
            Dim hint = New FormattedText(hintText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, 12, _labelBrush, dpi)
            dc.DrawText(hint, New Point(layout.Plot.Left + (layout.Plot.Width - hint.Width) / 2, layout.Plot.Top + (layout.Plot.Height - hint.Height) / 2))
        End Sub

        ' ------------------------------------------------------------------
        ' Mouse interaction
        ' ------------------------------------------------------------------
        Protected Overrides Sub OnMouseDown(e As MouseButtonEventArgs)
            MyBase.OnMouseDown(e)
            If e.ChangedButton <> MouseButton.Middle Then Return

            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Focus()
            _panning = True
            _panStartRatio = RatioInPlot(layout, e.GetPosition(Me))
            _panStartViewBeat = _viewStartBeat
            _panStartPitchScroll = _pitchScroll
            CaptureMouse()
            Cursor = Cursors.ScrollAll
            e.Handled = True
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseButtonEventArgs)
            MyBase.OnMouseUp(e)
            If e.ChangedButton <> MouseButton.Middle OrElse Not _panning Then Return
            EndPan()
            e.Handled = True
        End Sub

        Private Sub EndPan()
            _panning = False
            If IsMouseCaptured Then ReleaseMouseCapture()
            Cursor = Cursors.Arrow

            Dim layout = BuildCurrentLayout()
            If layout IsNot Nothing Then
                Dim centre = Math.Max(1.0, _viewStartBeat + layout.VisibleBeats / 2)
                If Math.Abs(centre - PlayheadDisplayBeat) < 0.000000001 Then
                    CenterViewOnPlayhead(centre)
                Else
                    PlayheadBeat = centre
                End If
            End If
            InvalidateVisual()
        End Sub

        Private Shared Function RatioInPlot(layout As RollLayout, position As Point) As Point
            Return New Point((position.X - layout.Plot.Left) / Math.Max(1.0, layout.Plot.Width), (position.Y - layout.Plot.Top) / Math.Max(1.0, layout.Plot.Height))
        End Function

        Private Sub PanTo(position As Point)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim ratio = RatioInPlot(layout, position)
            Dim rows = Math.Max(1, layout.High - layout.Low + 1)
            Dim minStart = 1 - layout.VisibleBeats / 2
            _viewStartBeat = Math.Max(minStart, _panStartViewBeat - (ratio.X - _panStartRatio.X) * layout.VisibleBeats)
            _pitchScroll = Math.Clamp(CInt(Math.Round(_panStartPitchScroll + (ratio.Y - _panStartRatio.Y) * rows)), -MaxPitchScroll, MaxPitchScroll)
            InvalidateVisual()
        End Sub

        Protected Overrides Sub OnMouseLeftButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonDown(e)
            If _panning Then
                e.Handled = True
                Return
            End If

            Focus()
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim position = e.GetPosition(Me)
            If position.X < GutterWidth AndAlso position.Y >= layout.Plot.Top AndAlso position.Y <= layout.Plot.Bottom Then
                Dim clickedSemi = Math.Clamp(layout.SemitoneAt(position.Y), layout.Low, layout.High)
                RaiseEvent PitchPreviewRequested(Me, clickedSemi)
                e.Handled = True
                Return
            End If

            If IsInLeftPadding(layout, position) Then
                e.Handled = True
                Return
            End If

            Dim headBeat = PlayheadDisplayBeat
            If Math.Abs(position.X - layout.X(headBeat)) <= PlayheadHitRadius AndAlso position.Y >= 0 AndAlso position.Y <= layout.Plot.Bottom Then
                _drag = New DragState(DragKind.Playhead, -1, position, headBeat, 0, 0)
                CaptureMouse()
                Cursor = Cursors.SizeWE
                RaiseEvent PlayheadGrabbed(Me, EventArgs.Empty)
                e.Handled = True
                Return
            End If

            If IsPencil AndAlso Mode = PianoRollMode.Notes AndAlso position.X >= layout.Plot.Left AndAlso position.X <= layout.Plot.Right AndAlso position.Y >= layout.Plot.Top AndAlso position.Y <= layout.Plot.Bottom Then
                Dim startBeat = Math.Max(1.0, Snap(layout.BeatAt(position.X)))
                _drag = New DragState(DragKind.Pencil, -1, position, startBeat, startBeat, layout.SemitoneAt(position.Y)) With {
                    .DrawEndBeat = startBeat
                }
                CaptureMouse()
                Cursor = Cursors.Cross
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If HitBgmBlock(layout, position) Then
                _drag = New DragState(DragKind.Bgm, -1, position, BgmStartBeat, 0, 0)
                CaptureMouse()
                Cursor = Cursors.SizeWE
                e.Handled = True
                Return
            End If

            Dim handle = HitGradientHandle(layout, position)
            If handle.HasValue Then
                Dim seg = Lyric.Segments(handle.Value.SegmentIndex)
                _drag = New DragState(DragKind.Gradient, handle.Value.SegmentIndex, position, layout.BeatAt(position.X), SegmentGradientBeats(seg), 0)
                CaptureMouse()
                Cursor = Cursors.SizeWE
                e.Handled = True
                Return
            End If

            If Mode = PianoRollMode.Notes Then
                Dim index = HitNote(layout, position)
                If index >= 0 Then
                    Dim segment = Lyric.Segments(index)
                    Dim box = layout.NoteBox(segment.BeatStart, segment.BeatEnd, SemitoneOf(segment.DstPitch))
                    Dim kind = DragKindAt(box, position)

                    If kind = DragKind.Note AndAlso _selectedSegmentIds.Contains(segment.Id) AndAlso (_selectedSegmentIds.Count > 1 OrElse _selectedPoints.Count > 0) Then
                        StartMultiDrag(index, position)
                    Else
                        SetSingleNoteSelection(index)
                        _drag = New DragState(kind, index, position, segment.BeatStart, segment.BeatEnd, SemitoneOf(segment.DstPitch))
                        UpdateDragPreview(Lyric, _drag)
                        CaptureMouse()
                        Cursor = If(kind = DragKind.Note, Cursors.SizeAll, Cursors.SizeWE)
                    End If
                Else
                    ClearSelection()
                    _drag = New DragState(DragKind.Box, -1, position, 0, 0, 0)
                    CaptureMouse()
                    Cursor = Cursors.Cross
                End If

                InvalidateVisual()
                e.Handled = True
                Return
            End If

            Dim pointIndex = HitPoint(layout, position)
            If pointIndex >= 0 Then
                SetSinglePointSelection(pointIndex)
                _drag = New DragState(DragKind.Point, pointIndex, position, Lyric.PitchLine(pointIndex).Beat, 0, SemitoneOf(Lyric.PitchLine(pointIndex).Pitch, 0))
                CaptureMouse()
                Cursor = Cursors.SizeAll
            Else
                ClearSelection()
                _drag = New DragState(DragKind.Box, -1, position, 0, 0, 0)
                CaptureMouse()
                Cursor = Cursors.Cross
            End If

            InvalidateVisual()
            e.Handled = True
        End Sub

        Private Sub SetSingleNoteSelection(index As Integer)
            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()
            If Lyric IsNot Nothing AndAlso index >= 0 AndAlso index < Lyric.Segments.Count Then
                _selectedSegmentIds.Add(Lyric.Segments(index).Id)
            End If
            SelectedNoteIndex = index
        End Sub

        Private Sub SetSinglePointSelection(index As Integer)
            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()
            If Lyric IsNot Nothing AndAlso index >= 0 AndAlso index < Lyric.PitchLine.Count Then
                _selectedPoints.Add(Lyric.PitchLine(index))
            End If
            SelectedPitchIndex = index
        End Sub

        Private Sub ClearSelection()
            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()
            SelectedNoteIndex = Nothing
            SelectedPitchIndex = Nothing
        End Sub

        Private Sub StartMultiDrag(index As Integer, position As Point)
            Dim track = Lyric
            Dim segment = track.Segments(index)
            _drag = New DragState(DragKind.Note, index, position, segment.BeatStart, segment.BeatEnd, SemitoneOf(segment.DstPitch))
            _drag.MultiIndices.AddRange(SelectedSegmentIndices(track))
            _drag.MultiPoints.AddRange(_selectedPoints)
            UpdateDragPreview(track, _drag)
            CaptureMouse()
            Cursor = Cursors.SizeAll
        End Sub

        Private Function SelectedSegmentIndices(track As LyricDocument) As List(Of Integer)
            Dim result = New List(Of Integer)(_selectedSegmentIds.Count)
            For i As Integer = 0 To track.Segments.Count - 1
                If _selectedSegmentIds.Contains(track.Segments(i).Id) Then
                    result.Add(i)
                End If
            Next
            Return result
        End Function

        Private Sub CompleteBoxSelection(drag As DragState)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim rect = BoxRect(drag)
            If rect.Width < BoxSelectThreshold AndAlso rect.Height < BoxSelectThreshold Then
                ClearSelection()
                Return
            End If

            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()

            Dim firstNote = -1
            Dim segments = layout.Segments
            For i As Integer = 0 To segments.Count - 1
                Dim seg = segments(i)
                Dim box = layout.NoteBox(seg.BeatStart, seg.BeatEnd, SemitoneOf(seg.DstPitch))
                If box.IsEmpty OrElse Not box.IntersectsWith(rect) Then Continue For
                _selectedSegmentIds.Add(seg.Id)
                If firstNote < 0 Then firstNote = i
            Next

            Dim firstPoint = -1
            Dim points = layout.Points
            Dim overlaps = SegmentLayout.Overlaps(segments)
            For i As Integer = 0 To points.Count - 1
                Dim pt = points(i)
                Dim semitones As Double
                If pt.Pitch Is Nothing OrElse pt.IsEdgeAnchor OrElse Not PitchMath.TryParseSemitones(pt.Pitch, semitones) Then Continue For
                If Not pt.IsTransition AndAlso IsInsideOverlap(overlaps, pt.Beat) Then Continue For

                Dim nodePt = New Point(layout.X(pt.Beat), layout.RowCenter(CInt(Math.Round(semitones))))
                If Not rect.Contains(nodePt) Then Continue For
                _selectedPoints.Add(pt)
                If firstPoint < 0 Then firstPoint = i
            Next

            If firstNote >= 0 Then
                SelectedNoteIndex = firstNote
            ElseIf Mode = PianoRollMode.Notes Then
                SelectedNoteIndex = Nothing
            End If

            If firstPoint >= 0 Then
                SelectedPitchIndex = firstPoint
            ElseIf Mode = PianoRollMode.PitchLine Then
                SelectedPitchIndex = Nothing
            End If
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)

            If _panning Then
                PanTo(e.GetPosition(Me))
                e.Handled = True
                Return
            End If

            If _brushing Then
                If e.RightButton <> MouseButtonState.Pressed Then Return
                Dim brushLayout = BuildCurrentLayout()
                If brushLayout Is Nothing Then Return

                Dim brushPos = e.GetPosition(Me)
                Dim brushBeat = Math.Max(1.0, brushLayout.BeatAt(brushPos.X))
                Dim brushSemitone = Math.Clamp(brushLayout.SemitoneAtFine(brushPos.Y), brushLayout.Low, brushLayout.High)
                PaintPitchStroke(brushBeat, brushSemitone)
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _drag Is Nothing Then
                UpdateHoverCursor(e.GetPosition(Me))
                Return
            End If

            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim position = e.GetPosition(Me)

            If _drag.Kind = DragKind.Playhead Then
                PlayheadBeat = ClampBeat(_drag.OriginalBeat + (position.X - _drag.Start.X) / layout.PxPerBeat)
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Bgm Then
                Dim nextBeat = Math.Max(0.0, Snap(_drag.OriginalBeat + (position.X - _drag.Start.X) / layout.PxPerBeat))
                If Math.Abs(nextBeat - BgmStartBeat) > 0.000000001 Then
                    If Not _drag.EditBegun Then
                        _drag.EditBegun = True
                        RaiseEvent EditStarted(Me, EventArgs.Empty)
                    End If
                    BgmStartBeat = nextBeat
                    InvalidateVisual()
                End If
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Box Then
                _drag.Current = position
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Gradient Then
                UpdateGradientDrag(_drag, layout, position)
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Pencil Then
                _drag.DrawEndBeat = Math.Max(_drag.OriginalBeat, Snap(layout.BeatAt(position.X)))
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            Dim beatDelta = Snap((position.X - _drag.Start.X) / layout.PxPerBeat)
            Dim semitoneDelta = -CInt(Math.Round((position.Y - _drag.Start.Y) / layout.RowHeight))

            If _drag.MultiIndices.Count = 0 Then
                Dim minDelta = 1 - _drag.OriginalBeat
                If beatDelta < minDelta Then beatDelta = minDelta
            End If

            Dim prevSemiDelta = _drag.SemitoneDelta
            _drag.BeatDelta = beatDelta
            _drag.SemitoneDelta = semitoneDelta
            If _drag.Kind = DragKind.Note AndAlso semitoneDelta <> prevSemiDelta Then
                RaiseEvent PitchPreviewRequested(Me, _drag.OriginalSemitone + semitoneDelta)
            End If

            Dim moved As Boolean = False
            Select Case _drag.Kind
                Case DragKind.Point
                    moved = (semitoneDelta <> 0)
                Case DragKind.Note
                    moved = (beatDelta <> 0 OrElse semitoneDelta <> 0)
                Case DragKind.NoteStart, DragKind.NoteEnd
                    moved = (beatDelta <> 0)
            End Select

            If moved AndAlso Not _drag.EditBegun Then
                _drag.EditBegun = True
                RaiseEvent EditStarted(Me, EventArgs.Empty)
            End If

            UpdateDragPreview(Lyric, _drag)
            InvalidateVisual()
            e.Handled = True
        End Sub

        Private Shared Sub UpdateDragPreview(track As LyricDocument, drag As DragState)
            drag.Shifts.Clear()
            drag.Previews.Clear()
            drag.PreviewStart = drag.OriginalBeat
            drag.PreviewEnd = drag.OriginalBeatEnd

            If drag.Kind <> DragKind.Note AndAlso drag.Kind <> DragKind.NoteStart AndAlso drag.Kind <> DragKind.NoteEnd Then Return
            If drag.Index < 0 OrElse drag.Index >= track.Segments.Count Then Return

            If drag.Kind = DragKind.Note AndAlso drag.MultiIndices.Count > 0 Then
                UpdateMultiPreview(track, drag)
                Dim main As NotePreview
                If drag.Previews.TryGetValue(drag.Index, main) Then
                    drag.PreviewStart = main.Start
                    drag.PreviewEnd = main.End
                End If
                Return
            End If

            Dim segment = track.Segments(drag.Index)
            Dim neighbors = SegmentLayout.Neighbors(track, segment)
            Dim floor = If(neighbors.Previous Is Nothing, 1.0, Math.Max(1.0, neighbors.Previous.BeatEnd))

            Dim startVal As Double
            Dim endVal As Double
            Select Case drag.Kind
                Case DragKind.Note
                    startVal = Math.Max(floor, Snap(drag.OriginalBeat + drag.BeatDelta))
                    endVal = startVal + (drag.OriginalBeatEnd - drag.OriginalBeat)
                Case DragKind.NoteStart
                    startVal = Math.Clamp(Snap(drag.OriginalBeat + drag.BeatDelta), floor, Math.Max(floor, drag.OriginalBeatEnd - MinNoteBeats))
                    endVal = drag.OriginalBeatEnd
                Case Else
                    startVal = drag.OriginalBeat
                    endVal = Math.Max(drag.OriginalBeat + MinNoteBeats, Snap(drag.OriginalBeatEnd + drag.BeatDelta))
            End Select

            drag.PreviewStart = startVal
            drag.PreviewEnd = endVal

            If neighbors.Next Is Nothing Then Return
            Dim limit = Math.Max(drag.OriginalBeatEnd, neighbors.Next.BeatStart)
            Dim overflow = endVal - limit
            If overflow <= 0.000000001 Then Return

            Dim ordered = SegmentLayout.Ordered(track)
            Dim pos = ordered.FindIndex(Function(s) ReferenceEquals(s, segment))
            If pos < 0 Then Return

            For i As Integer = pos + 1 To ordered.Count - 1
                Dim targetSeg = ordered(i)
                Dim idx = track.Segments.FindIndex(Function(s) ReferenceEquals(s, targetSeg))
                If idx >= 0 Then drag.Shifts(idx) = overflow
            Next
        End Sub

        Private Shared Sub UpdateMultiPreview(track As LyricDocument, drag As DragState)
            Dim selectedIds = New HashSet(Of String)(StringComparer.Ordinal)
            For Each idx In drag.MultiIndices
                If idx >= 0 AndAlso idx < track.Segments.Count Then selectedIds.Add(track.Segments(idx).Id)
            Next
            If selectedIds.Count = 0 Then Return

            Dim ordered = SegmentLayout.Ordered(track)
            Dim firstSelected = ordered.FindIndex(Function(s) selectedIds.Contains(s.Id))
            If firstSelected < 0 Then Return

            Dim minStart = Double.MaxValue
            For Each idx In drag.MultiIndices
                minStart = Math.Min(minStart, track.Segments(idx).BeatStart)
            Next

            Dim delta = drag.BeatDelta
            For i As Integer = 0 To ordered.Count - 1
                If selectedIds.Contains(ordered(i).Id) Then Continue For
                For j As Integer = i + 1 To ordered.Count - 1
                    If Not selectedIds.Contains(ordered(j).Id) Then Continue For
                    delta = Math.Max(delta, ordered(i).BeatEnd - ordered(j).BeatStart)
                    Exit For
                Next
            Next
            delta = Math.Max(delta, 1 - minStart)

            For Each idx In drag.MultiIndices
                Dim seg = track.Segments(idx)
                drag.Previews(idx) = New NotePreview With {
                    .OriginalStart = seg.BeatStart,
                    .OriginalEnd = seg.BeatEnd,
                    .Start = seg.BeatStart + delta,
                    .End = seg.BeatEnd + delta
                }
            Next

            Dim cursorEnd = Double.MinValue
            Dim push As Double? = Nothing
            For i As Integer = firstSelected To ordered.Count - 1
                Dim current = ordered(i)
                Dim isSel = selectedIds.Contains(current.Id)
                Dim sBeat = If(isSel, current.BeatStart + delta, current.BeatStart)
                Dim eBeat = If(isSel, current.BeatEnd + delta, current.BeatEnd)

                If Not isSel Then
                    If Not push.HasValue AndAlso cursorEnd > sBeat + 0.000000001 Then
                        push = cursorEnd - sBeat
                    End If
                    If push.HasValue Then
                        Dim shift = push.Value
                        sBeat += shift
                        eBeat += shift
                        Dim idx = track.Segments.FindIndex(Function(s) ReferenceEquals(s, current))
                        If idx >= 0 AndAlso shift > 0.000000001 Then drag.Shifts(idx) = shift
                    End If
                End If
                cursorEnd = Math.Max(cursorEnd, eBeat)
            Next
        End Sub

        Protected Overrides Sub OnMouseLeftButtonUp(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonUp(e)
            If _drag Is Nothing Then Return

            If _drag.Kind = DragKind.Pencil Then
                Dim startBeat = _drag.OriginalBeat
                Dim endBeat = Math.Max(startBeat + MinNoteBeats, _drag.DrawEndBeat)
                Dim semitone = _drag.OriginalSemitone
                _drag = Nothing
                ReleaseMouseCapture()
                Cursor = Cursors.Arrow
                RaiseEvent NoteDrawRequested(Me, New NoteDrawEventArgs(startBeat, endBeat, semitone))
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Bgm Then
                Dim edited = _drag.EditBegun
                _drag = Nothing
                ReleaseMouseCapture()
                Cursor = Cursors.Arrow
                If edited Then RaiseEvent EditCommitted(Me, EventArgs.Empty)
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Box Then
                CompleteBoxSelection(_drag)
                _drag = Nothing
                ReleaseMouseCapture()
                Cursor = Cursors.Arrow
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            If _drag.Kind = DragKind.Gradient Then
                Dim edited = _drag.EditBegun
                _drag = Nothing
                ReleaseMouseCapture()
                Cursor = Cursors.Arrow
                If edited Then RaiseEvent EditCommitted(Me, EventArgs.Empty)
                InvalidateVisual()
                e.Handled = True
                Return
            End If

            Dim kind = _drag.Kind
            CommitDrag(_drag)
            _drag = Nothing
            ReleaseMouseCapture()
            Cursor = Cursors.Arrow

            If kind = DragKind.Playhead Then
                CenterViewOnPlayhead(PlayheadDisplayBeat)
            End If

            InvalidateVisual()
            e.Handled = True
        End Sub

        Protected Overrides Sub OnMouseLeave(e As MouseEventArgs)
            MyBase.OnMouseLeave(e)
            If _drag Is Nothing AndAlso Not _panning Then Cursor = Cursors.Arrow
        End Sub

        Protected Overrides Sub OnLostMouseCapture(e As MouseEventArgs)
            MyBase.OnLostMouseCapture(e)
            If _panning Then EndPan()
            If _brushing Then
                EndPitchBrush()
                RaiseEvent EditCommitted(Me, EventArgs.Empty)
                InvalidateVisual()
            End If
        End Sub

        Protected Overrides Sub OnMouseRightButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseRightButtonDown(e)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim position = e.GetPosition(Me)
            If position.X < layout.Plot.Left OrElse position.X > layout.Plot.Right OrElse position.Y < layout.Plot.Top OrElse position.Y > layout.Plot.Bottom Then Return
            If IsInLeftPadding(layout, position) Then Return

            Dim rawBeat = Math.Max(1.0, layout.BeatAt(position.X))
            Dim semitone = Math.Clamp(layout.SemitoneAt(position.Y), layout.Low, layout.High)

            If Mode = PianoRollMode.Notes Then
                Dim hitIdx = HitNote(layout, position)
                If hitIdx >= 0 AndAlso Lyric IsNot Nothing AndAlso hitIdx < Lyric.Segments.Count Then
                    SetSingleNoteSelection(hitIdx)
                    ShowNoteContextMenu(Lyric.Segments(hitIdx))
                    Focus()
                    InvalidateVisual()
                    e.Handled = True
                    Return
                End If
                RaiseEvent NoteAddRequested(Me, New NoteAddEventArgs(Snap(rawBeat), semitone))
            Else
                BeginPitchBrush(rawBeat, layout.SemitoneAtFine(position.Y), layout.Low, layout.High)
            End If

            Focus()
            InvalidateVisual()
            e.Handled = True
        End Sub

        Private Sub ShowNoteContextMenu(seg As VoiceSegment)
            Dim menu = New ContextMenu()
            Dim addMenuItem = Sub(header As String, act As Action)
                                  Dim item = New MenuItem With {.Header = header}
                                  AddHandler item.Click, Sub() act()
                                  menu.Items.Add(item)
                              End Sub

            addMenuItem(LanguageService.Translate("上移 1 半音"), Sub()
                                                                       RaiseEvent EditStarted(Me, EventArgs.Empty)
                                                                       Dim semi = SemitoneOf(seg.DstPitch) + 1
                                                                       seg.DstPitch = PitchMath.ToPitchName(semi)
                                                                       RaiseEvent PitchPreviewRequested(Me, semi)
                                                                       RaiseEvent EditCommitted(Me, EventArgs.Empty)
                                                                       InvalidateVisual()
                                                                   End Sub)
            addMenuItem(LanguageService.Translate("下移 1 半音"), Sub()
                                                                       RaiseEvent EditStarted(Me, EventArgs.Empty)
                                                                       Dim semi = SemitoneOf(seg.DstPitch) - 1
                                                                       seg.DstPitch = PitchMath.ToPitchName(semi)
                                                                       RaiseEvent PitchPreviewRequested(Me, semi)
                                                                       RaiseEvent EditCommitted(Me, EventArgs.Empty)
                                                                       InvalidateVisual()
                                                                   End Sub)
            addMenuItem(LanguageService.Translate("设为循环区间"), Sub()
                                                                         RaiseEvent LoopRegionRequested(Me, Tuple.Create(seg.BeatStart, seg.BeatEnd))
                                                                     End Sub)
            addMenuItem(LanguageService.Translate("切换连音 (Legato)"), Sub()
                                                                              RaiseEvent EditStarted(Me, EventArgs.Empty)
                                                                              seg.IsLegato = Not seg.IsLegato
                                                                              RaiseEvent EditCommitted(Me, EventArgs.Empty)
                                                                              InvalidateVisual()
                                                                          End Sub)
            menu.Items.Add(New Separator())
            addMenuItem(LanguageService.Translate("删除选中音符 (Delete)"), Sub()
                                                                                  DeleteSelection()
                                                                              End Sub)

            menu.PlacementTarget = Me
            menu.IsOpen = True
        End Sub

        Protected Overrides Sub OnMouseRightButtonUp(e As MouseButtonEventArgs)
            MyBase.OnMouseRightButtonUp(e)
            If Not _brushing Then Return

            EndPitchBrush()
            Cursor = Cursors.Arrow

            Dim track = Lyric
            If track IsNot Nothing AndAlso track.PitchRaster IsNot Nothing Then
                track.PitchRaster.Normalize()
                If Not track.PitchRaster.HasValues Then track.PitchRaster = Nothing
            End If

            RaiseEvent EditCommitted(Me, EventArgs.Empty)
            InvalidateVisual()
            e.Handled = True
        End Sub

        Private Sub CommitDrag(drag As DragState)
            If drag.Kind = DragKind.Playhead Then Return
            Dim track = Lyric
            If track Is Nothing Then Return

            If drag.Kind = DragKind.Point Then
                If drag.Index < 0 OrElse drag.Index >= track.PitchLine.Count Then Return
                If drag.SemitoneDelta = 0 Then Return
                track.PitchLine(drag.Index).Pitch = PitchMath.ToPitchName(drag.OriginalSemitone + drag.SemitoneDelta)
                SelectedPitchIndex = drag.Index
                Return
            End If

            If drag.Index < 0 OrElse drag.Index >= track.Segments.Count Then Return
            If Not drag.EditBegun Then Return

            If drag.MultiIndices.Count > 0 Then
                CommitMultiDrag(track, drag)
                Return
            End If

            Dim startMoved = Math.Abs(drag.PreviewStart - drag.OriginalBeat) > 0.000000001
            Dim endMoved = Math.Abs(drag.PreviewEnd - drag.OriginalBeatEnd) > 0.000000001
            Dim pitchMoved = (drag.Kind = DragKind.Note AndAlso drag.SemitoneDelta <> 0)
            If Not startMoved AndAlso Not endMoved AndAlso Not pitchMoved AndAlso drag.Shifts.Count = 0 Then Return

            Dim segment = track.Segments(drag.Index)
            Dim originalStart = drag.OriginalBeat
            Dim originalEnd = drag.OriginalBeatEnd

            segment.BeatStart = drag.PreviewStart
            segment.BeatEnd = drag.PreviewEnd
            If drag.Kind = DragKind.Note Then
                segment.DstPitch = PitchMath.ToPitchName(drag.OriginalSemitone + drag.SemitoneDelta)
            End If

            For Each kv In drag.Shifts.OrderByDescending(Function(pair) If(pair.Key >= 0 AndAlso pair.Key < track.Segments.Count, track.Segments(pair.Key).BeatStart, Double.MinValue))
                If kv.Key < 0 OrElse kv.Key >= track.Segments.Count Then Continue For
                Dim other = track.Segments(kv.Key)
                Dim fromBeat = other.BeatStart
                Dim length = other.BeatEnd - other.BeatStart
                other.BeatStart += kv.Value
                other.BeatEnd += kv.Value
                MovePitchPoints(track, other.Id, kv.Value, 0)
                track.PitchRaster?.ShiftRange(fromBeat, fromBeat + length, kv.Value)
            Next

            If drag.Kind = DragKind.Note Then
                MovePitchPoints(track, segment.Id, drag.PreviewStart - originalStart, drag.SemitoneDelta)
                track.PitchRaster?.ShiftRange(originalStart, originalEnd, drag.PreviewStart - originalStart, drag.SemitoneDelta)
            Else
                ScalePitchPoints(track, segment.Id, originalStart, originalEnd, drag.PreviewStart, drag.PreviewEnd)
                track.PitchRaster?.ScaleRange(originalStart, originalEnd, drag.PreviewStart, drag.PreviewEnd)
            End If

            SegmentLayout.RemoveOverlaps(track)
            SegmentLayout.SyncTransitionPoints(track)
            RaiseEvent EditCommitted(Me, EventArgs.Empty)
        End Sub

        Private Sub CommitMultiDrag(track As LyricDocument, drag As DragState)
            Dim selectedIds = New HashSet(Of String)(StringComparer.Ordinal)
            For Each idx In drag.MultiIndices
                If idx >= 0 AndAlso idx < track.Segments.Count Then selectedIds.Add(track.Segments(idx).Id)
            Next

            Dim delta = drag.PreviewStart - drag.OriginalBeat
            Dim semitone = drag.SemitoneDelta
            If Math.Abs(delta) < 0.000000001 AndAlso semitone = 0 Then Return

            For Each kv In drag.Shifts.OrderByDescending(Function(pair) If(pair.Key >= 0 AndAlso pair.Key < track.Segments.Count, track.Segments(pair.Key).BeatStart, Double.MinValue))
                If kv.Key < 0 OrElse kv.Key >= track.Segments.Count Then Continue For
                Dim other = track.Segments(kv.Key)
                Dim fromBeat = other.BeatStart
                Dim length = other.BeatEnd - other.BeatStart
                other.BeatStart += kv.Value
                other.BeatEnd += kv.Value
                MovePitchPoints(track, other.Id, kv.Value, 0)
                track.PitchRaster?.ShiftRange(fromBeat, fromBeat + length, kv.Value)
            Next

            For Each kv In drag.Previews.OrderByDescending(Function(pair) pair.Value.OriginalStart)
                If kv.Key < 0 OrElse kv.Key >= track.Segments.Count Then Continue For
                Dim segment = track.Segments(kv.Key)
                Dim preview = kv.Value
                Dim moveDelta = preview.Start - preview.OriginalStart
                segment.BeatStart = preview.Start
                segment.BeatEnd = preview.End
                If semitone <> 0 Then
                    segment.DstPitch = PitchMath.ToPitchName(SemitoneOf(segment.DstPitch) + semitone)
                End If
                MovePitchPoints(track, segment.Id, moveDelta, semitone)
                track.PitchRaster?.ShiftRange(preview.OriginalStart, preview.OriginalEnd, moveDelta, semitone)
            Next

            For Each pt In drag.MultiPoints
                If Not track.PitchLine.Contains(pt) Then Continue For
                If pt.SegmentId IsNot Nothing AndAlso selectedIds.Contains(pt.SegmentId) Then Continue For
                pt.Beat = Math.Max(1.0, pt.Beat + delta)
                If semitone <> 0 AndAlso Not pt.IsTransition AndAlso pt.Pitch IsNot Nothing Then
                    pt.Pitch = PitchMath.ToPitchName(SemitoneOf(pt.Pitch) + semitone)
                End If
            Next

            SegmentLayout.RemoveOverlaps(track)
            SegmentLayout.SyncTransitionPoints(track)
            RaiseEvent EditCommitted(Me, EventArgs.Empty)
        End Sub

        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            MyBase.OnKeyDown(e)
            If e.Key = Key.A AndAlso Keyboard.Modifiers.HasFlag(ModifierKeys.Control) Then
                SelectAll()
                e.Handled = True
                Return
            End If

            If e.Key <> Key.Delete AndAlso e.Key <> Key.Back Then Return
            If _selectedSegmentIds.Count = 0 AndAlso _selectedPoints.Count = 0 Then Return
            DeleteSelection()
            e.Handled = True
        End Sub

        Private Sub SelectAll()
            Dim track = Lyric
            If track Is Nothing Then Return

            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()

            Dim firstNote = -1
            For i As Integer = 0 To track.Segments.Count - 1
                _selectedSegmentIds.Add(track.Segments(i).Id)
                If firstNote < 0 Then firstNote = i
            Next

            Dim overlaps = SegmentLayout.Overlaps(track.Segments)
            Dim firstPoint = -1
            For i As Integer = 0 To track.PitchLine.Count - 1
                Dim pt = track.PitchLine(i)
                Dim dummy As Double
                If pt.Pitch Is Nothing OrElse pt.IsEdgeAnchor OrElse Not PitchMath.TryParseSemitones(pt.Pitch, dummy) Then Continue For
                If Not pt.IsTransition AndAlso IsInsideOverlap(overlaps, pt.Beat) Then Continue For
                _selectedPoints.Add(pt)
                If firstPoint < 0 Then firstPoint = i
            Next

            SelectedNoteIndex = If(firstNote >= 0, firstNote, CType(Nothing, Integer?))
            If Mode = PianoRollMode.PitchLine Then
                SelectedPitchIndex = If(firstPoint >= 0, firstPoint, CType(Nothing, Integer?))
            End If
            InvalidateVisual()
        End Sub

        Protected Overrides Sub OnMouseWheel(e As MouseWheelEventArgs)
            MyBase.OnMouseWheel(e)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim direction = If(e.Delta > 0, 1, -1)
            Dim position = e.GetPosition(Me)
            Dim modifiers = Keyboard.Modifiers

            If modifiers.HasFlag(ModifierKeys.Control) Then
                ZoomBeatsAt(position.X, direction)
            ElseIf modifiers.HasFlag(ModifierKeys.Alt) Then
                ZoomPitchAt(position.Y, direction)
            ElseIf modifiers.HasFlag(ModifierKeys.Shift) Then
                PlayheadBeat = Math.Max(1.0, PlayheadDisplayBeat - direction * layout.VisibleBeats * 0.12)
            Else
                _pitchScroll = Math.Clamp(_pitchScroll + direction, -MaxPitchScroll, MaxPitchScroll)
            End If

            InvalidateVisual()
            e.Handled = True
        End Sub

        Private Sub ZoomBeatsAt(x As Double, direction As Integer)
            Dim zoom = Math.Clamp(_beatZoom * If(direction > 0, 1.25, 0.8), MinBeatZoom, MaxBeatZoom)
            If Math.Abs(zoom - _beatZoom) < 0.000001 Then Return
            _beatZoom = zoom
            CenterViewOnPlayhead(PlayheadDisplayBeat)
        End Sub

        Private Sub ZoomPitchAt(y As Double, direction As Integer)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then Return

            Dim fraction = Math.Clamp((layout.Plot.Bottom - y) / Math.Max(1.0, layout.Plot.Height), 0.0, 1.0)
            Dim semitone = layout.SemitoneAt(y)
            Dim zoom = Math.Clamp(_pitchZoom * If(direction > 0, 1.2, 1.0 / 1.2), 0.4, 3.0)
            If Math.Abs(zoom - _pitchZoom) < 0.000001 Then Return
            _pitchZoom = zoom

            Dim segs As IReadOnlyList(Of VoiceSegment) = If(Lyric IsNot Nothing, DirectCast(Lyric.Segments, IReadOnlyList(Of VoiceSegment)), Array.Empty(Of VoiceSegment)())
            Dim pts As IReadOnlyList(Of PitchPoint) = If(Lyric IsNot Nothing, DirectCast(Lyric.PitchLine, IReadOnlyList(Of PitchPoint)), Array.Empty(Of PitchPoint)())
            Dim autoRange = PitchRange(segs, pts, RestRegions, Lyric?.PitchRaster)
            Dim baseRows = autoRange.High - autoRange.Low + 1
            Dim rows = Math.Clamp(CInt(Math.Round(baseRows * _pitchZoom)), 6, MaxPitchRows)
            Dim desiredLow = semitone - fraction * (rows - 1)
            _pitchScroll = Math.Clamp(CInt(Math.Round(desiredLow)) - (autoRange.Low - (rows - baseRows) \ 2), -MaxPitchScroll, MaxPitchScroll)
        End Sub

        Private Sub DeleteSelection()
            Dim track = Lyric
            If track Is Nothing Then Return

            RaiseEvent EditStarted(Me, EventArgs.Empty)

            If _selectedSegmentIds.Count > 0 Then
                Dim ids = New HashSet(Of String)(_selectedSegmentIds, StringComparer.Ordinal)
                For Each seg In track.Segments.Where(Function(s) ids.Contains(s.Id))
                    track.PitchRaster?.ClearRange(seg.BeatStart, seg.BeatEnd)
                Next
                track.Segments.RemoveAll(Function(s) ids.Contains(s.Id))
                track.PitchLine.RemoveAll(Function(p) p.SegmentId IsNot Nothing AndAlso ids.Contains(p.SegmentId))
            End If

            If _selectedPoints.Count > 0 Then
                track.PitchLine.RemoveAll(Function(p) _selectedPoints.Contains(p))
            End If

            _selectedSegmentIds.Clear()
            _selectedPoints.Clear()
            SegmentLayout.SyncTransitionPoints(track)
            track.SortPitchLine()
            SelectedNoteIndex = Nothing
            SelectedPitchIndex = Nothing
            RaiseEvent EditCommitted(Me, EventArgs.Empty)
        End Sub

        Private Shared Sub ScalePitchPoints(track As LyricDocument, segmentId As String, originalStart As Double, originalEnd As Double, startVal As Double, endVal As Double)
            Dim originalLength = originalEnd - originalStart
            If originalLength <= 0.000000001 Then Return

            Dim changed = False
            For Each pt In track.PitchLine
                If pt.Pitch Is Nothing OrElse pt.SegmentId <> segmentId OrElse pt.IsTransition Then Continue For
                Dim ratio = (pt.Beat - originalStart) / originalLength
                pt.Beat = Math.Max(1.0, startVal + ratio * (endVal - startVal))
                changed = True
            Next
            If changed Then track.SortPitchLine()
        End Sub

        Private Shared Sub MovePitchPoints(track As LyricDocument, segmentId As String, beatDelta As Double, semitoneDelta As Integer)
            If Math.Abs(beatDelta) < 0.000000001 AndAlso semitoneDelta = 0 Then Return

            Dim changed = False
            For Each pt In track.PitchLine
                If pt.Pitch Is Nothing OrElse pt.SegmentId <> segmentId Then Continue For
                pt.Beat = Math.Max(1.0, pt.Beat + beatDelta)
                If semitoneDelta <> 0 AndAlso Not pt.IsTransition Then
                    pt.Pitch = PitchMath.ToPitchName(SemitoneOf(pt.Pitch) + semitoneDelta)
                End If
                changed = True
            Next
            If changed Then track.SortPitchLine()
        End Sub

        Private Sub BeginPitchBrush(beat As Double, semitone As Double, low As Integer, high As Integer)
            Dim track = Lyric
            If track Is Nothing Then Return

            Dim owner = track.Segments.FirstOrDefault(Function(s) beat >= s.BeatStart - 0.000000001 AndAlso beat <= s.BeatEnd + 0.000000001)
            If owner Is Nothing Then Return

            RaiseEvent EditStarted(Me, EventArgs.Empty)
            If track.PitchRaster Is Nothing Then
                track.PitchRaster = PitchRaster.FromPitchLine(track.BuildRenderPitchLine())
            End If
            If track.PitchRaster Is Nothing Then
                track.PitchRaster = New PitchRaster()
            End If

            _brushing = True
            _brushViewLocked = True
            _brushLow = low
            _brushHigh = high
            _brushLastBeat = beat
            ClipCursorToWindow()
            PaintPitchStroke(beat, semitone)
            CaptureMouse()
            Cursor = Cursors.Pen
        End Sub

        Private Sub EndPitchBrush()
            _brushing = False
            _brushViewLocked = False
            ReleaseCursorClip()
            If IsMouseCaptured Then ReleaseMouseCapture()
        End Sub

        Private Sub ClipCursorToWindow()
            Dim win = Window.GetWindow(Me)
            If win Is Nothing Then Return
            Dim handle = New WindowInteropHelper(win).Handle
            If handle = IntPtr.Zero Then Return

            Dim rect As NativeRect
            If Not GetWindowRect(handle, rect) OrElse Not ClipCursorRect(rect) Then Return
            _cursorClipped = True
        End Sub

        Private Sub ReleaseCursorClip()
            If Not _cursorClipped Then Return
            ClipCursorPtr(IntPtr.Zero)
            _cursorClipped = False
        End Sub

        <StructLayout(LayoutKind.Sequential)>
        Private Structure NativeRect
            Public Left As Integer
            Public Top As Integer
            Public Right As Integer
            Public Bottom As Integer
        End Structure

        <DllImport("user32.dll", EntryPoint:="GetWindowRect")>
        Private Shared Function GetWindowRect(hWnd As IntPtr, ByRef rect As NativeRect) As Boolean
        End Function

        <DllImport("user32.dll", EntryPoint:="ClipCursor")>
        Private Shared Function ClipCursorRect(ByRef rect As NativeRect) As Boolean
        End Function

        <DllImport("user32.dll", EntryPoint:="ClipCursor")>
        Private Shared Function ClipCursorPtr(rect As IntPtr) As Boolean
        End Function

        Private Sub PaintPitchStroke(beat As Double, semitone As Double)
            Dim track = Lyric
            Dim raster = track?.PitchRaster
            If track Is Nothing OrElse raster Is Nothing Then Return

            semitone = Math.Round(semitone, 3)
            Dim fromBeat = Math.Min(_brushLastBeat, beat)
            Dim toBeat = Math.Max(_brushLastBeat, beat)
            Dim startIdx = Math.Max(0, raster.IndexOfBeat(fromBeat))
            Dim endIdx = raster.IndexOfBeat(toBeat)
            For i As Integer = startIdx To endIdx
                Dim cellBeat = raster.BeatOfIndex(i) + raster.CellBeats / 2
                If Not track.Segments.Any(Function(s) cellBeat >= s.BeatStart - 0.000000001 AndAlso cellBeat <= s.BeatEnd + 0.000000001) Then Continue For
                raster.SetValue(i, semitone)
            Next

            _brushLastBeat = beat
            If SmoothPitch Then
                raster.Smooth(startIdx - PitchRaster.SmoothRadius, endIdx + PitchRaster.SmoothRadius, PitchRaster.SmoothRadius)
            End If
        End Sub

        Private Function NoteState(index As Integer, segment As VoiceSegment) As (BeatStart As Double, BeatEnd As Double, Semitone As Integer)
            If _drag IsNot Nothing Then
                Dim preview As NotePreview
                If _drag.Previews.TryGetValue(index, preview) Then
                    Return (preview.Start, preview.End, _drag.OriginalSemitone + _drag.SemitoneDelta)
                End If

                If _drag.Index = index AndAlso (_drag.Kind = DragKind.Note OrElse _drag.Kind = DragKind.NoteStart OrElse _drag.Kind = DragKind.NoteEnd) Then
                    Dim semi = If(_drag.Kind = DragKind.Note, _drag.OriginalSemitone + _drag.SemitoneDelta, SemitoneOf(segment.DstPitch))
                    Return (_drag.PreviewStart, _drag.PreviewEnd, semi)
                End If

                Dim shift As Double
                If _drag.Shifts.TryGetValue(index, shift) Then
                    Return (segment.BeatStart + shift, segment.BeatEnd + shift, SemitoneOf(segment.DstPitch))
                End If
            End If

            Return (segment.BeatStart, segment.BeatEnd, SemitoneOf(segment.DstPitch))
        End Function

        Private Function PointState(index As Integer, point As PitchPoint) As (Beat As Double, Semitone As Integer?)
            If _drag IsNot Nothing AndAlso _drag.Kind = DragKind.Point AndAlso _drag.Index = index Then
                Return (_drag.OriginalBeat, _drag.OriginalSemitone + _drag.SemitoneDelta)
            End If

            Dim beat = point.Beat
            Dim maybeSemitone = PitchSemitone(point)

            If _drag IsNot Nothing AndAlso _drag.Kind = DragKind.Note Then
                If _drag.Previews.Count > 0 AndAlso point.SegmentId IsNot Nothing Then
                    Dim ownerIdx = SegmentIndexOf(point.SegmentId)
                    Dim preview As NotePreview
                    If ownerIdx >= 0 AndAlso _drag.Previews.TryGetValue(ownerIdx, preview) Then
                        Dim semi = If(point.IsTransition, maybeSemitone, If(maybeSemitone.HasValue, maybeSemitone.Value + _drag.SemitoneDelta, CType(Nothing, Integer?)))
                        Return (Math.Max(1.0, beat + (preview.Start - preview.OriginalStart)), semi)
                    End If
                End If

                If _drag.MultiPoints.Contains(point) Then
                    Dim mainDelta = _drag.PreviewStart - _drag.OriginalBeat
                    Dim semi = If(point.IsTransition, maybeSemitone, If(maybeSemitone.HasValue, maybeSemitone.Value + _drag.SemitoneDelta, CType(Nothing, Integer?)))
                    Return (Math.Max(1.0, beat + mainDelta), semi)
                End If
            End If

            If _drag IsNot Nothing AndAlso point.SegmentId IsNot Nothing Then
                Dim ownerIdx = SegmentIndexOf(point.SegmentId)
                If ownerIdx >= 0 Then
                    If _drag.Kind = DragKind.Note AndAlso _drag.Index = ownerIdx Then
                        Dim semi = If(point.IsTransition, maybeSemitone, If(maybeSemitone.HasValue, maybeSemitone.Value + _drag.SemitoneDelta, CType(Nothing, Integer?)))
                        Return (Math.Max(1.0, beat + (_drag.PreviewStart - _drag.OriginalBeat)), semi)
                    End If

                    If (_drag.Kind = DragKind.NoteStart OrElse _drag.Kind = DragKind.NoteEnd) AndAlso _drag.Index = ownerIdx AndAlso maybeSemitone.HasValue Then
                        Dim originalLength = _drag.OriginalBeatEnd - _drag.OriginalBeat
                        If originalLength <= 0.000000001 Then Return (beat, maybeSemitone)
                        Dim ratio = (beat - _drag.OriginalBeat) / originalLength
                        Return (Math.Max(1.0, _drag.PreviewStart + ratio * (_drag.PreviewEnd - _drag.PreviewStart)), maybeSemitone)
                    End If

                    Dim shift As Double
                    If _drag.Shifts.TryGetValue(ownerIdx, shift) Then
                        Return (Math.Max(1.0, beat + shift), maybeSemitone)
                    End If
                End If
            End If

            Return (beat, maybeSemitone)
        End Function

        Private Function SegmentIndexOf(segmentId As String) As Integer
            Dim segments = Lyric?.Segments
            If segments Is Nothing Then Return -1
            For i As Integer = 0 To segments.Count - 1
                If segments(i).Id = segmentId Then Return i
            Next
            Return -1
        End Function

        Private Function BuildCurrentLayout() As RollLayout
            If ActualWidth <= 8 OrElse ActualHeight <= 8 Then Return Nothing
            Dim track = Lyric
            Dim segs As IReadOnlyList(Of VoiceSegment) = If(track IsNot Nothing, DirectCast(track.Segments, IReadOnlyList(Of VoiceSegment)), Array.Empty(Of VoiceSegment)())
            Dim pts As IReadOnlyList(Of PitchPoint) = If(track IsNot Nothing, DirectCast(track.PitchLine, IReadOnlyList(Of PitchPoint)), Array.Empty(Of PitchPoint)())
            Return BuildLayout(New Size(ActualWidth, ActualHeight), segs, pts, track?.PitchRaster)
        End Function

        Private Sub UpdateHoverCursor(position As Point)
            Dim layout = BuildCurrentLayout()
            If layout Is Nothing Then
                Cursor = Cursors.Arrow
                Return
            End If

            If IsInLeftPadding(layout, position) Then
                Cursor = Cursors.Arrow
                Return
            End If

            If IsPencil AndAlso Mode = PianoRollMode.Notes AndAlso position.X >= layout.Plot.Left AndAlso position.X <= layout.Plot.Right AndAlso position.Y >= layout.Plot.Top AndAlso position.Y <= layout.Plot.Bottom Then
                Cursor = Cursors.Cross
                Return
            End If

            If Math.Abs(position.X - layout.X(PlayheadDisplayBeat)) <= PlayheadHitRadius AndAlso position.Y >= 0 AndAlso position.Y <= layout.Plot.Bottom Then
                Cursor = Cursors.SizeWE
                Return
            End If

            If HitGradientHandle(layout, position).HasValue OrElse HitBgmBlock(layout, position) Then
                Cursor = Cursors.SizeWE
                Return
            End If

            If Mode = PianoRollMode.Notes Then
                Dim idx = HitNote(layout, position)
                If idx >= 0 Then
                    Dim seg = layout.Segments(idx)
                    Dim box = layout.NoteBox(seg.BeatStart, seg.BeatEnd, SemitoneOf(seg.DstPitch))
                    Cursor = If(DragKindAt(box, position) = DragKind.Note, Cursors.SizeAll, Cursors.SizeWE)
                    Return
                End If
            End If

            Cursor = Cursors.Arrow
        End Sub

        Private Shared Function DragKindAt(box As Rect, position As Point) As DragKind
            If box.IsEmpty Then Return DragKind.Note
            Dim edge = Math.Min(EdgeGrabRadius, Math.Max(2.5, box.Width / 3))
            If position.X <= box.Left + edge Then Return DragKind.NoteStart
            If position.X >= box.Right - edge Then Return DragKind.NoteEnd
            Return DragKind.Note
        End Function

        Private Function ClampBeat(beat As Double) As Double
            Dim plotWidth = Math.Max(1.0, ActualWidth - GutterWidth - RightPad)
            Dim visibleBeats = plotWidth / PxPerBeatFor(plotWidth)
            Return Math.Clamp(beat, 1.0, Math.Max(1.0, TotalBeats()) + visibleBeats)
        End Function

        Private Function PxPerBeatFor(plotWidth As Double) As Double
            Return Math.Max(4.0, Math.Max(MinPxPerBeat, plotWidth / Math.Max(1.0, TotalBeats())) * _beatZoom)
        End Function

        Private Function HitBgmBlock(layout As RollLayout, position As Point) As Boolean
            If Not HasBgm OrElse BgmDurationBeats <= 0 OrElse layout.BgmLane.IsEmpty Then Return False
            If position.Y < layout.BgmLane.Top OrElse position.Y > layout.BgmLane.Bottom Then Return False
            Dim startBeat = 1 + BgmStartBeat
            Dim left = Math.Max(layout.Plot.Left, layout.X(startBeat))
            Dim right = Math.Min(layout.Plot.Right, layout.X(startBeat + BgmDurationBeats))
            Return right - left >= 1 AndAlso position.X >= left AndAlso position.X <= right
        End Function

        Private Shared Function HitNote(layout As RollLayout, position As Point) As Integer
            Dim segments = layout.Segments
            For i As Integer = segments.Count - 1 To 0 Step -1
                Dim seg = segments(i)
                Dim box = layout.NoteBox(seg.BeatStart, seg.BeatEnd, SemitoneOf(seg.DstPitch))
                If Not box.IsEmpty AndAlso box.Contains(position) Then Return i
            Next
            Return -1
        End Function

        Private Shared Function HitPoint(layout As RollLayout, position As Point) As Integer
            Dim best = -1
            Dim bestDistance = HitRadius
            Dim points = layout.Points
            Dim overlaps = SegmentLayout.Overlaps(layout.Segments)

            For i As Integer = 0 To points.Count - 1
                Dim pt = points(i)
                Dim semitones As Double
                If pt.Pitch Is Nothing OrElse pt.IsEdgeAnchor OrElse Not PitchMath.TryParseSemitones(pt.Pitch, semitones) Then Continue For
                If Not pt.IsTransition AndAlso IsInsideOverlap(overlaps, pt.Beat) Then Continue For

                Dim nodePt = New Point(layout.X(pt.Beat), layout.RowCenter(CInt(Math.Round(semitones))))
                Dim dist = (nodePt - position).Length
                If dist <= bestDistance Then
                    bestDistance = dist
                    best = i
                End If
            Next
            Return best
        End Function

        Private Shared Function Snap(value As Double) As Double
            Return Math.Round(value / BeatSnap) * BeatSnap
        End Function

        Private Shared Function SemitoneOf(pitch As String, Optional fallback As Integer = 0) As Integer
            Dim val As Double
            Return If(pitch IsNot Nothing AndAlso PitchMath.TryParseSemitones(pitch, val), CInt(Math.Round(val)), fallback)
        End Function

        Private Shared Function PitchRange(segments As IReadOnlyList(Of VoiceSegment), points As IReadOnlyList(Of PitchPoint), rests As IReadOnlyList(Of RestRegion), Optional raster As PitchRaster = Nothing) As (Low As Integer, High As Integer)
            Dim any = False
            Dim low = 0
            Dim high = 11

            Dim extend = Sub(semitone As Integer)
                             If Not any Then
                                 low = semitone
                                 high = semitone
                                 any = True
                                 Return
                             End If
                             low = Math.Min(low, semitone)
                             high = Math.Max(high, semitone)
                         End Sub

            For Each seg In segments
                extend(SemitoneOf(seg.DstPitch))
            Next
            For Each pt In points
                Dim val As Double
                If pt.Pitch IsNot Nothing AndAlso PitchMath.TryParseSemitones(pt.Pitch, val) Then
                    extend(CInt(Math.Round(val)))
                End If
            Next
            If rests IsNot Nothing Then
                For Each r In rests
                    extend(r.Semitone)
                Next
            End If
            If raster IsNot Nothing Then
                For Each cellVal As Double? In raster.Values
                    If cellVal.HasValue AndAlso Not Double.IsNaN(cellVal.Value) Then
                        extend(CInt(Math.Round(cellVal.Value)))
                    End If
                Next
            End If

            If Not any Then Return (0, 11)

            low -= 2
            high += 2
            If high - low < 11 Then
                Dim missing = 12 - (high - low)
                low -= missing \ 2
                high += missing - missing \ 2
            End If
            Return (low, high)
        End Function

        Private Shared Function BrushOf(key As String, fallback As Color) As Brush
            Dim res = TryCast(Application.Current?.TryFindResource(key), Brush)
            Return Frozen(If(res, New SolidColorBrush(fallback)))
        End Function

        Private Shared Function PenOf(key As String, fallback As Color, thickness As Double) As Pen
            Dim b As Brush = If(key Is Nothing,
                New SolidColorBrush(fallback),
                If(TryCast(Application.Current?.TryFindResource(key), Brush), New SolidColorBrush(fallback)))
            Dim p = New Pen(b, thickness)
            p.Freeze()
            Return p
        End Function

        Private Shared Function Frozen(b As Brush) As Brush
            If b.CanFreeze AndAlso Not b.IsFrozen Then b.Freeze()
            Return b
        End Function

        Private Enum DragKind
            Note
            NoteStart
            NoteEnd
            Point
            Playhead
            Box
            Gradient
            Pencil
            Bgm
        End Enum

        Private Structure NotePreview
            Public OriginalStart As Double
            Public OriginalEnd As Double
            Public Start As Double
            Public [End] As Double
        End Structure

        Private NotInheritable Class DragState
            Public Sub New(kind As DragKind, index As Integer, start As Point, originalBeat As Double, originalBeatEnd As Double, originalSemitone As Integer)
                Me.Kind = kind
                Me.Index = index
                Me.Start = start
                Me.OriginalBeat = originalBeat
                Me.OriginalBeatEnd = originalBeatEnd
                Me.OriginalSemitone = originalSemitone
                Me.PreviewStart = originalBeat
                Me.PreviewEnd = originalBeatEnd
                Me.Current = start
            End Sub

            Public ReadOnly Property Kind As DragKind
            Public ReadOnly Property Index As Integer
            Public ReadOnly Property Start As Point
            Public ReadOnly Property OriginalBeat As Double
            Public ReadOnly Property OriginalBeatEnd As Double
            Public ReadOnly Property OriginalSemitone As Integer
            Public Property BeatDelta As Double
            Public Property SemitoneDelta As Integer
            Public Property PreviewStart As Double
            Public Property PreviewEnd As Double
            Public ReadOnly Property Shifts As New Dictionary(Of Integer, Double)()
            Public ReadOnly Property MultiIndices As New List(Of Integer)()
            Public ReadOnly Property MultiPoints As New List(Of PitchPoint)()
            Public ReadOnly Property Previews As New Dictionary(Of Integer, NotePreview)()
            Public Property Current As Point
            Public Property DrawEndBeat As Double
            Public Property EditBegun As Boolean
        End Class

        Private NotInheritable Class RollLayout
            Private ReadOnly _rows As Integer

            Public Sub New(plot As Rect, bgmLane As Rect, low As Integer, high As Integer, rows As Integer, totalBeats As Double, beatsPerBar As Integer, segments As IReadOnlyList(Of VoiceSegment), points As IReadOnlyList(Of PitchPoint), pxPerBeat As Double, viewStartBeat As Double)
                Me.Plot = plot
                Me.BgmLane = bgmLane
                Me.Low = low
                Me.High = high
                _rows = rows
                Me.TotalBeats = totalBeats
                Me.BeatsPerBar = beatsPerBar
                Me.Segments = segments
                Me.Points = points
                Me.PxPerBeat = pxPerBeat
                Me.ViewStartBeat = viewStartBeat
            End Sub

            Public ReadOnly Property Plot As Rect
            Public ReadOnly Property BgmLane As Rect
            Public ReadOnly Property Low As Integer
            Public ReadOnly Property High As Integer
            Public ReadOnly Property TotalBeats As Double
            Public ReadOnly Property BeatsPerBar As Integer
            Public ReadOnly Property Segments As IReadOnlyList(Of VoiceSegment)
            Public ReadOnly Property Points As IReadOnlyList(Of PitchPoint)
            Public ReadOnly Property RowHeight As Double
                Get
                    Return Plot.Height / _rows
                End Get
            End Property
            Public ReadOnly Property PxPerBeat As Double
            Public ReadOnly Property ViewStartBeat As Double
            Public ReadOnly Property VisibleBeats As Double
                Get
                    Return Plot.Width / PxPerBeat
                End Get
            End Property

            Public Function X(beat As Double) As Double
                Return Plot.Left + (beat - ViewStartBeat) * PxPerBeat
            End Function

            Public Function BeatAt(xVal As Double) As Double
                Return ViewStartBeat + (xVal - Plot.Left) / PxPerBeat
            End Function

            Public Function RowTop(semitone As Integer) As Double
                Return Plot.Bottom - (semitone - Low + 1) * RowHeight
            End Function

            Public Function RowCenter(semitone As Double) As Double
                Return Plot.Bottom - (semitone - Low + 0.5) * RowHeight
            End Function

            Public Function SemitoneAt(yVal As Double) As Integer
                Return Math.Clamp(Low + CInt(Math.Floor((Plot.Bottom - yVal) / RowHeight)), Low, High)
            End Function

            Public Function SemitoneAtFine(yVal As Double) As Double
                Return Math.Clamp(Low - 0.5 + (Plot.Bottom - yVal) / Math.Max(0.000000001, RowHeight), CDbl(Low), CDbl(High))
            End Function

            Public Function NoteBox(beatStart As Double, beatEnd As Double, semitone As Integer) As Rect
                Dim x1 = X(beatStart)
                Dim x2 = X(beatEnd)
                If x2 <= Plot.Left OrElse x1 >= Plot.Right Then Return Rect.Empty
                Return New Rect(x1 + 1, RowTop(semitone) + 1, Math.Max(2.0, x2 - x1 - 2), Math.Max(4.0, RowHeight - 2))
            End Function

            Public Function IsBarStart(beat As Double) As Boolean
                Dim offset = beat - 1
                Return Math.Abs(offset - Math.Round(offset / BeatsPerBar) * BeatsPerBar) < 0.000001
            End Function
        End Class
    End Class

End Namespace
