Imports System.IO
Imports System.Windows
Imports System.Windows.Media
Imports System.Windows.Threading
Imports VocalB1.App.Services
Imports VocalB1.Engine.Audio
Imports VocalB1.Engine.Native

Namespace Controls

    ''' <summary>
    ''' Professional DAW-style status bar spectrum visualizer with dual-color vertical gradient
    ''' and slow-falling peak-hold caps. Driven by C11 FFT during playback (0% idle CPU at rest).
    ''' </summary>
    Public NotInheritable Class AudioSpectrumView
        Inherits FrameworkElement

        Private Const BarCount As Integer = 18

        Public Shared ReadOnly IsPlayingProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(IsPlaying), GetType(Boolean), GetType(AudioSpectrumView),
            New PropertyMetadata(False, AddressOf OnActivityPropertyChanged))

        Public Shared ReadOnly IsBusyProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(IsBusy), GetType(Boolean), GetType(AudioSpectrumView),
            New PropertyMetadata(False, AddressOf OnActivityPropertyChanged))

        Public Shared ReadOnly AudioPathProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(AudioPath), GetType(String), GetType(AudioSpectrumView),
            New PropertyMetadata(Nothing, AddressOf OnAudioPathChanged))

        Public Shared ReadOnly PlayheadSecondsProperty As DependencyProperty = DependencyProperty.Register(
            NameOf(PlayheadSeconds), GetType(Double), GetType(AudioSpectrumView),
            New PropertyMetadata(0.0))

        Private ReadOnly _bars(BarCount - 1) As Double
        Private ReadOnly _peaks(BarCount - 1) As Double
        Private ReadOnly _targets(BarCount - 1) As Double
        Private ReadOnly _fftWindow(511) As Double
        Private ReadOnly _timer As DispatcherTimer

        Private _cachedPath As String
        Private _cachedMono As Double()
        Private _cachedSampleRate As Integer = 44100
        Private _busyPhase As Double

        Private _activeBarBrush As Brush
        Private _peakCapBrush As Brush
        Private _idleBarBrush As Brush
        Private ReadOnly _onThemeChanged As EventHandler

        Public Sub New()
            Width = 124
            Height = 22
            SnapsToDevicePixels = True
            _timer = New DispatcherTimer(DispatcherPriority.Render) With {
                .Interval = TimeSpan.FromMilliseconds(33)
            }
            _onThemeChanged = Sub(s, e)
                                  InvalidateBrushCache()
                                  InvalidateVisual()
                              End Sub
            AddHandler _timer.Tick, AddressOf OnTick
            AddHandler Loaded, Sub(s, e)
                                   InvalidateBrushCache()
                                   AddHandler ThemeManager.Changed, _onThemeChanged
                               End Sub
            AddHandler Unloaded, Sub(s, e)
                                     _timer.Stop()
                                     RemoveHandler ThemeManager.Changed, _onThemeChanged
                                 End Sub
        End Sub

        Public Property IsPlaying As Boolean
            Get
                Return CBool(GetValue(IsPlayingProperty))
            End Get
            Set(value As Boolean)
                SetValue(IsPlayingProperty, value)
            End Set
        End Property

        Public Property IsBusy As Boolean
            Get
                Return CBool(GetValue(IsBusyProperty))
            End Get
            Set(value As Boolean)
                SetValue(IsBusyProperty, value)
            End Set
        End Property

        Public Property AudioPath As String
            Get
                Return TryCast(GetValue(AudioPathProperty), String)
            End Get
            Set(value As String)
                SetValue(AudioPathProperty, value)
            End Set
        End Property

        Public Property PlayheadSeconds As Double
            Get
                Return CDbl(GetValue(PlayheadSecondsProperty))
            End Get
            Set(value As Double)
                SetValue(PlayheadSecondsProperty, value)
            End Set
        End Property

        Private Shared Sub OnActivityPropertyChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
            Dim view = TryCast(d, AudioSpectrumView)
            view?.EnsureTimerState()
        End Sub

        Private Shared Sub OnAudioPathChanged(d As DependencyObject, e As DependencyPropertyChangedEventArgs)
            Dim view = TryCast(d, AudioSpectrumView)
            If view IsNot Nothing Then
                view._cachedPath = Nothing
                view._cachedMono = Nothing
            End If
        End Sub

        Private Sub EnsureTimerState()
            If IsPlaying OrElse IsBusy Then
                If Not _timer.IsEnabled Then _timer.Start()
            Else
                InvalidateVisual()
            End If
        End Sub

        Private Sub InvalidateBrushCache()
            _activeBarBrush = Nothing
            _peakCapBrush = Nothing
            _idleBarBrush = Nothing
        End Sub

        Private Sub EnsureBrushes()
            If _activeBarBrush IsNot Nothing Then Return
            Dim cData = ResolveColor("DataColor", Colors.CornflowerBlue)
            Dim cAccent = ResolveColor("AccentColor", Colors.LightSkyBlue)
            Dim cBorder = ResolveColor("BorderColor", Colors.Gray)

            Dim grad = New LinearGradientBrush(cAccent, cData, New Point(0, 0), New Point(0, 1))
            grad.Freeze()
            _activeBarBrush = grad

            Dim cap = New SolidColorBrush(cAccent)
            cap.Freeze()
            _peakCapBrush = cap

            Dim idle = New SolidColorBrush(Color.FromArgb(120, cBorder.R, cBorder.G, cBorder.B))
            idle.Freeze()
            _idleBarBrush = idle
        End Sub

        Private Function ResolveColor(key As String, fallback As Color) As Color
            Dim obj = TryFindResource(key)
            If TypeOf obj Is Color Then Return CType(obj, Color)
            Return fallback
        End Function

        Private Sub EnsureAudioLoaded()
            Dim path = AudioPath
            If String.IsNullOrWhiteSpace(path) OrElse Not File.Exists(path) Then
                _cachedMono = Nothing
                _cachedPath = Nothing
                Return
            End If
            If String.Equals(path, _cachedPath, StringComparison.OrdinalIgnoreCase) AndAlso _cachedMono IsNot Nothing Then
                Return
            End If

            Try
                Dim pcm = PluginAudioPipeline.ReadWav(path)
                Dim mono(CInt(pcm.FrameCount) - 1) As Double
                For i As Integer = 0 To mono.Length - 1
                    mono(i) = 0.5 * (pcm.Left(i) + pcm.Right(i))
                Next
                _cachedMono = mono
                _cachedSampleRate = Math.Max(8000, pcm.SampleRate)
                _cachedPath = path
            Catch
                _cachedMono = Nothing
                _cachedPath = path
            End Try
        End Sub

        Private Sub OnTick(sender As Object, e As EventArgs)
            If IsPlaying Then
                EnsureAudioLoaded()
                If _cachedMono IsNot Nothing AndAlso _cachedMono.Length > 0 Then
                    Dim center = CInt(Math.Floor(PlayheadSeconds * _cachedSampleRate))
                    center = Math.Clamp(center, 0, Math.Max(0, _cachedMono.Length - _fftWindow.Length))
                    Dim copyCount = Math.Min(_fftWindow.Length, _cachedMono.Length - center)
                    Array.Clear(_fftWindow, 0, _fftWindow.Length)
                    If copyCount > 0 Then
                        Array.Copy(_cachedMono, center, _fftWindow, 0, copyCount)
                    End If

                    If Not NativeEngineInterop.ComputeSpectrumBars(_fftWindow.AsSpan(), _cachedSampleRate, _targets.AsSpan()) Then
                        Dim rms = 0.0
                        For i As Integer = 0 To copyCount - 1
                            rms += _fftWindow(i) * _fftWindow(i)
                        Next
                        rms = Math.Sqrt(rms / Math.Max(1, copyCount))
                        For b As Integer = 0 To BarCount - 1
                            Dim taper = 1.0 - Math.Abs(b - (BarCount - 1) * 0.35) / BarCount
                            _targets(b) = Math.Clamp(rms * 3.0 * taper, 0.05, 1.0)
                        Next
                    End If
                Else
                    _busyPhase += 0.25
                    For b As Integer = 0 To BarCount - 1
                        _targets(b) = 0.15 + 0.25 * (0.5 + 0.5 * Math.Sin(_busyPhase + b * 0.45))
                    Next
                End If
            ElseIf IsBusy Then
                _busyPhase += 0.22
                For b As Integer = 0 To BarCount - 1
                    Dim wave = 0.5 + 0.5 * Math.Sin(_busyPhase - b * 0.42)
                    _targets(b) = 0.12 + 0.62 * wave * wave
                Next
            Else
                Array.Clear(_targets, 0, _targets.Length)
            End If

            Dim activeEnergy = 0.0
            For b As Integer = 0 To BarCount - 1
                Dim target = _targets(b)
                Dim coeff = If(target > _bars(b), 0.50, 0.19)
                _bars(b) = _bars(b) + (target - _bars(b)) * coeff
                If _bars(b) < 0.015 AndAlso target < 0.015 Then _bars(b) = 0.0

                If _bars(b) >= _peaks(b) Then
                    _peaks(b) = _bars(b)
                Else
                    _peaks(b) = Math.Max(_bars(b), _peaks(b) - 0.024)
                End If
                activeEnergy += _bars(b) + _peaks(b)
            Next

            InvalidateVisual()
            If Not IsPlaying AndAlso Not IsBusy AndAlso activeEnergy < 0.025 Then
                _timer.Stop()
            End If
        End Sub

        Protected Overrides Sub OnRender(dc As DrawingContext)
            MyBase.OnRender(dc)
            Dim w = ActualWidth
            Dim h = ActualHeight
            If w <= 4 OrElse h <= 4 Then Return

            EnsureBrushes()

            Dim slotW = w / BarCount
            Dim barW = Math.Max(2.5, slotW - 2.2)

            For b As Integer = 0 To BarCount - 1
                Dim level = Math.Clamp(_bars(b), 0.0, 1.0)
                Dim peak = Math.Clamp(_peaks(b), 0.0, 1.0)
                Dim bh = Math.Max(2.5, level * (h - 3.0))
                Dim x = b * slotW + 1.0
                Dim y = h - bh

                If level > 0.03 Then
                    dc.DrawRoundedRectangle(_activeBarBrush, Nothing, New Rect(x, y, barW, bh), 1.3, 1.3)
                Else
                    dc.DrawRoundedRectangle(_idleBarBrush, Nothing, New Rect(x, h - 2.5, barW, 2.5), 1.0, 1.0)
                End If

                If peak > 0.08 Then
                    Dim py = Math.Max(0.0, h - peak * (h - 3.0) - 2.0)
                    dc.DrawRoundedRectangle(_peakCapBrush, Nothing, New Rect(x, py, barW, 1.6), 0.8, 0.8)
                End If
            Next
        End Sub

    End Class

End Namespace
