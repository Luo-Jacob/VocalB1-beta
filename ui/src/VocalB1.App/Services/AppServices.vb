Imports System.IO
Imports VocalB1.Core.Abstractions
Imports VocalB1.Core.Configuration
Imports VocalB1.Engine.Native
Imports VocalB1.PluginHost

Namespace Services

    ''' <summary>
    ''' Composition root: explicitly creates and holds all services including the plugin host and switchable C/Python engine.
    ''' </summary>
    Public NotInheritable Class AppServices
        Implements IAsyncDisposable

        Public ReadOnly Property Options As EngineOptions
        Public ReadOnly Property SwitchableEngine As SwitchableRenderEngine
        Public ReadOnly Property Engine As IRenderEngine
        Public ReadOnly Property Playback As IAudioPlayback
        Public ReadOnly Property Plugins As PluginManager

        Private Sub New(options As EngineOptions, switchableEngine As SwitchableRenderEngine, playback As IAudioPlayback, plugins As PluginManager)
            Me.Options = options
            Me.SwitchableEngine = switchableEngine
            Me.Engine = switchableEngine
            Me.Playback = playback
            Me.Plugins = plugins
        End Sub

        Public Shared Function Create() As AppServices
            Dim options = EngineOptions.Discover()
            Dim settingsPath = Path.Combine(options.RepositoryRoot, "ui", "engine.settings.json")
            If File.Exists(settingsPath) Then
                options = EngineOptions.Load(settingsPath)
            End If

            Dim pluginsDir = PluginManager.DiscoverPluginsDirectory(options.RepositoryRoot)
            Return New AppServices(
                options,
                New SwitchableRenderEngine(options),
                New WaveOutPlayback(),
                New PluginManager(pluginsDir))
        End Function

        Public Function DisposeAsync() As ValueTask Implements IAsyncDisposable.DisposeAsync
            Return New ValueTask(DisposeInternalAsync())
        End Function

        Private Async Function DisposeInternalAsync() As Task
            Try
                Plugins.Dispose()
            Catch
            End Try
            Dim disposable = TryCast(Playback, IDisposable)
            disposable?.Dispose()
            Await Engine.DisposeAsync().ConfigureAwait(False)
        End Function
    End Class

End Namespace
