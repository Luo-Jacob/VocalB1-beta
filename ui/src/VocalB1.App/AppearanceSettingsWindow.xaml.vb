Imports System.Windows
Imports VocalB1.App.Services

Partial Public Class AppearanceSettingsWindow
    Inherits Window

    Public Sub New()
        InitializeComponent()
        WindowChromeHelper.Attach(Me, AppearanceWindowRoot)
        AddHandler Loaded, Sub()
                               LanguageService.Apply(Me)
                               MotionHelper.PlayWindowEntrance(AppearanceWindowRoot)
                           End Sub
    End Sub

    Private Sub OnCloseClick(sender As Object, e As RoutedEventArgs)
        Close()
    End Sub
End Class
