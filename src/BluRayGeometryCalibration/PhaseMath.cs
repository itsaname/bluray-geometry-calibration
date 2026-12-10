using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>Circular statistics and spindle-period estimation for read-timing calibration.</summary>
public static class PhaseMath
{
    public readonly record struct CircularStats(double MeanDeg, double SigmaDeg, double Coherence, int Count);
    public readonly record struct PeriodFit(double PeriodNs, double Coherence);

    public static CircularStats Stats(IReadOnlyList<double> phasesDeg)
    {
        ArgumentNullException.ThrowIfNull(phasesDeg);
        if (phasesDeg.Count == 0) return new(double.NaN, double.NaN, 0, 0);
        double re = 0, im = 0;
        foreach (double deg in phasesDeg)
        {
            double rad = deg * Math.PI / 180;
            re += Math.Cos(rad);
            im += Math.Sin(rad);
        }
        double count = phasesDeg.Count;
        double coherence = Math.Sqrt(re * re + im * im) / count;
        double mean = Math.Atan2(im, re) * 180 / Math.PI;
        if (mean < 0) mean += 360;
        double sigma = coherence <= 1e-12 ? 180 : Math.Sqrt(-2 * Math.Log(Math.Min(coherence, 1))) * 180 / Math.PI;
        return new(mean, sigma, coherence, phasesDeg.Count);
    }

    /// <summary>Circular mean after dropping the farthest samples (default 10 %).</summary>
    public static CircularStats StatsTrimmed(IReadOnlyList<double> phasesDeg, double trimFraction = 0.1)
    {
        ArgumentNullException.ThrowIfNull(phasesDeg);
        if (phasesDeg.Count < 6) return Stats(phasesDeg);
        double seed = Stats(phasesDeg).MeanDeg;
        int keep = Math.Max(4, (int)Math.Round(phasesDeg.Count * (1 - Math.Clamp(trimFraction, 0, 0.4))));
        var ordered = phasesDeg.OrderBy(p => AngularDistanceDeg(p, seed)).Take(keep).ToList();
        return Stats(ordered);
    }

    public static PeriodFit EstimatePeriod(IReadOnlyList<double> timesNs, double minNs, double maxNs,
        double priorNs = 0)
    {
        ArgumentNullException.ThrowIfNull(timesNs);
        if (priorNs > 0)
        {
            minNs = Math.Max(minNs, priorNs * 0.80);
            maxNs = Math.Min(maxNs, priorNs * 1.20);
        }
        if (timesNs.Count < 4 || !(maxNs > minNs)) return new(double.NaN, 0);
        // The coarse grid must be fine enough that the phase does not drift across the sample
        // span: a step of minNs*1e-4 keeps a 200-turn observation within ~0.1 rad.
        double span = maxNs - minNs;
        int samples = (int)Math.Clamp(span / Math.Max(1, minNs * 1e-4), 4000, 200_000);
        double step = span / samples;
        double best = minNs, bestScore = double.NegativeInfinity;
        for (double p = minNs; p <= maxNs; p += step)
        {
            double score = ResultantSquared(timesNs, p);
            if (score >= bestScore) { bestScore = score; best = p; }
        }
        double lo = Math.Max(minNs, best - step), hi = Math.Min(maxNs, best + step);
        for (int i = 0; i < 60; i++)
        {
            double a = lo + (hi - lo) / 3, b = hi - (hi - lo) / 3;
            if (ResultantSquared(timesNs, a) < ResultantSquared(timesNs, b)) lo = a; else hi = b;
        }
        double period = (lo + hi) / 2;
        return new(period, Math.Sqrt(ResultantSquared(timesNs, period)) / timesNs.Count);
    }

    /// <summary>
    /// Resolve a period-estimator lock onto a harmonic of the true revolution. A real
    /// fundamental P0 has comparable coherence at P0, P0/2 ...; an alias at P0/k does not
    /// necessarily have coherence at k*P0. Prefer the longest multiple whose coherence is
    /// within 2 % of the candidate, up to the 120 ms limit.
    /// </summary>
    public static double ResolveFundamental(IReadOnlyList<double> timesNs, double periodNs)
    {
        if (!(periodNs > 0) || timesNs.Count < 8) return periodNs;
        double best = periodNs;
        double bestCoherence = Coherence(timesNs, periodNs);
        // Only 2x: a narrow pulse can remain coherent at 8P and would run away.
        for (int multiple = 2; multiple <= 2; multiple++)
        {
            double candidate = periodNs * multiple;
            if (candidate > 120e6) break;
            double coherence = Coherence(timesNs, candidate);
            if (coherence >= bestCoherence * 0.98 && candidate > best)
            {
                best = candidate;
                bestCoherence = coherence;
            }
        }
        return best;
    }

    public static double Coherence(IReadOnlyList<double> timesNs, double periodNs)
        => timesNs.Count == 0 ? 0 : Math.Sqrt(ResultantSquared(timesNs, periodNs)) / timesNs.Count;

    public static double PhaseDeg(double timeNs, double periodNs)
    {
        double phase = 360 * (timeNs % periodNs) / periodNs;
        return phase < 0 ? phase + 360 : phase;
    }

    private static double AngularDistanceDeg(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    private static double ResultantSquared(IReadOnlyList<double> timesNs, double periodNs)
    {
        double re = 0, im = 0;
        foreach (double t in timesNs)
        {
            double rad = 2 * Math.PI * ((t % periodNs) / periodNs);
            re += Math.Cos(rad);
            im += Math.Sin(rad);
        }
        return re * re + im * im;
    }
}
