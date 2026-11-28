Imports System.Windows
Imports System.Windows.Media
Imports System.Windows.Media.Animation

Namespace Services

    ''' <summary>
    ''' Refined, allocation-light WPF entrance, tab-switch, and overlay transitions.
    ''' Animates only Opacity and local RenderTransform so DynamicResource palettes stay untouched.
    ''' </summary>
    Public Module MotionHelper

        Public Property Enabled As Boolean = True

        Private ReadOnly EaseOut As IEasingFunction = New CubicEase With {.EasingMode = EasingMode.EaseOut}

        Public Sub PlayWindowEntrance(target As FrameworkElement)
            If Not Enabled OrElse target Is Nothing Then Return
            Dim translate = EnsureTranslate(target)
            target.Opacity = 0.0
            translate.Y = 8.0

            Dim fade = New DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220)) With {.EasingFunction = EaseOut}
            Dim slide = New DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(220)) With {.EasingFunction = EaseOut}

            target.BeginAnimation(UIElement.OpacityProperty, fade)
            translate.BeginAnimation(TranslateTransform.YProperty, slide)
        End Sub

        Public Sub PlayContentTransition(target As FrameworkElement)
            If Not Enabled OrElse target Is Nothing Then Return
            Dim translate = EnsureTranslate(target)
            target.Opacity = 0.35
            translate.Y = 6.0

            Dim fade = New DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(170)) With {.EasingFunction = EaseOut}
            Dim slide = New DoubleAnimation(6.0, 0.0, TimeSpan.FromMilliseconds(170)) With {.EasingFunction = EaseOut}

            target.BeginAnimation(UIElement.OpacityProperty, fade)
            translate.BeginAnimation(TranslateTransform.YProperty, slide)
        End Sub

        Public Sub PlayOverlayEntrance(target As FrameworkElement)
            If Not Enabled OrElse target Is Nothing Then Return
            Dim scale = EnsureScale(target)
            target.RenderTransformOrigin = New Point(0.5, 0.5)
            target.Opacity = 0.0
            scale.ScaleX = 0.96
            scale.ScaleY = 0.96

            Dim fade = New DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) With {.EasingFunction = EaseOut}
            Dim sx = New DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(180)) With {.EasingFunction = EaseOut}
            Dim sy = New DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(180)) With {.EasingFunction = EaseOut}

            target.BeginAnimation(UIElement.OpacityProperty, fade)
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx)
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy)
        End Sub

        Public Sub PlayPanelEntrance(target As FrameworkElement)
            If Not Enabled OrElse target Is Nothing Then Return
            target.Opacity = 0.0
            Dim fade = New DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)) With {.EasingFunction = EaseOut}
            target.BeginAnimation(UIElement.OpacityProperty, fade)
        End Sub

        Private Function EnsureTranslate(target As FrameworkElement) As TranslateTransform
            Dim existing = TryCast(target.RenderTransform, TranslateTransform)
            If existing IsNot Nothing AndAlso Not existing.IsFrozen Then Return existing
            Dim created = New TranslateTransform()
            target.RenderTransform = created
            Return created
        End Function

        Private Function EnsureScale(target As FrameworkElement) As ScaleTransform
            Dim existing = TryCast(target.RenderTransform, ScaleTransform)
            If existing IsNot Nothing AndAlso Not existing.IsFrozen Then Return existing
            Dim created = New ScaleTransform(1.0, 1.0)
            target.RenderTransform = created
            Return created
        End Function

    End Module

End Namespace
