using System.Text.Json.Serialization;
using System.Windows;
using VocalB1.Core.Models;

namespace VocalB1.PluginSdk;

/// <summary>Indicates whether a plugin ships officially or comes from community authors.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginOrigin
{
    Official,
    Community,
}

/// <summary>Metadata deserialized from <c>plugin.json</c> inside a plugin folder.</summary>
public sealed class PluginManifest
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Version { get; set; } = "1.0.0";

    public string Author { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public PluginOrigin Origin { get; set; } = PluginOrigin.Community;

    public string EntryAssembly { get; set; } = string.Empty;

    public string EntryType { get; set; } = string.Empty;

    public string MinHostVersion { get; set; } = "2.1.0";

    public List<string> Capabilities { get; set; } = [];
}

/// <summary>Host context exposed to loaded plugins.</summary>
public interface IPluginHostContext
{
    ProjectDocument CurrentProject { get; }

    SingerDocument? SelectedSinger { get; }

    LyricDocument? SelectedLyric { get; }

    ParameterSet? SelectedParameterSet { get; }

    string RepositoryRoot { get; }

    string PluginsDirectory { get; }

    void Log(string level, string message);

    /// <summary>
    /// Mutates the current project inside an undoable transaction and refreshes the host UI.
    /// </summary>
    void CommitProjectEdit(string description, Action<ProjectDocument> edit);

    void RequestRefresh();

    void ShowMessage(string title, string message);

    event EventHandler? ProjectChanged;

    event EventHandler? SelectionChanged;
}

/// <summary>Base contract implemented by every VocalB1 plugin.</summary>
public interface IVocalPlugin
{
    string Id { get; }

    string Name { get; }

    string Version { get; }

    string Author { get; }

    string Description { get; }

    PluginOrigin Origin { get; }

    void Initialize(IPluginHostContext host);

    void Shutdown();
}

/// <summary>Descriptor for a batch score / lyric / pitch operation.</summary>
public sealed class ScoreActionDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Category { get; set; } = "乐谱处理";

    public string Description { get; set; } = string.Empty;
}

/// <summary>Plugin that runs batch edits on lyrics, notes, or pitch curves.</summary>
public interface IScoreProcessorPlugin : IVocalPlugin
{
    IReadOnlyList<ScoreActionDescriptor> GetScoreActions();

    void ExecuteScoreAction(string actionId, IPluginHostContext host);
}

/// <summary>Descriptor for a menu item / tool window launched from the host UI.</summary>
public sealed class PluginMenuItemDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Category { get; set; } = "工具";

    public string Description { get; set; } = string.Empty;
}

/// <summary>Plugin that provides standalone WPF tool windows (VB.NET or C#).</summary>
public interface IUiExtensionPlugin : IVocalPlugin
{
    IReadOnlyList<PluginMenuItemDescriptor> GetMenuItems();

    Window? CreateToolWindow(string itemId, IPluginHostContext host);
}

/// <summary>Descriptor for an embedded workspace view ("其他 UI") tab inside the main window.</summary>
public sealed class WorkspaceViewDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;
}

/// <summary>Plugin that contributes custom workspace tabs / alternate UI views to the main window.</summary>
public interface IWorkspaceViewPlugin : IVocalPlugin
{
    IReadOnlyList<WorkspaceViewDescriptor> GetWorkspaceViews();

    FrameworkElement CreateWorkspaceView(string viewId, IPluginHostContext host);
}

/// <summary>Descriptor for a managed post-processing audio effect.</summary>
public sealed class AudioEffectDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string DefaultConfigJson { get; set; } = "{}";
}

/// <summary>Plugin that processes stereo PCM audio after Python synthesis or on the master mix.</summary>
public interface IAudioEffectPlugin : IVocalPlugin
{
    IReadOnlyList<AudioEffectDescriptor> GetEffects();

    void ProcessAudio(string effectId, double[] left, double[] right, int sampleRate, string configJson);

    FrameworkElement? CreateEffectEditor(string effectId, string configJson, Action<string> onConfigChanged);
}

/// <summary>Descriptor for a virtual instrument ("其他乐器").</summary>
public sealed class InstrumentDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string DefaultConfigJson { get; set; } = "{}";
}

/// <summary>Stereo PCM audio rendered by an <see cref="IInstrumentPlugin"/>.</summary>
public sealed class InstrumentRenderResult
{
    public double[] Left { get; set; } = Array.Empty<double>();

    public double[] Right { get; set; } = Array.Empty<double>();

    public int SampleRate { get; set; } = 44100;
}

/// <summary>Plugin that renders virtual instrument tracks into stereo PCM to mix with vocals.</summary>
public interface IInstrumentPlugin : IVocalPlugin
{
    IReadOnlyList<InstrumentDescriptor> GetInstruments();

    InstrumentRenderResult RenderNotes(
        string instrumentId,
        IReadOnlyList<InstrumentNote> notes,
        double bpm,
        int sampleRate,
        double totalDurationSeconds,
        string configJson);

    FrameworkElement? CreateInstrumentEditor(string instrumentId, string configJson, Action<string> onConfigChanged);
}

/// <summary>File format descriptor for import/export plugins.</summary>
public sealed class FileFormatDescriptor
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Extension { get; set; } = string.Empty;

    public string Filter { get; set; } = string.Empty;
}

public interface IProjectImporterPlugin : IVocalPlugin
{
    IReadOnlyList<FileFormatDescriptor> GetImportFormats();

    ProjectDocument? ImportProject(string formatId, string filePath, IPluginHostContext host);

    LyricDocument? ImportLyric(string formatId, string filePath, IPluginHostContext host);
}

public interface IProjectExporterPlugin : IVocalPlugin
{
    IReadOnlyList<FileFormatDescriptor> GetExportFormats();

    void ExportProject(string formatId, ProjectDocument project, string filePath, IPluginHostContext host);
}

/// <summary>Descriptor for a custom node inside <see cref="ParameterNodeGraph"/>.</summary>
public sealed class PluginNodeDescriptor
{
    public string NodeTypeId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Category { get; set; } = "插件";

    public string Color { get; set; } = "#5B4B8A";

    public NodeSocket[] Inputs { get; set; } = [new NodeSocket("输入")];

    public NodeSocket[] Outputs { get; set; } = [new NodeSocket("输出")];
}

/// <summary>Plugin that contributes custom nodes evaluated per synthesis frame.</summary>
public interface INodePlugin : IVocalPlugin
{
    IReadOnlyList<PluginNodeDescriptor> GetNodes();

    double EvaluateNode(string nodeTypeId, int outputSocket, FrameGlobals globals, double[] inputs, string configJson);
}
