Imports System.Globalization
Imports System.Windows
Imports System.Windows.Media
Imports VocalB1.App.Services

Namespace Controls

    ''' <summary>
    ''' Compact bar chart of the seven formant targets (F1~F7) of the selected syllable.
    ''' </summary>
    Public NotInheritable Class FormantBarsView
        Inherits FrameworkElement

        Private Const MaxHz As Double = 6000.0
        Private Const LabelBand As Double = 14.0
        Private Const ValueBand As Double = 13.0

        Public Shared ReadOnly ValuesProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Values), GetType(IReadOnlyList(Of Double)), GetType(FormantBarsView),
            New FrameworkPropertyMetadata(Nothing, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Shared ReadOnly HintProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(Hint), GetType(String), GetType(FormantBarsView),
            New FrameworkPropertyMetadata(String.Empty, FrameworkPropertyMetadataOptions.AffectsRender))

        Public Property Values As IReadOnlyList(Of Double)
            Get
                Return CType(GetValue(ValuesProperty), IReadOnlyList(Of Double))
            End Get
            Set(value As IReadOnlyList(Of Double))
                SetValue(ValuesProperty, value)
            End Set
        End Property

        Public Property Hint As String
            Get
                Return CType(GetValue(HintProperty), String)
            End Get
            Set(value As String)
                SetValue(HintProperty, value)
            End Set
        End Property

        Protected Overrides Sub OnRender(dc As DrawingContext)
            Dim w = ActualWidth
            Dim h = ActualHeight
            If w < 8 OrElse h < 8 Then Return

            Dim accent = Resource("DataBrush", Color.FromRgb(&H4C, &H9A, &HFF))
            Dim dimBrush = Resource("DimBrush", Color.FromRgb(&H88, &H88, &H88))
            Dim grid = Resource("BorderBrush", Color.FromRgb(&H3A, &H3A, &H3A))
            Dim panel = Resource("PanelAltBrush", Color.FromRgb(&H22, &H22, &H22))

            dc.DrawRoundedRectangle(panel, Nothing, New Rect(0, 0, w, h), 4, 4)

            Dim vals = Values
            If vals Is Nothing OrElse vals.Count = 0 Then
                Dim emptyHint = If(Hint, LanguageService.Translate("未选择音节"))
                DrawText(dc, emptyHint, w / 2, h / 2, dimBrush, 10, TextAlignment.Center)
                Return
            End If

            Dim plotTop = ValueBand
            Dim plotBottom = h - LabelBand
            Dim plotHeight = plotBottom - plotTop
            If plotHeight <= 4 Then Return

            Dim slot = w / vals.Count
            Dim barWidth = Math.Min(30.0, slot * 0.58)

            For Each hz In New Double() {1000.0, 2000.0, 4000.0}
                Dim y = plotBottom - Fraction(hz) * plotHeight
                dc.DrawLine(New Pen(grid, 1), New Point(2, y), New Point(w - 2, y))
            Next

            For i As Integer = 0 To vals.Count - 1
                Dim hz = vals(i)
                Dim center = slot * (i + 0.5)
                Dim barHeight = Math.Max(2.0, Fraction(hz) * plotHeight)
                Dim rect = New Rect(center - barWidth / 2, plotBottom - barHeight, barWidth, barHeight)
                dc.DrawRoundedRectangle(accent, Nothing, rect, 2, 2)

                DrawText(dc, $"F{i + 1}", center, h - LabelBand / 2, dimBrush, 9, TextAlignment.Center)
                If hz > 0 Then
                    DrawText(dc, hz.ToString("0", CultureInfo.InvariantCulture), center, rect.Top - ValueBand / 2, dimBrush, 9, TextAlignment.Center)
                End If
            Next
        End Sub

        Private Shared Function Fraction(hz As Double) As Double
            If Not Double.IsFinite(hz) OrElse hz <= 0 Then Return 0
            Return Math.Min(1.0, Math.Sqrt(Math.Min(hz, MaxHz) / MaxHz))
        End Function

        Private Function Resource(key As String, fallback As Color) As SolidColorBrush
            Dim brush = TryCast(TryFindResource(key), SolidColorBrush)
            Dim color = If(brush IsNot Nothing, brush.Color, fallback)
            Dim result = New SolidColorBrush(color)
            result.Freeze()
            Return result
        End Function

        Private Sub DrawText(dc As DrawingContext, text As String, centerX As Double, centerY As Double, brush As SolidColorBrush, size As Double, alignment As TextAlignment)
            Dim formatted = New FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                New Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(Me).PixelsPerDip)
            Dim x = If(alignment = TextAlignment.Center, centerX - formatted.Width / 2, centerX)
            dc.DrawText(formatted, New Point(x, centerY - formatted.Height / 2))
        End Sub
    End Class

End Namespace
