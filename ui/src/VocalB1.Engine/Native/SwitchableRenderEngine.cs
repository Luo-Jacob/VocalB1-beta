using VocalB1.Core.Abstractions;
using VocalB1.Core.Configuration;
using VocalB1.Core.Models;
using VocalB1.Engine.Bridge;

namespace VocalB1.Engine.Native;

/// <summary>
/// Runtime-switchable facade over <see cref="NativeCEngineClient"/> and <see cref="PythonEngineClient"/>.
/// Allows users to switch between the zero-dependency C11 engine and the legacy Python WORLD bridge.
/// </summary>
public sealed class SwitchableRenderEngine : IRenderEngine
{
    private readonly EngineOptions _options;
    private readonly NativeCEngineClient _native = new();
    private readonly PythonEngineClient _python;

    public SwitchableRenderEngine(EngineOptions options)
    {
        _options = options;
        _python = new PythonEngineClient(options);
    }

    public EngineBackend ActiveBackend
    {
        get => _options.Backend;
        set
        {
            if (_options.Backend == value)
                return;
            _options.Backend = value;
            BackendChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsNativeAvailable => NativeEngineInterop.IsAvailable;

    public NativeCEngineClient NativeClient => _native;

    public string ActiveEngineDisplay => ActiveBackend == EngineBackend.NativeC
        ? (NativeEngineInterop.IsAvailable
            ? NativeEngineInterop.GetVersion()
            : "Native C11 (未编译)")
        : $"{Path.GetFileName(_options.PythonPath)} · {Path.GetFileName(_options.BridgeScriptPath)}";

    public event EventHandler? BackendChanged;

    private IRenderEngine Current => ActiveBackend == EngineBackend.NativeC ? _native : _python;

    public bool IsReady => Current.IsReady;

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        Current.InitializeAsync(cancellationToken);

    public Task<VoicebankAnalysis> AnalyzeVoicebankAsync(
        string voicebankRoot,
        IProgress<EngineEvent>? progress = null,
        CancellationToken cancellationToken = default) =>
        Current.AnalyzeVoicebankAsync(voicebankRoot, progress, cancellationToken);

    public Task<RenderResult> RenderAsync(
        RenderRequest request,
        IProgress<EngineEvent>? progress = null,
        CancellationToken cancellationToken = default) =>
        Current.RenderAsync(request, progress, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _native.DisposeAsync().ConfigureAwait(false);
        await _python.DisposeAsync().ConfigureAwait(false);
    }
}
