using System.Text.Json.Serialization;

namespace VocalB1.Core.Models;

/// <summary>
/// One audio effect plugin slot attached to a singer track or the project master bus.
/// </summary>
public sealed class AudioEffectSlot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string PluginId { get; set; } = string.Empty;

    public string EffectId { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public string ConfigJson { get; set; } = "{}";

    public AudioEffectSlot Clone() => new()
    {
        Id = Id,
        PluginId = PluginId,
        EffectId = EffectId,
        DisplayName = DisplayName,
        Enabled = Enabled,
        ConfigJson = ConfigJson,
    };
}

/// <summary>One musical note inside an <see cref="InstrumentTrackDocument"/>.</summary>
public sealed class InstrumentNote
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>1-based start beat.</summary>
    public double BeatStart { get; set; } = 1.0;

    /// <summary>1-based end beat.</summary>
    public double BeatEnd { get; set; } = 2.0;

    /// <summary>MIDI note number (60 = C4, 69 = A4).</summary>
    public int MidiNote { get; set; } = 60;

    /// <summary>Normalized velocity in [0, 1].</summary>
    public double Velocity { get; set; } = 0.8;

    public string Label { get; set; } = string.Empty;

    public InstrumentNote Clone() => new()
    {
        Id = Id,
        BeatStart = BeatStart,
        BeatEnd = BeatEnd,
        MidiNote = MidiNote,
        Velocity = Velocity,
        Label = Label,
    };
}

/// <summary>
/// Optional virtual instrument track rendered by an <c>IInstrumentPlugin</c> into PCM stereo WAV
/// and mixed alongside singers and BGM without modifying the Python vocal synthesizer.
/// </summary>
public sealed class InstrumentTrackDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "乐器";

    public bool Enabled { get; set; } = true;

    public string PluginId { get; set; } = string.Empty;

    public string InstrumentId { get; set; } = string.Empty;

    public double MixGain { get; set; } = 1.0;

    /// <summary>Stereo pan in [-1, 1] (-1 = left, 0 = center, 1 = right).</summary>
    public double Pan { get; set; }

    public string ConfigJson { get; set; } = "{}";

    public List<InstrumentNote> Notes { get; set; } = [];

    [JsonIgnore]
    public double TotalBeats => Notes.Count == 0 ? 0 : Notes.Max(n => Math.Max(0, n.BeatEnd - 1.0));

    public InstrumentTrackDocument Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        PluginId = PluginId,
        InstrumentId = InstrumentId,
        MixGain = MixGain,
        Pan = Pan,
        ConfigJson = ConfigJson,
        Notes = Notes.Select(n => n.Clone()).ToList(),
    };
}

/// <summary>Runtime metadata for one custom node provided by a plugin.</summary>
public sealed class PluginNodeRuntimeDefinition
{
    public string PluginId { get; set; } = string.Empty;

    public string NodeTypeId { get; set; } = string.Empty;

    public string Title { get; set; } = "插件节点";

    public string Category { get; set; } = "插件";

    public string Color { get; set; } = "#5B4B8A";

    public NodeSocket[] Inputs { get; set; } = [new NodeSocket("输入")];

    public NodeSocket[] Outputs { get; set; } = [new NodeSocket("输出")];
}

/// <summary>Bridge contract implemented by the plugin host so Core models and evaluators can resolve plugin nodes.</summary>
public interface IPluginNodeRuntime
{
    bool TryGetDefinition(string pluginId, string nodeTypeId, out PluginNodeRuntimeDefinition? definition);

    bool TryEvaluate(
        ParameterNode node,
        int outputSocket,
        FrameGlobals globals,
        double[] inputs,
        out double result,
        out string? warning);
}

/// <summary>Global active plugin node runtime registered by the host application.</summary>
public static class PluginNodeRegistry
{
    private static readonly object Sync = new();
    private static IPluginNodeRuntime? _current;

    public static IPluginNodeRuntime? Current
    {
        get
        {
            lock (Sync)
                return _current;
        }
        set
        {
            lock (Sync)
                _current = value;
        }
    }
}
