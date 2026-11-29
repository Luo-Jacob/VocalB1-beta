namespace VocalB1.Engine.Audio;

/// <summary>
/// Fast onset-flux autocorrelation BPM estimator for imported backing tracks (zero external dependencies).
/// </summary>
public static class BpmEstimator
{
    public static double EstimateBpm(string wavPath)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return 120.0;

        var pcm = BgmMixer.Decode(wavPath);
        if (pcm.FrameCount <= 0 || pcm.SampleRate <= 0)
            return 120.0;

        var maxSamples = (int)Math.Min(pcm.FrameCount, pcm.SampleRate * 45L);
        var mono = new double[maxSamples];
        for (var i = 0; i < maxSamples; i++)
            mono[i] = 0.5 * (pcm.Left[i] + pcm.Right[i]);

        return EstimateBpmFromSamples(mono, pcm.SampleRate);
    }

    public static double EstimateBpmFromSamples(double[] mono, int sampleRate)
    {
        if (mono is null || mono.Length < sampleRate || sampleRate < 4000)
            return 120.0;

        var hop = Math.Max(1, (int)Math.Round(sampleRate * 0.01)); // 10ms hop -> 100 Hz onset envelope
        var win = Math.Max(hop, hop * 2);
        var frames = (mono.Length - win) / hop;
        if (frames < 80)
            return 120.0;

        var energy = new double[frames];
        double totalEnergy = 0.0;
        for (var f = 0; f < frames; f++)
        {
            var start = f * hop;
            double sum = 0.0;
            for (var i = 0; i < win; i++)
            {
                var v = mono[start + i];
                sum += v * v;
            }
            var rms = Math.Sqrt(sum / win);
            energy[f] = rms;
            totalEnergy += rms;
        }

        if (totalEnergy < 1e-6)
            return 120.0;

        // Half-wave rectified energy flux emphasises percussive transients
        var flux = new double[frames];
        double meanFlux = 0.0;
        for (var f = 1; f < frames; f++)
        {
            var diff = Math.Max(0.0, energy[f] - energy[f - 1]);
            flux[f] = diff;
            meanFlux += diff;
        }
        meanFlux /= frames;
        for (var f = 0; f < frames; f++)
            flux[f] = Math.Max(0.0, flux[f] - 0.5 * meanFlux);

        var envRate = sampleRate / (double)hop;
        var minLag = Math.Max(10, (int)Math.Floor(envRate * 60.0 / 195.0));
        var maxLag = Math.Min(frames / 2, (int)Math.Ceiling(envRate * 60.0 / 55.0));
        if (maxLag <= minLag)
            return 120.0;

        var scores = new double[maxLag + 1];
        for (var lag = minLag; lag <= maxLag; lag++)
        {
            double corr = 0.0;
            var limit = frames - lag;
            for (var i = 0; i < limit; i++)
                corr += flux[i] * flux[i + lag];

            // Also reinforce 2x and 3x sub-multiples so half-time feel folds naturally
            if (lag * 2 < frames)
            {
                double h2 = 0.0;
                var l2 = frames - lag * 2;
                for (var i = 0; i < l2; i++)
                    h2 += flux[i] * flux[i + lag * 2];
                corr += 0.35 * h2;
            }
            scores[lag] = corr / Math.Max(1, limit);
        }

        var bestLag = minLag;
        var bestScore = double.NegativeInfinity;
        for (var lag = minLag; lag <= maxLag; lag++)
        {
            var bpmCand = 60.0 * envRate / lag;
            // Mild Gaussian tempo prior centred around 115 BPM to avoid octave-double/half confusion
            var prior = Math.Exp(-0.5 * Math.Pow((bpmCand - 115.0) / 48.0, 2.0));
            var weighted = scores[lag] * (0.75 + 0.25 * prior);
            if (weighted > bestScore)
            {
                bestScore = weighted;
                bestLag = lag;
            }
        }

        if (bestScore <= 0.0)
            return 120.0;

        // Parabolic peak interpolation around bestLag
        double refinedLag = bestLag;
        if (bestLag > minLag && bestLag < maxLag)
        {
            var s0 = scores[bestLag - 1];
            var s1 = scores[bestLag];
            var s2 = scores[bestLag + 1];
            var denom = 2.0 * (s0 - 2.0 * s1 + s2);
            if (Math.Abs(denom) > 1e-12)
                refinedLag += Math.Clamp((s0 - s2) / denom, -0.5, 0.5);
        }

        var bpm = 60.0 * envRate / refinedLag;
        while (bpm < 72.0) bpm *= 2.0;
        while (bpm > 175.0) bpm *= 0.5;
        return Math.Round(Math.Clamp(bpm, 55.0, 200.0), 1);
    }
}
