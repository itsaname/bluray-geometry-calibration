namespace BluRayGeometryCalibration;

/// <summary>
/// Fixed-LBA period diagnostic. Reads the same LBA repeatedly, estimates the period from the
/// full observation, the first half and the second half, and reports the span. This separates
/// three failure modes that a band-level residual cannot distinguish: periodogram resolution,
/// slow speed drift within the probe, and a state change between the halves.
/// </summary>
public static class PeriodDiagnostics
{
    public readonly record struct Probe(
        double FullPeriodMs, double FirstHalfMs, double SecondHalfMs,
        double Coherence, double SpanMs, int Samples);

    public static Probe Run(ITimedReadDrive drive, DiscProfile profile, uint lba,
        int count, int gapMs = 10, CancellationToken cancel = default, double expectedPeriodMs = 0)
    {
        uint second = lba + profile.AlignSectors;
        var times = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(Random.Shared.Next(0, Math.Max(1, gapMs)));
            if (!drive.TryRead(lba, out double first, out _)) continue;
            times.Add(first);
            Thread.Sleep(Random.Shared.Next(0, Math.Max(1, gapMs / 3)));
            drive.TryRead(second, out _, out _);
        }
        if (times.Count < 8) return new(double.NaN, double.NaN, double.NaN, 0, 0, times.Count);
        double priorNs = expectedPeriodMs > 0 ? expectedPeriodMs * 1e6 : 0;
        var full = PhaseMath.EstimatePeriod(times, 2e6, 120e6, priorNs);
        int half = times.Count / 2;
        var firstHalf = PhaseMath.EstimatePeriod(times.GetRange(0, half), 2e6, 120e6, priorNs);
        var secondHalf = PhaseMath.EstimatePeriod(times.GetRange(half, times.Count - half), 2e6, 120e6, priorNs);
        double spanMs = (times[^1] - times[0]) / 1e6;
        return new Probe(full.PeriodNs / 1e6, firstHalf.PeriodNs / 1e6,
            secondHalf.PeriodNs / 1e6, full.Coherence, spanMs, times.Count);
    }

    public readonly record struct Harmonic(
        int Ratio, double NominalPeriodMs, double Power,
        double BestPeriodMs, double BestPower);

    public static IReadOnlyList<Harmonic> Harmonics(ITimedReadDrive drive, DiscProfile profile,
        uint lba, int count, double expectedPeriodMs, int gapMs = 10, CancellationToken cancel = default)
    {
        uint second = lba + profile.AlignSectors;
        var times = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(Random.Shared.Next(0, Math.Max(1, gapMs)));
            if (!drive.TryRead(lba, out double first, out _)) continue;
            times.Add(first);
            Thread.Sleep(Random.Shared.Next(0, Math.Max(1, gapMs / 3)));
            drive.TryRead(second, out _, out _);
        }
        double priorNs = expectedPeriodMs * 1e6;
        var fundamental = PhaseMath.EstimatePeriod(times, 2e6, 120e6, priorNs);
        if (!double.IsFinite(fundamental.PeriodNs) || fundamental.PeriodNs <= 0) return [];
        var result = new List<Harmonic>();
        for (int ratio = 1; ratio <= 8; ratio++)
        {
            double nominalNs = fundamental.PeriodNs / ratio;
            if (nominalNs < 2e6) break;
            double power = PhaseMath.Coherence(times, nominalNs);
            double bestPeriod = nominalNs, bestPower = power;
            for (double offset = -0.03; offset <= 0.0301; offset += 0.001)
            {
                double candidate = nominalNs * (1 + offset);
                double candidatePower = PhaseMath.Coherence(times, candidate);
                if (candidatePower > bestPower) { bestPower = candidatePower; bestPeriod = candidate; }
            }
            result.Add(new Harmonic(ratio, nominalNs / 1e6, power, bestPeriod / 1e6, bestPower));
        }
        return result;
    }
}
