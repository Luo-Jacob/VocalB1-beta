using System.Runtime.InteropServices;
using System.Text;

namespace VocalB1.Engine.Native;

/// <summary>
/// P/Invoke bindings to native C11 DLL (<c>vocalb1_native.dll</c>).
/// Searches the application base directory and repository <c>native/bin/win-x64</c>.
/// </summary>
public static unsafe class NativeEngineInterop
{
    private const string DllName = "vocalb1_native";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Vb1SegmentInput
    {
        public string WavPath;
        public double BeatStart;
        public double BeatEnd;
        public double SrcPitchSemitone;
        public double DstPitchSemitone;
        public double BreathGain;
        public double FormantShift;
        public double TransitionBeats;
        public int IsUnvoiced;
        public double OtoOffsetMs;
        public double OtoConsonantMs;
        public double OtoCutoffMs;
        public double Growl;
        public int IsLegato;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void ProgressCallback(double progress, nint messagePtr, nint userData);

    private static readonly object LoadSync = new();
    private static nint _handle;
    private static bool _probed;

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _handle != 0;
        }
    }

    public static string? LoadedPath { get; private set; }

    private static void EnsureLoaded()
    {
        if (_probed)
            return;

        lock (LoadSync)
        {
            if (_probed)
                return;

            foreach (var candidate in CandidatePaths())
            {
                if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var h))
                {
                    _handle = h;
                    LoadedPath = candidate;
                    break;
                }
            }

            if (_handle == 0 && NativeLibrary.TryLoad(DllName, out var fallback))
            {
                _handle = fallback;
                LoadedPath = DllName;
            }

            _probed = true;
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var fileName = OperatingSystem.IsWindows() ? "vocalb1_native.dll" : "libvocalb1_native.so";
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, fileName);

        var dir = new DirectoryInfo(baseDir);
        for (var i = 0; i < 10 && dir is not null; i++)
        {
            yield return Path.Combine(dir.FullName, "native", "bin", "win-x64", fileName);
            dir = dir.Parent;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_get_version(byte* outBuf, int bufLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void vb1_clear_wav_cache();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_get_wav_cache_hits();

    public static void ClearWavCache()
    {
        if (IsAvailable) vb1_clear_wav_cache();
    }

    public static int GetWavCacheHits() =>
        IsAvailable ? vb1_get_wav_cache_hits() : 0;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int vb1_analyze_wav_file(
        string wavPath,
        out double outF0Hz,
        out double outAperiodicity,
        double* outFormants7);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_mix_stereo_buffers(
        double** inputsL,
        double** inputsR,
        int* inputLengths,
        double* inputRatios,
        int trackCount,
        double* outL,
        double* outR,
        int outFrames);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_compute_spectrum_bars(
        double* monoSamples,
        int sampleCount,
        int sampleRate,
        int barCount,
        double* outBars);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int vb1_render_singer(
        int sampleRate,
        double bpm,
        double framePeriod,
        int frameCount,
        int totalSamples,
        double mixGain,
        Vb1SegmentInput[] segments,
        int segmentCount,
        double* framePitchSemitone,
        double* frameFormantsHz,
        double* frameBreathGain,
        double* spatialPan,
        double* spatialGain,
        double* spatialCutoffHz,
        int hasSpatial,
        double* outLeft,
        double* outRight,
        ProgressCallback? progressCb,
        nint userData);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int vb1_write_wav_stereo(
        string outputPath,
        double* left,
        double* right,
        int frames,
        int sampleRate,
        int bitDepth);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_process_vocal_bus(
        double* left,
        double* right,
        int frames,
        int sampleRate,
        double deesserAmount,
        double compAmount,
        double reverbWet);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int vb1_extract_pitch_track(
        string wavPath,
        double framePeriodSec,
        double* outF0Hz,
        double* outRms,
        int maxFrames,
        out int outFrameCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int vb1_synth_preview_note(
        double pitchSemitone,
        double durationSec,
        int sampleRate,
        double* outMono,
        int maxSamples);

    public static string GetVersion()
    {
        if (!IsAvailable)
            return "unavailable";

        var buf = new byte[128];
        fixed (byte* p = buf)
        {
            if (vb1_get_version(p, buf.Length) != 0)
                return "vocalb1_native";
        }
        var len = Array.IndexOf(buf, (byte)0);
        if (len < 0) len = buf.Length;
        return Encoding.UTF8.GetString(buf, 0, len);
    }

    public static int AnalyzeWavFile(string wavPath, out double f0Hz, out double aperiodicity, double[] formants7)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(formants7.Length, 7);
        EnsureLoaded();
        if (_handle == 0)
        {
            f0Hz = 0;
            aperiodicity = 0.35;
            return -100;
        }

        fixed (double* pFormants = formants7)
        {
            return vb1_analyze_wav_file(wavPath, out f0Hz, out aperiodicity, pFormants);
        }
    }

    public static bool ComputeSpectrumBars(ReadOnlySpan<double> monoSamples, int sampleRate, Span<double> outBars)
    {
        if (!IsAvailable || monoSamples.IsEmpty || outBars.IsEmpty || sampleRate <= 0)
            return false;

        fixed (double* pMono = monoSamples)
        fixed (double* pBars = outBars)
        {
            return vb1_compute_spectrum_bars(pMono, monoSamples.Length, sampleRate, outBars.Length, pBars) == 0;
        }
    }

    public static bool MixStereoBuffers(
        IReadOnlyList<double[]> inputsLeft,
        IReadOnlyList<double[]> inputsRight,
        double[] ratios,
        double[] outLeft,
        double[] outRight)
    {
        if (!IsAvailable || inputsLeft.Count == 0 || outLeft.Length == 0 || inputsLeft.Count != inputsRight.Count)
            return false;

        var count = inputsLeft.Count;
        var ptrsL = new double*[count];
        var ptrsR = new double*[count];
        var lengths = new int[count];
        var handles = new GCHandle[count * 2];

        try
        {
            for (var i = 0; i < count; i++)
            {
                handles[i * 2] = GCHandle.Alloc(inputsLeft[i], GCHandleType.Pinned);
                handles[i * 2 + 1] = GCHandle.Alloc(inputsRight[i], GCHandleType.Pinned);
                ptrsL[i] = (double*)handles[i * 2].AddrOfPinnedObject();
                ptrsR[i] = (double*)handles[i * 2 + 1].AddrOfPinnedObject();
                lengths[i] = Math.Min(inputsLeft[i].Length, inputsRight[i].Length);
            }

            fixed (double** pInL = ptrsL)
            fixed (double** pInR = ptrsR)
            fixed (int* pLens = lengths)
            fixed (double* pRatios = ratios)
            fixed (double* pOutL = outLeft)
            fixed (double* pOutR = outRight)
            {
                return vb1_mix_stereo_buffers(pInL, pInR, pLens, pRatios, count, pOutL, pOutR, outLeft.Length) == 0;
            }
        }
        finally
        {
            foreach (var h in handles)
            {
                if (h.IsAllocated) h.Free();
            }
        }
    }

    public static int RenderSinger(
        int sampleRate,
        double bpm,
        double framePeriodSeconds,
        int frameCount,
        int totalSamples,
        double mixGain,
        Vb1SegmentInput[] segments,
        double[] framePitchSemitone,
        double[] frameFormantsHz,
        double[] frameBreathGain,
        double[]? spatialPan,
        double[]? spatialGain,
        double[]? spatialCutoffHz,
        double[] outLeft,
        double[] outRight,
        Action<double, string>? onProgress = null)
    {
        EnsureLoaded();
        if (_handle == 0)
            return -100;

        ProgressCallback? cb = onProgress is null
            ? null
            : (progress, msgPtr, _) =>
            {
                var msg = msgPtr != 0 ? Marshal.PtrToStringUTF8(msgPtr) ?? string.Empty : string.Empty;
                onProgress(progress, msg);
            };

        fixed (double* pPitch = framePitchSemitone)
        fixed (double* pFormants = frameFormantsHz)
        fixed (double* pBreath = frameBreathGain)
        fixed (double* pPan = spatialPan)
        fixed (double* pGain = spatialGain)
        fixed (double* pCut = spatialCutoffHz)
        fixed (double* pOutL = outLeft)
        fixed (double* pOutR = outRight)
        {
            var hasSpatial = spatialPan is not null && spatialGain is not null ? 1 : 0;
            var rc = vb1_render_singer(
                sampleRate,
                bpm,
                framePeriodSeconds,
                frameCount,
                totalSamples,
                mixGain,
                segments,
                segments.Length,
                pPitch,
                pFormants,
                pBreath,
                pPan,
                pGain,
                pCut,
                hasSpatial,
                pOutL,
                pOutR,
                cb,
                0);
            GC.KeepAlive(cb);
            return rc;
        }
    }

    public static int WriteWavStereo(string outputPath, double[] left, double[] right, int frames, int sampleRate, int bitDepth)
    {
        EnsureLoaded();
        if (_handle == 0)
            return -100;

        fixed (double* pL = left)
        fixed (double* pR = right)
        {
            return vb1_write_wav_stereo(outputPath, pL, pR, frames, sampleRate, bitDepth);
        }
    }

    public static int ProcessVocalBus(
        double[] left,
        double[] right,
        int frames,
        int sampleRate,
        double deesserAmount = 0.45,
        double compAmount = 0.40,
        double reverbWet = 0.16)
    {
        EnsureLoaded();
        if (_handle == 0)
            return -100;

        fixed (double* pL = left)
        fixed (double* pR = right)
        {
            return vb1_process_vocal_bus(pL, pR, frames, sampleRate, deesserAmount, compAmount, reverbWet);
        }
    }

    public static bool ExtractPitchTrack(
        string wavPath,
        double framePeriodSec,
        out double[] f0Hz,
        out double[] rms,
        int maxFrames = 6000)
    {
        f0Hz = Array.Empty<double>();
        rms = Array.Empty<double>();
        EnsureLoaded();
        if (_handle == 0 || string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return false;

        var f0Buf = new double[maxFrames];
        var rmsBuf = new double[maxFrames];
        int actualCount;
        fixed (double* pF0 = f0Buf)
        fixed (double* pRms = rmsBuf)
        {
            var rc = vb1_extract_pitch_track(wavPath, framePeriodSec, pF0, pRms, maxFrames, out actualCount);
            if (rc != 0 || actualCount <= 0)
                return false;
        }

        f0Hz = f0Buf[..actualCount];
        rms = rmsBuf[..actualCount];
        return true;
    }

    public static double[] SynthPreviewNote(double pitchSemitone, double durationSec = 0.28, int sampleRate = 44100)
    {
        EnsureLoaded();
        var maxSamples = Math.Clamp((int)Math.Ceiling(durationSec * sampleRate) + 16, 128, sampleRate * 2);
        var buf = new double[maxSamples];
        if (_handle == 0)
            return Array.Empty<double>();

        int written;
        fixed (double* pBuf = buf)
        {
            written = vb1_synth_preview_note(pitchSemitone, durationSec, sampleRate, pBuf, maxSamples);
        }
        return written > 0 ? buf[..written] : Array.Empty<double>();
    }
}
