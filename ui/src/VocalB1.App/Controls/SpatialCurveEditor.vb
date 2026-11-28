Imports System.Globalization
Imports System.Windows
Imports System.Windows.Input
Imports System.Windows.Media
Imports VocalB1.App.Services
Imports VocalB1.Core.Models

Namespace Controls

    ''' <summary>
    ''' Editable X/Y/Z spatial trajectory for one singer.
    ''' </summary>
    Public NotInheritable Class SpatialCurveEditor
        Inherits FrameworkElement

        Private Const GutterWidth As Double = 66
        Private Const RightPad As Double = 8
        Private Const TopPad As Double = 6
        Private Const BottomPad As Double = 6
        Private Const LaneGap As Double = 8
        Private Const NodeRadius As Double = 4.5
        Private Const HitRadius As Double = 9
        Private Const BeatSnap As Double = 0.25
        Private Const MinBeats As Double = 8
        Private Const DefaultBeats As Double = 16

        Private Shared ReadOnly TextFace As New Typeface(
            New FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)

        Private Shared ReadOnly AxisColors As Color() = {
            Color.FromRgb(&H4F, &HA3, &HFF),
            Color.FromRgb(&H5E, &HCB, &H9B),
            Color.FromRgb(&HE8, &HA3, &H3D)
        }

        Private Shared ReadOnly AxisTitles As String() = {"X 声像", "Y 远近", "Z 高度"}

        Private Structure DragState
            Public Axis As Integer
            Public Point As SpatialPoint
        End Structure

        Private Structure LayoutInfo
            Public PlotLeft As Double
            Public PlotRight As Double
            Public Top As Double
            Public LaneHeight As Double

            Public Function Lane(axis As Integer) As Rect
                Dim laneTop = Top + axis * (LaneHeight + LaneGap)
                Return New Rect(PlotLeft, laneTop, Math.Max(0, PlotRight - PlotLeft), LaneHeight)
            End Function

            Public Function AxisAt(yVal As Double) As Integer
                For axis As Integer = 0 To 2
                    Dim r = Lane(axis)
                    If yVal >= r.Top - LaneGap / 2 AndAlso yVal <= r.Bottom + LaneGap / 2 Then
                        Return axis
                    End If
                Next
                Return -1
            End Function

            Public Function X(beat As Double, beats As Double) As Double
                Return PlotLeft + Math.Max(0, PlotRight - PlotLeft) * Math.Clamp(beat / Math.Max(0.000000001, beats), 0, 1)
            End Function

            Public Function BeatAt(xVal As Double, beats As Double) As Double
                Dim w = Math.Max(0.000000001, PlotRight - PlotLeft)
                Return Math.Clamp((xVal - PlotLeft) / w, 0, 1) * beats
            End Function

            Public Function Y(val As Double, r As Rect) As Double
                Return r.Top + r.Height / 2 * (1 - Math.Clamp(val, -1, 1))
            End Function
        End Structure

        Private _panelFill As Brush = Brushes.Transparent
        Private _labelBrush As Brush = Brushes.Gray
        Private _textBrush As Brush = Brushes.White
        Private _borderPen As New Pen()
        Private _gridPen As New Pen()
        Private _centerPen As New Pen()
        Private _hintPen As New Pen()
        Private _drag As DragState?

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
                                 End Sub
        End Sub

        Public Shared ReadOnly TrajectoryProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Trajectory), GetType(SpatialTrajectory), GetType(SpatialCurveEditor),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender, AddressOf OnTrajectoryChanged))

        Public Shared ReadOnly TotalBeatsProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(TotalBeats), GetType(Double), GetType(SpatialCurveEditor),
            New FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Property Trajectory As SpatialTrajectory
            Get
                Return CType(GetValue(TrajectoryProperty), SpatialTrajectory)
            End Get
            Set(value As SpatialTrajectory)
                SetValue(TrajectoryProperty, value)
            End Set
        End Property

        Public Property TotalBeats As Double
            Get
                Return CDbl(GetValue(TotalBeatsProperty))
            End Get
            Set(value As Double)
                SetValue(TotalBeatsProperty, value)
            End Set
        End Property

        Private Shared Sub OnTrajectoryChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
            Dim editor = TryCast(d, SpatialCurveEditor)
            If editor IsNot Nothing Then editor._drag = Nothing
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
            _textBrush = BrushOf("TextBrush", If(light, Color.FromRgb(&H1C, &H1C, &H1C), Color.FromRgb(&HE4, &HE4, &HE4)))
            _borderPen = PenOf("BorderBrush", If(light, Color.FromRgb(&HC8, &HC8, &HC8), Color.FromRgb(&H3A, &H3A, &H3A)), 1)
            _gridPen = PenOf(Nothing, If(light, Color.FromRgb(&HE8, &HE8, &HE8), Color.FromRgb(&H27, &H27, &H27)), 1)
            _centerPen = PenOf(Nothing, If(light, Color.FromRgb(&HB0, &HB0, &HB0), Color.FromRgb(&H4A, &H4A, &H4A)), 1)
            _hintPen = PenOf(Nothing, If(light, Color.FromRgb(&HD0, &HD0, &HD0), Color.FromRgb(&H38, &H38, &H38)), 1)
        End Sub

        Protected Overrides Sub OnRender(dc As DrawingContext)
            Dim w = ActualWidth
            Dim h = ActualHeight
            If w <= 0 OrElse h <= 0 Then Return

            dc.DrawRoundedRectangle(_panelFill, _borderPen, New Rect(0.5, 0.5, w - 1, h - 1), 4, 4)

            Dim layout = GetLayout()
            If layout.LaneHeight <= 2 Then Return

            Dim beats = GetBeats()
            For axis As Integer = 0 To 2
                DrawLane(dc, axis, layout.Lane(axis), layout, beats)
            Next
        End Sub

        Private Sub DrawLane(dc As DrawingContext, axis As Integer, lane As Rect, layout As LayoutInfo, beats As Double)
            dc.DrawRoundedRectangle(Nothing, _hintPen, lane, 3, 3)

            Dim beat As Double = 0
            While beat <= beats + 0.000001
                Dim x = layout.X(beat, beats)
                dc.DrawLine(If(Math.Abs(beat Mod 4) < 0.000001, _centerPen, _gridPen),
                            New Point(x, lane.Top), New Point(x, lane.Bottom))
                beat += 1
            End While

            Dim centerY = lane.Top + lane.Height / 2
            dc.DrawLine(_centerPen, New Point(layout.PlotLeft, centerY), New Point(layout.PlotRight, centerY))

            dc.DrawText(Text(LanguageService.Translate(AxisTitles(axis)), 11, _textBrush), New Point(8, lane.Top + 5))

            Dim pts = Points(axis)
            Dim stroke = New Pen(Brush(AxisColors(axis)), 1.6)
            stroke.Freeze()

            Dim pos As Func(Of SpatialPoint, Point) = Function(p) New Point(
                layout.X(Math.Clamp(p.Beat, 0, beats), beats),
                layout.Y(Math.Clamp(p.Value, -1, 1), lane))

            If pts.Count = 0 Then
                dc.DrawText(Text(LanguageService.Translate("无关键帧（居中）"), 10, _labelBrush), New Point(layout.PlotLeft + 8, lane.Top + 4))
                Return
            End If

            If pts.Count > 1 Then
                Dim geometry = New StreamGeometry()
                Using ctx = geometry.Open()
                    ctx.BeginFigure(pos(pts(0)), False, False)
                    For i As Integer = 1 To pts.Count - 1
                        ctx.LineTo(pos(pts(i)), True, False)
                    Next
                End Using
                geometry.Freeze()
                dc.DrawGeometry(Nothing, stroke, geometry)
            End If

            For Each pt In pts
                Dim center = pos(pt)
                Dim selected = _drag.HasValue AndAlso ReferenceEquals(_drag.Value.Point, pt)
                Dim fill = If(selected, _textBrush, Brush(AxisColors(axis)))
                dc.DrawEllipse(fill, Nothing, center, NodeRadius, NodeRadius)
            Next
        End Sub

        Protected Overrides Sub OnMouseLeftButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonDown(e)
            If Trajectory Is Nothing Then Return

            Dim layout = GetLayout()
            Dim beats = GetBeats()
            Dim position = e.GetPosition(Me)
            Dim hit As DragState = Nothing

            If TryHit(position, layout, beats, hit) Then
                _drag = hit
            Else
                Dim axis = layout.AxisAt(position.Y)
                If axis < 0 Then Return

                Dim lane = layout.Lane(axis)
                Dim pt = SpatialTrajectory.CreatePoint(
                    Math.Clamp(SnapBeat(layout.BeatAt(position.X, beats)), 0, beats),
                    Math.Clamp(1 - 2 * (position.Y - lane.Top) / Math.Max(1, lane.Height), -1, 1))
                pt.Value = Math.Round(pt.Value, 3)
                Points(axis).Add(pt)
                Sort(axis)
                _drag = New DragState With {.Axis = axis, .Point = pt}
            End If

            CaptureMouse()
            InvalidateVisual()
            e.Handled = True
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            If Not _drag.HasValue Then Return
            Dim drag = _drag.Value

            Dim layout = GetLayout()
            Dim beats = GetBeats()
            Dim position = e.GetPosition(Me)
            Dim lane = layout.Lane(drag.Axis)

            drag.Point.Beat = Math.Clamp(SnapBeat(layout.BeatAt(position.X, beats)), 0, beats)
            drag.Point.Value = Math.Round(Math.Clamp(1 - 2 * (position.Y - lane.Top) / Math.Max(1, lane.Height), -1, 1), 3)
            Sort(drag.Axis)
            InvalidateVisual()
        End Sub

        Protected Overrides Sub OnMouseLeftButtonUp(e As MouseButtonEventArgs)
            MyBase.OnMouseLeftButtonUp(e)
            ReleaseMouseCapture()
            _drag = Nothing
            Trajectory?.Normalize()
            InvalidateVisual()
        End Sub

        Protected Overrides Sub OnMouseRightButtonDown(e As MouseButtonEventArgs)
            MyBase.OnMouseRightButtonDown(e)
            Dim layout = GetLayout()
            Dim beats = GetBeats()
            Dim hit As DragState = Nothing
            If Not TryHit(e.GetPosition(Me), layout, beats, hit) Then Return

            If Points(hit.Axis).Remove(hit.Point) Then
                InvalidateVisual()
                e.Handled = True
            End If
        End Sub

        Private Function TryHit(position As Point, layout As LayoutInfo, beats As Double, ByRef hit As DragState) As Boolean
            For axis As Integer = 0 To 2
                Dim lane = layout.Lane(axis)
                For Each pt In Points(axis)
                    Dim center = New Point(layout.X(Math.Clamp(pt.Beat, 0, beats), beats),
                                           layout.Y(Math.Clamp(pt.Value, -1, 1), lane))
                    If (center - position).Length <= HitRadius Then
                        hit = New DragState With {.Axis = axis, .Point = pt}
                        Return True
                    End If
                Next
            Next
            hit = Nothing
            Return False
        End Function

        Private Shared Function SnapBeat(beat As Double) As Double
            Return Math.Round(beat / BeatSnap, MidpointRounding.AwayFromZero) * BeatSnap
        End Function

        Private Function GetBeats() As Double
            Dim beats = If(Double.IsFinite(TotalBeats) AndAlso TotalBeats > 0, TotalBeats, DefaultBeats)
            Return Math.Max(MinBeats, beats)
        End Function

        Private Function Points(axis As Integer) As List(Of SpatialPoint)
            Dim t = Trajectory
            If t Is Nothing Then Return New List(Of SpatialPoint)()

            Dim list As List(Of SpatialPoint) = If(axis = 0, t.X, If(axis = 1, t.Y, t.Z))
            If list Is Nothing Then
                list = New List(Of SpatialPoint)()
                If axis = 0 Then
                    t.X = list
                ElseIf axis = 1 Then
                    t.Y = list
                Else
                    t.Z = list
                End If
            End If
            Return list
        End Function

        Private Sub Sort(axis As Integer)
            Points(axis).Sort(Function(a, b) a.Beat.CompareTo(b.Beat))
        End Sub

        Private Function GetLayout() As LayoutInfo
            Dim h = ActualHeight
            Dim laneHeight = Math.Max(0, (h - TopPad - BottomPad - 2 * LaneGap) / 3)
            Return New LayoutInfo With {
                .PlotLeft = GutterWidth,
                .PlotRight = ActualWidth - RightPad,
                .Top = TopPad,
                .LaneHeight = laneHeight
            }
        End Function

        Private Function Text(textValue As String, size As Double, brushValue As Brush) As FormattedText
            Return New FormattedText(textValue, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, size, brushValue, VisualTreeHelper.GetDpi(Me).PixelsPerDip)
        End Function

        Private Shared Function Brush(color As Color) As Brush
            Dim b = New SolidColorBrush(color)
            b.Freeze()
            Return b
        End Function

        Private Shared Function BrushOf(key As String, fallback As Color) As Brush
            Dim res = TryCast(Application.Current?.TryFindResource(key), Brush)
            Return Freeze(If(res, New SolidColorBrush(fallback)))
        End Function

        Private Shared Function PenOf(key As String, fallback As Color, thickness As Double) As Pen
            Dim b As Brush = If(key Is Nothing,
                New SolidColorBrush(fallback),
                If(TryCast(Application.Current?.TryFindResource(key), Brush), New SolidColorBrush(fallback)))
            Dim p = New Pen(b, thickness)
            p.Freeze()
            Return p
        End Function

        Private Shared Function Freeze(b As Brush) As Brush
            If b.CanFreeze AndAlso Not b.IsFrozen Then b.Freeze()
            Return b
        End Function
    End Class

End Namespace
