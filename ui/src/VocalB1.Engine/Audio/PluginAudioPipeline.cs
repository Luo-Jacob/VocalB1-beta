namespace VocalB1.Engine.Audio;

using VocalB1.Core.Models;

/// <summary>Decoded stereo PCM audio buffer in [-1, 1].</summary>
public sealed class PcmStereoAudio
{
    public PcmStereoAudio(double[] left, double[] right, int sampleRate)
    {
        Left = left;
        Right = right;
        SampleRate = sampleRate;
    }

    public double[] Left { get; }

    public double[] Right { get; }

    public int SampleRate { get; }

    public int FrameCount => Math.Min(Left.Length, Right.Length);
}

/// <summary>
/// Managed audio pipeline helpers for audio-effect and virtual-instrument plugins.
/// Operates solely on WAV/PCM files produced by or mixed alongside the Python engine.
/// </summary>
public static class PluginAudioPipeline
{
    public static PcmStereoAudio ReadWav(string path)
    {
        var pcm = BgmMixer.Decode(path);
        return new PcmStereoAudio(pcm.Left, pcm.Right, pcm.SampleRate);
    }

    public static string WriteWav(string outputPath, PcmStereoAudio audio, int bitDepth = 16)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var totalFrames = audio.FrameCount;
        var bytesPerFrame = BgmMixer.BytesPerFrame(bitDepth);
        using var output = File.Create(outputPath);
        BgmMixer.WriteHeader(output, audio.SampleRate, (long)totalFrames * bytesPerFrame, bitDepth);

        const int chunkFrames = 4096;
        var buffer = new byte[chunkFrames * bytesPerFrame];
        var cursor = 0;
        while (cursor < totalFrames)
        {
            var count = Math.Min(chunkFrames, totalFrames - cursor);
            for (var f = 0; f < count; f++)
            {
                var idx = cursor + f;
                var frameOffset = f * bytesPerFrame;
                BgmMixer.WriteSample(buffer.AsSpan(frameOffset, bytesPerFrame / 2), audio.Left[idx], bitDepth);
                BgmMixer.WriteSample(buffer.AsSpan(frameOffset + bytesPerFrame / 2, bytesPerFrame / 2), audio.Right[idx], bitDepth);
            }

            output.Write(buffer, 0, count * bytesPerFrame);
            cursor += count;
        }

        return outputPath;
    }

    /// <summary>
    /// Applies enabled effect slots to <paramref name="inputWavPath"/> and writes <paramref name="outputWavPath"/>.
    /// Missing or disabled plugins are skipped with a warning so rendering never fails silently or crashes.
    /// </summary>
    public static string ApplyEffectChain(
        string inputWavPath,
        string outputWavPath,
        IReadOnlyList<AudioEffectSlot> slots,
        Func<string, string, Action<double[], double[], int, string>?> resolveProcessor,
        Action<string>? onWarning = null,
        int bitDepth = 16)
    {
        var enabledSlots = slots.Where(s => s.Enabled).ToList();
        if (enabledSlots.Count == 0)
        {
            if (!string.Equals(Path.GetFullPath(inputWavPath), Path.GetFullPath(outputWavPath), StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(outputWavPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.Copy(inputWavPath, outputWavPath, overwrite: true);
            }
            return outputWavPath;
        }

        var audio = ReadWav(inputWavPath);
        foreach (var slot in enabledSlots)
        {
            var processor = resolveProcessor(slot.PluginId, slot.EffectId);
            if (processor is null)
            {
                onWarning?.Invoke($"音频效果插件「{slot.PluginId}/{slot.EffectId}」未安装或已禁用，已跳过处理。");
                continue;
            }

            try
            {
                processor(audio.Left, audio.Right, audio.SampleRate, slot.ConfigJson);
            }
            catch (Exception ex)
            {
                onWarning?.Invoke($"音频效果「{slot.DisplayName}」执行异常，已跳过：{ex.Message}");
            }
        }

        return WriteWav(outputWavPath, audio, bitDepth);
    }

    /// <summary>
    /// Applies track mix gain + pan to rendered instrument PCM buffers and writes a stereo WAV.
    /// </summary>
    public static string WriteInstrumentTrackWav(
        string outputPath,
        double[] left,
        double[] right,
        int sampleRate,
        double mixGain,
        double pan,
        int bitDepth = 16)
    {
        var count = Math.Min(left.Length, right.Length);
        var gain = double.IsFinite(mixGain) ? Math.Clamp(mixGain, 0.0, 4.0) : 1.0;
        var clampedPan = double.IsFinite(pan) ? Math.Clamp(pan, -1.0, 1.0) : 0.0;
        var leftPanGain = clampedPan <= 0 ? 1.0 : 1.0 - clampedPan;
        var rightPanGain = clampedPan >= 0 ? 1.0 : 1.0 + clampedPan;

        var outLeft = new double[count];
        var outRight = new double[count];
        for (var i = 0; i < count; i++)
        {
            var l = double.IsFinite(left[i]) ? left[i] : 0.0;
            var r = double.IsFinite(right[i]) ? right[i] : 0.0;
            outLeft[i] = Math.Clamp(l * gain * leftPanGain, -1.0, 1.0);
            outRight[i] = Math.Clamp(r * gain * rightPanGain, -1.0, 1.0);
        }

        return WriteWav(outputPath, new PcmStereoAudio(outLeft, outRight, sampleRate), bitDepth);
    }
}
