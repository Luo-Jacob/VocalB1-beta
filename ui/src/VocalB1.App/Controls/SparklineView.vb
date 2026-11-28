Imports System.Globalization
Imports System.Windows
Imports System.Windows.Media
Imports VocalB1.App.Services

Namespace Controls

    ''' <summary>
    ''' Minimal line chart for a modifier preview (time curve / gradient).
    ''' </summary>
    Public NotInheritable Class SparklineView
        Inherits FrameworkElement

        Public Shared ReadOnly ValuesProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Values), GetType(IReadOnlyList(Of Double)), GetType(SparklineView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly EmptyTextProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(EmptyText), GetType(String), GetType(SparklineView),
            New FrameworkPropertyMetadata("该节点没有可预览的曲线", FrameworkPropertyMetadataOptions.AffectsRender))

        Public Property Values As IReadOnlyList(Of Double)
            Get
                Return CType(GetValue(ValuesProperty), IReadOnlyList(Of Double))
            End Get
            Set(value As IReadOnlyList(Of Double))
                SetValue(ValuesProperty, value)
            End Set
        End Property

        Public Property EmptyText As String
            Get
                Return CType(GetValue(EmptyTextProperty), String)
            End Get
            Set(value As String)
                SetValue(EmptyTextProperty, value)
            End Set
        End Property

        Protected Overrides Sub OnRender(dc As DrawingContext)
            Dim w = ActualWidth
            Dim h = ActualHeight
            If w < 8 OrElse h < 8 Then Return

            Dim data = Resource("DataBrush", Color.FromRgb(&H5A, &HA9, &HFF))
            Dim dimBrush = Resource("DimBrush", Color.FromRgb(&H9A, &H9A, &H9A))
            Dim grid = Resource("BorderBrush", Color.FromRgb(&H3A, &H3A, &H3A))
            Dim panel = Resource("PanelAltBrush", Color.FromRgb(&H2A, &H2A, &H2A))

            dc.DrawRoundedRectangle(panel, Nothing, New Rect(0, 0, w, h), 4, 4)

            Dim vals = Values
            If vals Is Nothing OrElse vals.Count < 2 Then
                DrawText(dc, LanguageService.Translate(EmptyText), w / 2, h / 2, dimBrush, 10, True)
                Return
            End If

            Dim minVal = Double.MaxValue
            Dim maxVal = Double.MinValue
            For Each v In vals
                If Not Double.IsFinite(v) Then Continue For
                minVal = Math.Min(minVal, v)
                maxVal = Math.Max(maxVal, v)
            Next
            If Not Double.IsFinite(minVal) OrElse Not Double.IsFinite(maxVal) Then Return
            If maxVal - minVal < 0.000000001 Then
                maxVal = minVal + 1
                minVal -= 1
            End If

            Const pad As Double = 10
            Dim plotWidth = w - pad * 2
            Dim plotHeight = h - pad * 2

            Dim mapY As Func(Of Double, Double) = Function(v) pad + (1 - (v - minVal) / (maxVal - minVal)) * plotHeight

            If minVal < 0 AndAlso maxVal > 0 Then
                Dim zero = mapY(0)
                dc.DrawLine(New Pen(grid, 1), New Point(pad, zero), New Point(w - pad, zero))
            End If

            Dim stepX = plotWidth / (vals.Count - 1)
            Dim geometry = New StreamGeometry()
            Using ctx = geometry.Open()
                ctx.BeginFigure(New Point(pad, mapY(vals(0))), True, True)
                For i As Integer = 1 To vals.Count - 1
                    ctx.LineTo(New Point(pad + stepX * i, mapY(vals(i))), True, False)
                Next
            End Using
            geometry.Freeze()

            Dim outline = New StreamGeometry()
            Using ctx = outline.Open()
                ctx.BeginFigure(New Point(pad, mapY(vals(0))), False, False)
                For i As Integer = 1 To vals.Count - 1
                    ctx.LineTo(New Point(pad + stepX * i, mapY(vals(i))), False, False)
                Next
            End Using
            outline.Freeze()

            dc.DrawGeometry(New SolidColorBrush(Color.FromArgb(46, data.Color.R, data.Color.G, data.Color.B)), Nothing, geometry)
            Dim pen = New Pen(data, 1.6)
            pen.Freeze()
            dc.DrawGeometry(Nothing, pen, outline)

            DrawText(dc, maxVal.ToString("0.##", CultureInfo.InvariantCulture), pad + 2, pad + 4, dimBrush, 9, False)
            DrawText(dc, minVal.ToString("0.##", CultureInfo.InvariantCulture), pad + 2, h - pad - 4, dimBrush, 9, False)
        End Sub

        Private Function Resource(key As String, fallback As Color) As SolidColorBrush
            Dim brush = TryCast(TryFindResource(key), SolidColorBrush)
            Dim result = New SolidColorBrush(If(brush IsNot Nothing, brush.Color, fallback))
            result.Freeze()
            Return result
        End Function

        Private Sub DrawText(dc As DrawingContext, text As String, centerX As Double, centerY As Double, brush As SolidColorBrush, size As Double, centered As Boolean)
            Dim formatted = New FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                New Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(Me).PixelsPerDip)
            Dim x = If(centered, centerX - formatted.Width / 2, centerX)
            dc.DrawText(formatted, New Point(x, centerY - formatted.Height / 2))
        End Sub
    End Class

End Namespace
