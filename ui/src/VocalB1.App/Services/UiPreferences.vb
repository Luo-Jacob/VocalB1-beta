Imports System.IO
Imports System.Text.Json
Imports System.Text.Json.Serialization

Namespace Services

    ''' <summary>
    ''' Persisted user personalization and workspace layout preferences.
    ''' Saved under %APPDATA%\VocalB1\ui-preferences.json (or VOCALB1_UI_PREFS_PATH in tests).
    ''' </summary>
    Public NotInheritable Class UiPreferences

        Private Shared ReadOnly JsonOpts As New JsonSerializerOptions With {
            .PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            .PropertyNameCaseInsensitive = True,
            .WriteIndented = True
        }

        Public Property ThemeMode As String = "System"
        Public Property IsLightTheme As Boolean = False
        Public Property AccentPreset As String = "IceBlue"
        Public Property CustomAccentHex As String = String.Empty
        Public Property BackdropMode As String = "MicaAlt"
        Public Property CardCornerRadius As Double = 8.0
        Public Property UiScale As Double = 1.0
        Public Property MotionEnabled As Boolean = True
        Public Property ShowLeftPanel As Boolean = True
        Public Property ShowRightPanel As Boolean = True
        Public Property LeftPanelWidth As Double = 270.0
        Public Property RightPanelWidth As Double = 300.0
        Public Property WindowWidth As Double = 1480.0
        Public Property WindowHeight As Double = 900.0
        Public Property IsMaximized As Boolean = False

        <JsonIgnore>
        Public Property FilePath As String = String.Empty

        Public Shared Function ResolveDefaultPath() As String
            Dim env = Environment.GetEnvironmentVariable("VOCALB1_UI_PREFS_PATH")
            If Not String.IsNullOrWhiteSpace(env) Then
                Return env
            End If
            Return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "VocalB1",
                "ui-preferences.json")
        End Function

        Public Shared Function Load(Optional explicitPath As String = Nothing) As UiPreferences
            Dim p = If(String.IsNullOrWhiteSpace(explicitPath), ResolveDefaultPath(), explicitPath)
            Try
                If File.Exists(p) Then
                    Dim loaded = JsonSerializer.Deserialize(Of UiPreferences)(File.ReadAllText(p), JsonOpts)
                    If loaded IsNot Nothing Then
                        loaded.FilePath = p
                        loaded.ClampValues()
                        Return loaded
                    End If
                End If
            Catch
                ' Corrupted preferences never block startup
            End Try

            Return New UiPreferences With {.FilePath = p}
        End Function

        Public Sub Save()
            Try
                ClampValues()
                Dim target = If(String.IsNullOrWhiteSpace(FilePath), ResolveDefaultPath(), FilePath)
                Dim dir = Path.GetDirectoryName(target)
                If Not String.IsNullOrEmpty(dir) Then
                    Directory.CreateDirectory(dir)
                End If
                File.WriteAllText(target, JsonSerializer.Serialize(Me, JsonOpts))
            Catch
                ' Non-fatal
            End Try
        End Sub

        Public Sub ResetToDefaults()
            ThemeMode = "System"
            IsLightTheme = False
            AccentPreset = "IceBlue"
            CustomAccentHex = String.Empty
            BackdropMode = "MicaAlt"
            CardCornerRadius = 8.0
            UiScale = 1.0
            MotionEnabled = True
            ShowLeftPanel = True
            ShowRightPanel = True
            LeftPanelWidth = 270.0
            RightPanelWidth = 300.0
            WindowWidth = 1480.0
            WindowHeight = 900.0
            IsMaximized = False
            Save()
        End Sub

        Private Sub ClampValues()
            If String.IsNullOrWhiteSpace(ThemeMode) Then ThemeMode = "System"
            If Not Double.IsFinite(LeftPanelWidth) OrElse LeftPanelWidth < 200.0 Then LeftPanelWidth = 270.0
            If Not Double.IsFinite(RightPanelWidth) OrElse RightPanelWidth < 220.0 Then RightPanelWidth = 300.0
            If Not Double.IsFinite(WindowWidth) OrElse WindowWidth < 1180.0 Then WindowWidth = 1480.0
            If Not Double.IsFinite(WindowHeight) OrElse WindowHeight < 720.0 Then WindowHeight = 900.0
            If Not Double.IsFinite(CardCornerRadius) Then CardCornerRadius = 8.0
            CardCornerRadius = Math.Clamp(CardCornerRadius, 0.0, 16.0)
            If Not Double.IsFinite(UiScale) Then UiScale = 1.0
            UiScale = Math.Clamp(UiScale, 0.85, 1.2)
            If String.IsNullOrWhiteSpace(AccentPreset) Then AccentPreset = "IceBlue"
            If String.IsNullOrWhiteSpace(BackdropMode) Then BackdropMode = "MicaAlt"
        End Sub

    End Class

End Namespace
