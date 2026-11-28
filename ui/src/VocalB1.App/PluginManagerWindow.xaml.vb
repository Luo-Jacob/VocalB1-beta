Imports System.Diagnostics
Imports System.IO
Imports System.Windows
Imports VocalB1.App.Services
Imports VocalB1.App.ViewModels

Partial Public Class PluginManagerWindow
    Inherits Window

    Public Sub New()
        InitializeComponent()
        WindowChromeHelper.Attach(Me, PluginWindowRoot)
        AddHandler Loaded, Sub()
                               LanguageService.Apply(Me)
                               MotionHelper.PlayWindowEntrance(PluginWindowRoot)
                           End Sub
    End Sub

    Private Sub OnOpenPluginsFolderClick(sender As Object, e As RoutedEventArgs)
        Dim vm = TryCast(DataContext, MainViewModel)
        Dim dir = vm?.PluginsDirectoryText
        If String.IsNullOrWhiteSpace(dir) Then Return
        Directory.CreateDirectory(dir)
        Process.Start(New ProcessStartInfo(dir) With {.UseShellExecute = True})
    End Sub

    Private Sub OnCloseClick(sender As Object, e As RoutedEventArgs)
        Close()
    End Sub
End Class
