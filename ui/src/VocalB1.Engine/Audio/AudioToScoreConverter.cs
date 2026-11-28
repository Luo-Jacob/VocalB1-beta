using VocalB1.Core.Models;
using VocalB1.Core.Pitch;
using VocalB1.Engine.Native;

namespace VocalB1.Engine.Audio;

/// <summary>
/// Converts a hummed or sung dry WAV recording into a <see cref="LyricDocument"/>
/// with segmented notes and a continuous <see cref="PitchRaster"/> curve using C11 F0 tracking.
/// </summary>
public static class AudioToScoreConverter
{
    public static LyricDocument Convert(string wavPath, double bpm = 120.0, string defaultLyric = "あ")
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            throw new FileNotFoundException("找不到参考人声音频文件。", wavPath);

        const double frameSec = 0.015;
        if (!NativeEngineInterop.ExtractPitchTrack(wavPath, frameSec, out var f0, out var rms))
            throw new InvalidOperationException("无法从该音频提取有效旋律（需 PCM WAV 且包含清晰人声）。");

        var doc = new LyricDocument
        {
            Name = Path.GetFileNameWithoutExtension(wavPath) + " (扒谱)",
            ResolveFromVoicebank = true,
        };

        var secPerBeat = 60.0 / Math.Max(20.0, bpm);
        var semitones = new double[f0.Length];
        for (var i = 0; i < f0.Length; i++)
            semitones[i] = f0[i] > 40.0 ? PitchMath.HzToSemitones(f0[i]) : double.NaN;

        // Median filter 3-point to suppress octave glitches
        var smoothed = new double[f0.Length];
        for (var i = 0; i < f0.Length; i++)
        {
            if (double.IsNaN(semitones[i]) || rms[i] < 0.015)
            {
                smoothed[i] = double.NaN;
                continue;
            }
            var a = i > 0 ? semitones[i - 1] : semitones[i];
            var b = semitones[i];
            var c = i + 1 < f0.Length ? semitones[i + 1] : semitones[i];
            if (!double.IsNaN(a) && !double.IsNaN(c))
            {
                double[] tri = [a, b, c];
                Array.Sort(tri);
                smoothed[i] = tri[1];
            }
            else
            {
                smoothed[i] = b;
            }
        }

        // Segment contiguous voiced regions with pitch stability threshold (+/- 1.5 semitones)
        var iStart = -1;
        var sumSemi = 0.0;
        var count = 0;

        void FlushNote(int endIdx)
        {
            if (iStart < 0 || count < 3) return;
            var meanSemi = sumSemi / count;
            var bStart = 1.0 + Math.Round((iStart * frameSec / secPerBeat) * 4.0) / 4.0;
            var bEnd = 1.0 + Math.Round((endIdx * frameSec / secPerBeat) * 4.0) / 4.0;
            if (bEnd <= bStart + 0.125) bEnd = bStart + 0.25;

            if (doc.Segments.Count > 0 && bStart < doc.Segments[^1].BeatEnd)
                bStart = doc.Segments[^1].BeatEnd;
            if (bEnd <= bStart) bEnd = bStart + 0.25;

            doc.Segments.Add(new VoiceSegment
            {
                LyricOverride = defaultLyric,
                Phoneme = defaultLyric,
                SrcPitch = "D4",
                DstPitch = PitchMath.ToPitchName(meanSemi),
                BeatStart = bStart,
                BeatEnd = bEnd,
                Transition = 0.12,
            });
        }

        for (var i = 0; i < smoothed.Length; i++)
        {
            var s = smoothed[i];
            if (double.IsNaN(s))
            {
                FlushNote(i);
                iStart = -1;
                sumSemi = 0;
                count = 0;
                continue;
            }

            if (iStart < 0)
            {
                iStart = i;
                sumSemi = s;
                count = 1;
            }
            else
            {
                var curMean = sumSemi / count;
                if (Math.Abs(s - curMean) > 1.6 && count >= 5)
                {
                    FlushNote(i);
                    iStart = i;
                    sumSemi = s;
                    count = 1;
                }
                else
                {
                    sumSemi += s;
                    count++;
                }
            }
        }
        FlushNote(smoothed.Length);

        // Paint continuous F0 trace into PitchRaster
        doc.PitchRaster ??= new PitchRaster();
        var totalBeats = doc.Segments.Count > 0 ? Math.Max(8.0, doc.Segments[^1].BeatEnd + 1.0) : 8.0;
        var maxIdx = doc.PitchRaster.IndexOfBeat(totalBeats);
        doc.PitchRaster.EnsureSize(maxIdx + 1);
        for (var i = 0; i < smoothed.Length; i++)
        {
            if (double.IsNaN(smoothed[i])) continue;
            var beat = 1.0 + (i * frameSec) / secPerBeat;
            var nextBeat = 1.0 + ((i + 1) * frameSec) / secPerBeat;
            doc.PitchRaster.Paint(beat, nextBeat, smoothed[i]);
        }
        if (doc.PitchRaster.Values.Count > 0)
            doc.PitchRaster.Smooth(0, doc.PitchRaster.Values.Count - 1);
        doc.Phrase = LyricPhrase.FromSegments(doc.Segments);
        return doc;
    }
}
