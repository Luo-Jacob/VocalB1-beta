using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VocalB1.Core.Abstractions;
using VocalB1.Core.Models;
using VocalB1.Core.Pitch;
using VocalB1.Engine.Audio;

namespace VocalB1.Engine.Native;

/// <summary>
/// Zero-Python-dependency vocal synthesizer and voicebank analyzer backed by <c>vocalb1_native.dll</c> (C11).
/// </summary>
public sealed class NativeCEngineClient : IRenderEngine
{
    public bool IsReady { get; private set; }

    public string VersionText { get; private set; } = "vocalb1_native (C11)";

    public bool EnableVocalBusMastering { get; set; } = true;
    public double VocalBusDeEsser { get; set; } = 0.42;
    public double VocalBusCompressor { get; set; } = 0.38;
    public double VocalBusReverbWet { get; set; } = 0.14;

    public long LastRenderElapsedMs { get; private set; }
    public double LastPeakDbfs { get; private set; } = -60.0;
    public int LastCacheHits { get; private set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!NativeEngineInterop.IsAvailable)
        {
            throw new EngineException(
                "未找到原生 C 引擎动态库 vocalb1_native.dll。请先运行 scripts/build-native.ps1 编译，或切换至 Python 引擎。");
        }

        VersionText = NativeEngineInterop.GetVersion();
        IsReady = true;
        return Task.CompletedTask;
    }

    public async Task<VoicebankAnalysis> AnalyzeVoicebankAsync(
        string voicebankRoot,
        IProgress<EngineEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsReady)
            await InitializeAsync(cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(voicebankRoot) || !Directory.Exists(voicebankRoot))
            throw new EngineException($"声库目录不存在：{voicebankRoot}");

        return await Task.Run(() =>
        {
            var wavs = Directory.GetFiles(voicebankRoot, "*.wav", SearchOption.TopDirectoryOnly);
            Array.Sort(wavs, StringComparer.OrdinalIgnoreCase);

            var cachePath = GetVoicebankCachePath(voicebankRoot, wavs);
            if (cachePath is not null && File.Exists(cachePath))
            {
                try
                {
                    var cached = JsonSerializer.Deserialize<VoicebankAnalysis>(File.ReadAllText(cachePath));
                    if (cached is not null && cached.Phonemes.Count > 0)
                    {
                        progress?.Report(new EngineEvent(EngineEventKind.Progress, "命中声库磁盘索引缓存（零等待）", 1.0));
                        return cached;
                    }
                }
                catch
                {
                }
            }

            var analysis = new VoicebankAnalysis
            {
                Source = "native-c",
                GeneratedAt = DateTimeOffset.Now,
            };

            if (wavs.Length == 0)
                return analysis;

            var entries = new (bool Ok, string Stem, string Vowel, double[] Formants, double F0, double Ap)[wavs.Length];
            var completed = 0;

            Parallel.For(0, wavs.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
            {
                var wav = wavs[i];
                var stem = Path.GetFileNameWithoutExtension(wav);
                var formants = new double[7];
                var rc = NativeEngineInterop.AnalyzeWavFile(wav, out var f0Hz, out var ap, formants);
                entries[i] = rc == 0
                    ? (true, stem, InferVowelFromStem(stem), formants, f0Hz, ap)
                    : (false, Path.GetFileName(wav), string.Empty, formants, 0.0, 0.0);

                var done = Interlocked.Increment(ref completed);
                progress?.Report(new EngineEvent(
                    EngineEventKind.Progress,
                    $"C11 并行分解：{stem}",
                    done / (double)wavs.Length));
            });

            var apValues = new List<double>(wavs.Length);
            var rawEntries = new List<(string Stem, string Vowel, double[] Formants, double F0, double Ap)>(wavs.Length);

            foreach (var item in entries)
            {
                if (!item.Ok)
                {
                    analysis.Failed.Add(item.Stem);
                    continue;
                }
                rawEntries.Add((item.Stem, item.Vowel, item.Formants, item.F0, item.Ap));
                apValues.Add(item.Ap);
            }

            double medianAp = 0.25;
            if (apValues.Count > 0)
            {
                apValues.Sort();
                medianAp = Math.Max(0.02, apValues[apValues.Count / 2]);
            }

            var vowelFormantBuckets = new Dictionary<string, List<double[]>>(StringComparer.OrdinalIgnoreCase);
            var vowelBreathBuckets = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in rawEntries)
            {
                var breathFactor = Math.Clamp(entry.Ap / medianAp, 0.1, 4.0);
                analysis.Phonemes[entry.Stem] = new PhonemeMeasurement
                {
                    Formants = entry.Formants,
                    F0Hz = entry.F0,
                    Aperiodicity = entry.Ap,
                    BreathFactor = breathFactor,
                };

                if (!string.IsNullOrEmpty(entry.Vowel))
                {
                    if (!vowelFormantBuckets.TryGetValue(entry.Vowel, out var fList))
                    {
                        fList = [];
                        vowelFormantBuckets[entry.Vowel] = fList;
                    }
                    fList.Add(entry.Formants);

                    if (!vowelBreathBuckets.TryGetValue(entry.Vowel, out var bList))
                    {
                        bList = [];
                        vowelBreathBuckets[entry.Vowel] = bList;
                    }
                    bList.Add(breathFactor);
                }
            }

            foreach (var (vowel, samples) in vowelFormantBuckets)
            {
                var medianFormants = new double[7];
                for (var band = 0; band < 7; band++)
                {
                    var bandVals = samples.Select(s => s[band]).OrderBy(v => v).ToArray();
                    medianFormants[band] = bandVals[bandVals.Length / 2];
                }
                analysis.Vowels[vowel] = medianFormants;
            }

            foreach (var (vowel, vals) in vowelBreathBuckets)
            {
                vals.Sort();
                analysis.Breath[vowel] = Math.Clamp(vals[vals.Count / 2], 0.05, 4.0);
            }

            if (cachePath is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                    File.WriteAllText(cachePath, JsonSerializer.Serialize(analysis));
                }
                catch
                {
                }
            }

            return analysis;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string? GetVoicebankCachePath(string voicebankRoot, string[] wavs)
    {
        try
        {
            long maxTicks = 0;
            foreach (var w in wavs)
            {
                var ticks = File.GetLastWriteTimeUtc(w).Ticks;
                if (ticks > maxTicks) maxTicks = ticks;
            }
            var otoPath = Path.Combine(voicebankRoot, "oto.ini");
            var otoTicks = File.Exists(otoPath) ? File.GetLastWriteTimeUtc(otoPath).Ticks : 0;
            var key = $"{Path.GetFullPath(voicebankRoot)}|{wavs.Length}|{maxTicks}|{otoTicks}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant()[..16];
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalB1", "cache");
            return Path.Combine(dir, $"vb_{hash}.json");
        }
        catch
        {
            return null;
        }
    }

    public async Task<RenderResult> RenderAsync(
        RenderRequest request,
        IProgress<EngineEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsReady)
            await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var issues = ProjectValidator.Validate(request.Project);
        if (ProjectValidator.HasError(issues))
        {
            var errors = string.Join("\n", issues
                .Where(i => i.Severity == ProjectIssueSeverity.Error)
                .Select(i => "• " + i.Message));
            throw new EngineException("工程校验未通过：\n" + errors);
        }

        var sw = Stopwatch.StartNew();
        progress?.Report(new EngineEvent(EngineEventKind.Log, "正在使用原生 C11 引擎合成…", 0.05));

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plan = request.Plan;
            var sampleRate = plan.SampleRate > 0 ? plan.SampleRate : 44100;
            var bitDepth = plan.BitDepth is 16 or 24 ? plan.BitDepth : 16;
            var bpm = Math.Max(1.0, plan.Bpm);
            var framePeriodSec = (plan.FramePeriod > 0 ? plan.FramePeriod : 5.0) / 1000.0;
            var frameCount = Math.Max(1, plan.FrameCount);

            var durationBeats = Math.Max(0.25, plan.TotalBeats - 1.0);
            var totalSamples = Math.Max(1, (int)Math.Ceiling(durationBeats * (60.0 / bpm) * sampleRate));

            var framePitch = new double[frameCount];
            var frameFormants = new double[frameCount * 7];
            var defaultSegPitch = plan.Segments.Count > 0 ? ParseSemitone(plan.Segments[0].DstPitch) : 0.0;
            var hasBreathCurve = plan.Curves.TryGetValue("breathGain", out var breathCurve)
                                 && breathCurve.Length >= frameCount;
            var frameBreath = hasBreathCurve ? breathCurve! : Enumerable.Repeat(1.0, frameCount).ToArray();

            var segIdx = 0;
            var segCount = plan.Segments.Count;
            for (var f = 0; f < frameCount; f++)
            {
                var beat = 1.0 + f / Math.Max(1e-6, plan.FramesPerBeat);
                while (segIdx + 1 < segCount && plan.Segments[segIdx + 1].BeatStart <= beat + 1e-9)
                    segIdx++;
                var seg = segCount > 0 ? plan.Segments[segIdx] : null;
                var fallback = seg is null ? defaultSegPitch : ParseSemitone(seg.DstPitch);
                framePitch[f] = PitchAt(plan.PitchLine, beat, fallback);

                for (var band = 0; band < 7; band++)
                {
                    frameFormants[f * 7 + band] = f < plan.FormantTargetsHz.GetLength(0)
                        ? plan.FormantTargetsHz[f, band]
                        : 1000.0 * (band + 1);
                }
            }

            var formantShiftMean = plan.Curves.TryGetValue("formantShift", out var fsCurve) && fsCurve.Length > 0
                ? fsCurve.Average()
                : 0.0;
            var growlMean = plan.Curves.TryGetValue("growl", out var grCurve) && grCurve.Length > 0
                ? grCurve.Average()
                : 0.0;
            var finalFormantShift = Math.Clamp(formantShiftMean + plan.SingerFormantShift, -12.0, 12.0);
            var finalGrowl = Math.Clamp(growlMean + plan.SingerGrowl, 0.0, 1.0);

            var resolverByDir = new Dictionary<string, VoicebankSampleResolver>(StringComparer.OrdinalIgnoreCase);
            var segInputs = new NativeEngineInterop.Vb1SegmentInput[plan.Segments.Count];
            for (var i = 0; i < plan.Segments.Count; i++)
            {
                var s = plan.Segments[i];
                double otoOffset = 0, otoConsonant = 0, otoCutoff = 0;
                var wavDir = !string.IsNullOrWhiteSpace(s.Audio) ? Path.GetDirectoryName(s.Audio) : null;
                if (!string.IsNullOrWhiteSpace(wavDir))
                {
                    if (!resolverByDir.TryGetValue(wavDir, out var resolver))
                    {
                        resolver = new VoicebankSampleResolver(wavDir);
                        resolverByDir[wavDir] = resolver;
                    }
                    if (resolver.TryGetOtoEntry(s, out var oto) && oto is not null)
                    {
                        otoOffset = oto.OffsetMs;
                        otoConsonant = oto.ConsonantMs;
                        otoCutoff = oto.CutoffMs;
                    }
                }

                segInputs[i] = new NativeEngineInterop.Vb1SegmentInput
                {
                    WavPath = s.Audio,
                    BeatStart = s.BeatStart,
                    BeatEnd = s.BeatEnd,
                    SrcPitchSemitone = PitchMath.TryParseSemitones(s.SrcPitch, out var sp) ? sp : 2.0,
                    DstPitchSemitone = ParseSemitone(s.DstPitch),
                    BreathGain = s.BreathyThr ?? 1.0,
                    FormantShift = finalFormantShift,
                    TransitionBeats = s.Transition,
                    IsUnvoiced = 0,
                    OtoOffsetMs = otoOffset,
                    OtoConsonantMs = otoConsonant,
                    OtoCutoffMs = otoCutoff,
                    Growl = finalGrowl,
                    IsLegato = s.IsLegato ? 1 : 0,
                };
            }

            var outLeft = new double[totalSamples];
            var outRight = new double[totalSamples];

            var hitsBefore = NativeEngineInterop.GetWavCacheHits();
            var rc = NativeEngineInterop.RenderSinger(
                sampleRate,
                bpm,
                framePeriodSec,
                frameCount,
                totalSamples,
                plan.MixGain,
                segInputs,
                framePitch,
                frameFormants,
                frameBreath,
                plan.HasSpatial ? plan.SpatialPan : null,
                plan.HasSpatial ? plan.SpatialGain : null,
                plan.HasSpatial ? plan.SpatialCutoffHz : null,
                outLeft,
                outRight,
                (p, msg) => progress?.Report(new EngineEvent(EngineEventKind.Progress, msg, Math.Clamp(p, 0.0, 0.95))));

            if (rc != 0)
                throw new EngineException($"原生 C 引擎合成失败（错误码 {rc}）。");

            if (EnableVocalBusMastering)
            {
                NativeEngineInterop.ProcessVocalBus(
                    outLeft, outRight, totalSamples, sampleRate,
                    VocalBusDeEsser, VocalBusCompressor, VocalBusReverbWet);
            }

            double peak = 0.0;
            for (var i = 0; i < totalSamples; i++)
            {
                var a = Math.Max(Math.Abs(outLeft[i]), Math.Abs(outRight[i]));
                if (a > peak) peak = a;
            }
            LastPeakDbfs = peak > 1e-6 ? 20.0 * Math.Log10(peak) : -60.0;
            LastCacheHits = Math.Max(0, NativeEngineInterop.GetWavCacheHits() - hitsBefore);

            cancellationToken.ThrowIfCancellationRequested();

            var dir = Path.GetDirectoryName(request.OutputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var wrc = NativeEngineInterop.WriteWavStereo(request.OutputPath, outLeft, outRight, totalSamples, sampleRate, bitDepth);
            if (wrc != 0)
                throw new EngineException($"原生 C 引擎写入 WAV 失败（错误码 {wrc}）：{request.OutputPath}");

            progress?.Report(new EngineEvent(EngineEventKind.Progress, "原生 C11 合成完成", 1.0));
        }, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        LastRenderElapsedMs = sw.ElapsedMilliseconds;
        var wavInfo = WavReader.ReadInfo(request.OutputPath);
        return new RenderResult(request.OutputPath, sw.Elapsed)
        {
            DurationSeconds = wavInfo.DurationSeconds,
        };
    }

    public ValueTask DisposeAsync()
    {
        IsReady = false;
        return ValueTask.CompletedTask;
    }

    private static double PitchAt(IReadOnlyList<PitchPoint> points, double beat, double fallback)
    {
        if (points.Count == 0)
            return fallback;
        if (beat <= points[0].Beat)
            return ParsePitch(points[0].Pitch, fallback);

        var lo = 0;
        var hi = points.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (points[mid].Beat <= beat)
                lo = mid;
            else
                hi = mid - 1;
        }

        if (lo >= points.Count - 1)
            return ParsePitch(points[^1].Pitch, fallback);

        var prev = points[lo];
        var next = points[lo + 1];
        var a = ParsePitch(prev.Pitch, fallback);
        var b = ParsePitch(next.Pitch, fallback);
        var span = Math.Max(1e-9, next.Beat - prev.Beat);
        var t = Math.Clamp((beat - prev.Beat) / span, 0.0, 1.0);
        return a + (b - a) * t;
    }

    private static double ParsePitch(string? pitch, double fallback)
    {
        if (string.IsNullOrWhiteSpace(pitch) || string.Equals(pitch.Trim(), "KEEP", StringComparison.OrdinalIgnoreCase))
            return fallback;
        return PitchMath.TryParseSemitones(pitch, out var st) ? st : fallback;
    }

    private static double ParseSemitone(string? pitch) =>
        PitchMath.TryParseSemitones(pitch, out var st) ? st : 0.0;

    private static string InferVowelFromStem(string stem)
    {
        var s = stem.Trim().TrimStart('_').ToLowerInvariant();
        if (s.Length == 0) return string.Empty;
        if (s.Contains('a') || s.Contains('あ') || s.Contains('ア') || s.Contains("啊")) return "a";
        if (s.Contains('i') || s.Contains('い') || s.Contains('イ') || s.Contains("衣")) return "i";
        if (s.Contains('u') || s.Contains('う') || s.Contains('ウ') || s.Contains("乌")) return "u";
        if (s.Contains('e') || s.Contains('え') || s.Contains('エ')) return "e";
        if (s.Contains('o') || s.Contains('お') || s.Contains('オ') || s.Contains("哦")) return "o";
        if (s is "n" or "ん" or "ン") return "n";
        return string.Empty;
    }
}
