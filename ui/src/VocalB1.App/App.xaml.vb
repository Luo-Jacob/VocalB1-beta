Imports System.Windows
Imports VocalB1.App.Services
Imports VocalB1.App.ViewModels

Partial Public Class App
    Inherits Application

    Private _services As AppServices

    Protected Overrides Sub OnStartup(e As StartupEventArgs)
        MyBase.OnStartup(e)

        _services = AppServices.Create()
        Dim viewModel = New MainViewModel(_services)

        Dim window = New MainWindow With {.DataContext = viewModel}
        MainWindow = window
        window.Show()
    End Sub

    Protected Overrides Sub OnExit(e As ExitEventArgs)
        Try
            Dim shutdown = _services?.DisposeAsync().AsTask()
            If shutdown IsNot Nothing AndAlso Not shutdown.Wait(TimeSpan.FromSeconds(5)) Then
                ' Avoid hanging UI teardown on child process shutdown
            End If
        Catch
            ' Do not throw during shutdown
        End Try

        MyBase.OnExit(e)
    End Sub
End Class
