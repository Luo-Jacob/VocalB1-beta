namespace VocalB1.Core.Models;

/// <summary>
/// A singer data-block: the render-facing wrapper around one voicebank, one lyric score and one
/// parameter set. It owns no stage position; the synthesizer is called once per singer and the
/// resulting WAVs are summed.
/// </summary>
public sealed class SingerDocument : IDatablock
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "歌手";

    public bool FakeUser { get; set; }

    /// <summary>Voicebank root directory used to resolve phonemes and measure formants.</summary>
    public string LibraryRoot { get; set; } = string.Empty;

    /// <summary>Bound lyric score; a lyric belongs to exactly one singer.</summary>
    public string? LyricId { get; set; }

    /// <summary>Bound shared parameter set; many singers may reference the same one.</summary>
    public string? ParameterSetId { get; set; }

    /// <summary>When false the singer is ignored by validation and rendering.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>When true only soloed singers render.</summary>
    public bool Solo { get; set; }

    /// <summary>Linear mix gain applied after synthesis (1.0 = unchanged).</summary>
    public double MixGain { get; set; } = 1.0;

    /// <summary>Static stereo pan position (-1 = left, 0 = center, 1 = right).</summary>
    public double Pan { get; set; } = 0.0;

    /// <summary>Per-singer formant / gender shift in semitones (-12..12).</summary>
    public double FormantShift { get; set; } = 0.0;

    /// <summary>Per-singer sub-harmonic growl intensity (0..1).</summary>
    public double Growl { get; set; } = 0.0;

    /// <summary>
    /// Optional X/Y/Z motion curves. When enabled the singer is rendered as stereo with a per-frame pan and
    /// distance rolloff computed by <see cref="SpatialSolver"/>; disabled keeps the mono output untouched.
    /// </summary>
    public SpatialTrajectory Spatial { get; set; } = new();

    /// <summary>
    /// Singer-level overlay graph. It is evaluated after the shared parameter set's graph; an output node
    /// whose input is unwired receives the shared value for that key, so a singer can adjust a shared
    /// parameter without forking the data-block.
    /// </summary>
    public ParameterNodeGraph Graph { get; set; } = new();

    /// <summary>Optional audio effect plugins applied to this singer's synthesized WAV.</summary>
    public List<AudioEffectSlot> Effects { get; set; } = [];

    public SingerDocument Clone() => new()
    {
        Id = Id,
        Name = Name,
        FakeUser = FakeUser,
        LibraryRoot = LibraryRoot,
        LyricId = LyricId,
        ParameterSetId = ParameterSetId,
        Enabled = Enabled,
        Solo = Solo,
        MixGain = MixGain,
        Pan = Pan,
        FormantShift = FormantShift,
        Growl = Growl,
        Spatial = Spatial.Clone(),
        Graph = Graph.Clone(),
        Effects = Effects.Select(e => e.Clone()).ToList(),
    };
}
