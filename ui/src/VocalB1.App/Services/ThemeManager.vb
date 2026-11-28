Imports System.Windows
Imports System.Windows.Media
Imports Microsoft.Win32

Namespace Services

    ''' <summary>
    ''' System/Dark/Light theme + accent preset + custom hex color + card corner radius coordination.
    ''' Replaces Application.Resources.MergedDictionaries(0) so all DynamicResource consumers update atomically.
    ''' </summary>
    Public Module ThemeManager

        Private Const DarkPalette As String = "pack://application:,,,/VocalB1;component/Themes/Palette.Dark.xaml"
        Private Const LightPalette As String = "pack://application:,,,/VocalB1;component/Themes/Palette.Light.xaml"

        Private _isLight As Boolean
        Private _themeMode As String = "System"
        Private _accentPreset As String = "IceBlue"
        Private _customAccentHex As String = String.Empty
        Private _backdropMode As String = "MicaAlt"
        Private _cardCornerRadius As Double = 8.0

        Public ReadOnly Property IsLight As Boolean
            Get
                Return _isLight
            End Get
        End Property

        Public ReadOnly Property CurrentThemeMode As String
            Get
                Return _themeMode
            End Get
        End Property

        Public ReadOnly Property CurrentAccentPreset As String
            Get
                Return _accentPreset
            End Get
        End Property

        Public ReadOnly Property CurrentBackdropMode As String
            Get
                Return _backdropMode
            End Get
        End Property

        Public Event Changed As EventHandler

        Public Function DetectSystemIsLight() As Boolean
            Try
                Using key = Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
                    Dim val = key?.GetValue("AppsUseLightTheme")
                    If TypeOf val Is Integer Then
                        Return CInt(val) <> 0
                    End If
                End Using
            Catch
            End Try
            Return False
        End Function

        Public Sub Apply(light As Boolean, Optional accentPreset As String = Nothing, Optional backdropMode As String = Nothing)
            ApplyMode(If(light, "Light", "Dark"), accentPreset, backdropMode, _customAccentHex, _cardCornerRadius)
        End Sub

        Public Sub ApplyMode(
            themeMode As String,
            Optional accentPreset As String = Nothing,
            Optional backdropMode As String = Nothing,
            Optional customAccentHex As String = Nothing,
            Optional cardCornerRadius As Double? = Nothing)

            If Not String.IsNullOrWhiteSpace(themeMode) Then _themeMode = themeMode
            If Not String.IsNullOrWhiteSpace(accentPreset) Then _accentPreset = accentPreset
            If Not String.IsNullOrWhiteSpace(backdropMode) Then _backdropMode = backdropMode
            If customAccentHex IsNot Nothing Then _customAccentHex = customAccentHex.Trim()
            If cardCornerRadius.HasValue Then _cardCornerRadius = Math.Clamp(cardCornerRadius.Value, 0.0, 16.0)

            Dim light As Boolean
            Select Case _themeMode
                Case "Light"
                    light = True
                Case "Dark"
                    light = False
                Case Else
                    light = DetectSystemIsLight()
            End Select

            Dim app = Application.Current
            If app Is Nothing Then Return

            Dim palette = New ResourceDictionary With {
                .Source = New Uri(If(light, LightPalette, DarkPalette), UriKind.Absolute)
            }

            ApplyAccentOverrides(palette, light, _accentPreset, _customAccentHex)
            palette("DawCardCornerRadius") = New CornerRadius(_cardCornerRadius)

            Dim merged = app.Resources.MergedDictionaries
            If merged.Count = 0 Then
                merged.Add(palette)
            Else
                merged(0) = palette
            End If

            _isLight = light
            RaiseEvent Changed(Nothing, EventArgs.Empty)
        End Sub

        Private Sub ApplyAccentOverrides(palette As ResourceDictionary, light As Boolean, preset As String, customHex As String)
            Dim accentColor As Color
            Dim softColor As Color
            Dim dataColor As Color

            If Not String.IsNullOrWhiteSpace(customHex) AndAlso TryParseHexColor(customHex, dataColor) Then
                accentColor = BlendColor(dataColor, If(light, Colors.Black, Colors.White), If(light, 0.12, 0.22))
                softColor = BlendColor(dataColor, If(light, Color.FromRgb(&HE2, &HE8, &HF0), Color.FromRgb(&H16, &H1A, &H22)), If(light, 0.72, 0.74))
            Else
                Dim accentHex As String
                Dim softHex As String
                Dim dataHex As String

                Select Case preset
                    Case "CyberViolet"
                        accentHex = If(light, "#6D28D9", "#C084FC")
                        softHex = If(light, "#DDD6FE", "#2E1F47")
                        dataHex = If(light, "#7C3AED", "#A855F7")
                    Case "StudioAmber"
                        accentHex = If(light, "#B45309", "#FBBF24")
                        softHex = If(light, "#FDE68A", "#3D2B14")
                        dataHex = If(light, "#D97706", "#F59E0B")
                    Case "Graphite"
                        accentHex = If(light, "#334155", "#CBD5E1")
                        softHex = If(light, "#CBD5E1", "#2B3240")
                        dataHex = If(light, "#1D4ED8", "#5AA9FF")
                    Case Else
                        accentHex = If(light, "#1D4ED8", "#79C0FF")
                        softHex = If(light, "#CBDDF8", "#1B2F48")
                        dataHex = If(light, "#2563EB", "#58A6FF")
                End Select

                accentColor = CType(ColorConverter.ConvertFromString(accentHex), Color)
                softColor = CType(ColorConverter.ConvertFromString(softHex), Color)
                dataColor = CType(ColorConverter.ConvertFromString(dataHex), Color)
            End If

            palette("AccentColor") = accentColor
            palette("AccentSoftColor") = softColor
            palette("DataColor") = dataColor

            palette("AccentBrush") = CreateFrozenBrush(accentColor)
            palette("AccentSoftBrush") = CreateFrozenBrush(softColor)
            palette("DataBrush") = CreateFrozenBrush(dataColor)
        End Sub

        Public Function TryParseHexColor(raw As String, ByRef color As Color) As Boolean
            If String.IsNullOrWhiteSpace(raw) Then Return False
            Dim s = raw.Trim()
            If Not s.StartsWith("#"c) Then s = "#" & s
            If s.Length <> 7 AndAlso s.Length <> 9 Then Return False
            Try
                Dim obj = ColorConverter.ConvertFromString(s)
                If TypeOf obj Is Color Then
                    color = CType(obj, Color)
                    Return True
                End If
            Catch
            End Try
            Return False
        End Function

        Private Function BlendColor(c1 As Color, c2 As Color, t As Double) As Color
            Dim r = CByte(Math.Clamp(c1.R * (1.0 - t) + c2.R * t, 0, 255))
            Dim g = CByte(Math.Clamp(c1.G * (1.0 - t) + c2.G * t, 0, 255))
            Dim b = CByte(Math.Clamp(c1.B * (1.0 - t) + c2.B * t, 0, 255))
            Return Color.FromRgb(r, g, b)
        End Function

        Private Function CreateFrozenBrush(color As Color) As SolidColorBrush
            Dim brush = New SolidColorBrush(color)
            brush.Freeze()
            Return brush
        End Function

    End Module

End Namespace
