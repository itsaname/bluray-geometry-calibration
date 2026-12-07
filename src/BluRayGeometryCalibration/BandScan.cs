using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>
/// Contiguous band scan. A READ command on this drive has a rotational latency of several
/// turns, so elapsed time is not the winding: unwrap the phase increment of each consecutive
/// completion instead. The spindle period is measured at several positions in the band and a
/// linear T(lba) fit is used; failed reads are retried and, if they persist, bridged with the
/// nominal angle for the skipped chunks.
/// </summary>
public static class BandScan
{
    public sealed record Band(
        uint StartLba, uint EndLba, int Chunks, int Failures,
        double PeriodStartMs, double PeriodEndMs, double PeriodFitRmsPercent,
        double MeanChunkMs, double MeasuredTurns, double ModelTurns,
        double ResidualTurns, double MeasuredRadiusMm, double ModelRadiusMm);

    public sealed record Result(
        string Label, int SpeedKbps, uint TotalSectors,
        IReadOnlyList<Band> Bands,
        double MeanResidualTurns, double MaxAbsResidualTurns,
        double MeanRadiusDeltaMm, double MaxAbsRadiusDeltaMm);

    public static Result Run(ITimedReadDrive drive, DiscProfile profile,
        int bands = 20, int lengthSectors = 100_000, int chunk = 32,
        double startFraction = 0.02, double endFraction = 0.92,
        int speedKbps = 0, string label = "", int gapMs = 0,
        double innerMm = 24.0, double outerMm = 58.0,
        double periodScale = 1.0, Func<double, double>? radiusModel = null, double? fixedPeriodMs = null,
        Action<string>? log = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(drive);
        uint total = Math.Min(drive.Capacity, profile.TotalSectors);
        profile = profile with { TotalSectors = total };
        double bit = profile.BitMm;
        chunk = Math.Max(8, chunk);
        var results = new List<Band>();
        double span = (endFraction - startFraction) * total;
        int stride = Math.Max(chunk, (int)(span / Math.Max(1, bands)) / chunk * chunk);
        int chunkBits = chunk * (int)profile.SectorBits;
        double RadiusAt(double lba)
        {
            if (radiusModel is not null) return Math.Max(1.0, radiusModel(lba));
            double frac = Math.Min(1, Math.Max(0, lba / total));
            return Math.Sqrt(innerMm * innerMm + (outerMm * outerMm - innerMm * innerMm) * frac);
        }

        for (int b = 0; b < bands; b++)
        {
            cancel.ThrowIfCancellationRequested();
            uint start = (uint)(total * startFraction) + (uint)(b * stride);
            start = (start + 31) / 32 * 32;
            uint end = Math.Min(total, start + (uint)lengthSectors);
            end = end / 32 * 32;
            if (end <= start + (uint)chunk * 4) continue;

            Func<double, double> periodAt;
            double fitRmsPercent, tStart, tEnd;
            if (fixedPeriodMs is { } fixedPeriod)
            {
                // Controlled experiment: use a caller-supplied period and do NOT re-estimate it.
                double fixedNs = fixedPeriod * 1e6;
                periodAt = _ => fixedNs;
                fitRmsPercent = 0;
                tStart = tEnd = fixedNs;
            }
            else
            {
                var periodPoints = new List<(double Lba, double PeriodNs)>();
                foreach (double f in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                {
                    uint probe = (uint)(start + (end - start) * f);
                    probe = Math.Min(probe, end - profile.AlignSectors - 1);
                    probe = probe / 32 * 32;
                    var measured = MeasurePeriod(drive, profile, probe, 32, cancel);
                    if (measured is { } period) periodPoints.Add((probe, period.PeriodNs));
                }
                if (periodPoints.Count < 2)
                {
                    log?.Invoke($"band {b}: period unavailable, skipped");
                    continue;
                }
                (periodAt, fitRmsPercent) = FitPeriod(periodPoints, start, end);
                tStart = periodAt(start);
                tEnd = periodAt(end);
            }

            var buffer = new byte[chunk * 2048];
            var samples = new List<(uint Lba, double Time)>(1024);
            int failures = 0, maxChunks = (int)((end - start) / (uint)chunk);
            for (uint lba = start; lba + (uint)chunk <= end; lba += (uint)chunk)
            {
                cancel.ThrowIfCancellationRequested();
                if (gapMs > 0) Thread.Sleep(gapMs);
                bool ok = false;
                double ns = 0;
                for (int attempt = 0; attempt < 3 && !ok; attempt++)
                {
                    ok = drive.TryReadBlocks(lba, (ushort)chunk, buffer, out ns);
                    if (!ok) Thread.Sleep(20);
                }
                if (!ok)
                {
                    failures++;
                    if (failures > Math.Max(8, maxChunks / 20)) break;
                    continue;
                }
                samples.Add((lba, ns));
            }
            if (samples.Count < 8)
            {
                log?.Invoke($"band {b}: only {samples.Count} chunks, skipped");
                continue;
            }

            double measuredTurns = 0, radiusSum = 0;
            int intervals = 0, unwrapOutliers = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                double midLba = 0.5 * (samples[i].Lba + samples[i - 1].Lba + chunk);
                double localPeriod = periodAt(midLba) * periodScale;
                double raw = (samples[i].Time - samples[i - 1].Time) / localPeriod;
                int gap = (int)((samples[i].Lba - samples[i - 1].Lba) / (uint)chunk) - 1;
                gap = Math.Max(0, gap);
                double midFrac = (samples[i].Lba - chunk / 2.0) / total;
                double nominalRadius = RadiusAt(midLba);
                double expected = (gap + 1) * chunkBits * bit / (2 * Math.PI * nominalRadius);
                double dtheta = raw - Math.Round(raw - expected);
                while (dtheta <= 0) dtheta += 1;
                // A single mis-unwrapped interval would add ~1 turn; fall back to the nominal
                // angle when the residual angle is implausibly far from the expected one.
                if (Math.Abs(dtheta - expected) > 0.25)
                {
                    dtheta = expected;
                    unwrapOutliers++;
                }
                measuredTurns += dtheta;
                radiusSum += (gap + 1) * chunkBits * bit / (2 * Math.PI * dtheta);
                intervals++;
            }
            if (intervals == 0) continue;

            double measuredRadius = radiusSum / intervals;
            double modelTurns = 0, modelRadiusSum = 0;
            int modelCount = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                int gap = Math.Max(0, (int)((samples[i].Lba - samples[i - 1].Lba) / (uint)chunk) - 1);
                for (int g = 0; g <= gap; g++)
                {
                    uint lba = samples[i - 1].Lba + (uint)(g * chunk);
                    double frac = (lba + chunk / 2.0) / total;
                    double radius = RadiusAt(lba + chunk / 2.0);
                    modelTurns += chunkBits * bit / (2 * Math.PI * radius);
                    modelRadiusSum += radius;
                    modelCount++;
                }
            }
            double modelRadius = modelCount > 0 ? modelRadiusSum / modelCount : 0;
            double residual = measuredTurns - modelTurns;
            double meanTau = (samples[^1].Time - samples[0].Time) / Math.Max(1, samples.Count - 1);
            results.Add(new Band(start, end, samples.Count, failures,
                tStart / 1e6, tEnd / 1e6, fitRmsPercent, meanTau / 1e6,
                measuredTurns, modelTurns, residual, measuredRadius, modelRadius));
            log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"band {b}: winding={measuredTurns:F4} model={modelTurns:F4} residual={residual:F4} turns " +
                $"r={measuredRadius:F4}/{modelRadius:F4} mm period={tStart / 1e6:F3}-{tEnd / 1e6:F3} ms " +
                $"fit={fitRmsPercent:F2}% failures={failures} unwrap={unwrapOutliers}"));
        }
        if (results.Count == 0) throw new InvalidOperationException("No usable band.");
        double meanResidual = results.Average(v => v.ResidualTurns);
        double maxResidual = results.Max(v => Math.Abs(v.ResidualTurns));
        double meanDelta = results.Average(v => v.MeasuredRadiusMm - v.ModelRadiusMm);
        double maxDelta = results.Max(v => Math.Abs(v.MeasuredRadiusMm - v.ModelRadiusMm));
        return new Result(label, speedKbps, total, results, meanResidual, maxResidual, meanDelta, maxDelta);
    }

    private static (Func<double, double> At, double RmsPercent) FitPeriod(
        List<(double Lba, double PeriodNs)> points, uint start, uint end)
    {
        // Reject a period estimate that disagrees with the majority (typically a harmonic
        // picked at the outer edge); CLV also requires T to grow with radius.
        var ordered = points.OrderBy(p => p.Lba).ToList();
        var medians = ordered.Select(p => p.PeriodNs).OrderBy(v => v).ToList();
        double median = medians[medians.Count / 2];
        var deviations = ordered.Select(p => Math.Abs(p.PeriodNs - median)).OrderBy(v => v).ToList();
        double mad = deviations[deviations.Count / 2];
        double limit = Math.Max(0.01 * median, 3 * mad);
        var kept = ordered.Where(p => Math.Abs(p.PeriodNs - median) <= limit).ToList();
        if (kept.Count < 2) kept = ordered;
        double meanX = kept.Average(p => p.Lba);
        double meanY = kept.Average(p => p.PeriodNs);
        double sxx = kept.Sum(p => (p.Lba - meanX) * (p.Lba - meanX));
        double sxy = kept.Sum(p => (p.Lba - meanX) * (p.PeriodNs - meanY));
        double slope = sxx > 0 ? sxy / sxx : 0;
        if (slope < 0) slope = 0;
        double intercept = meanY - slope * meanX;
        double rms = Math.Sqrt(kept.Average(p => Math.Pow(p.PeriodNs - (intercept + slope * p.Lba), 2)));
        double rmsPercent = meanY > 0 ? rms / meanY * 100 : 0;
        double At(double lba)
        {
            if (kept.Count == 1) return kept[0].PeriodNs;
            double predicted = intercept + slope * lba;
            // Do not extrapolate far outside the measured range; clamp to the fitted ends.
            double min = kept.Min(p => p.Lba);
            double max = kept.Max(p => p.Lba);
            if (lba < min) predicted = intercept + slope * min;
            if (lba > max) predicted = intercept + slope * max;
            return predicted > 1e6 ? predicted : meanY;
        }
        return (At, rmsPercent);
    }

    private static PhaseMath.PeriodFit? MeasurePeriod(ITimedReadDrive drive, DiscProfile profile,
        uint lba, int count, CancellationToken cancel)
    {
        uint second = lba + profile.AlignSectors;
        double fraction = lba / (double)profile.TotalSectors;
        double radius = Math.Sqrt(24.0 * 24.0 + (58.0 * 58.0 - 24.0 * 24.0) * fraction);
        double expectedTheta = profile.AlignSectors * profile.SectorBits * profile.BitMm / radius;
        var times = new List<double>(count);
        var diffs = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(Random.Shared.Next(0, 10));
            if (!drive.TryRead(lba, out double first, out _)) continue;
            Thread.Sleep(Random.Shared.Next(0, 6));
            if (!drive.TryRead(second, out double next, out _)) continue;
            times.Add(first);
            diffs.Add(next - first);
        }
        if (times.Count < count * 2 / 3) return null;
        var fit = PhaseMath.EstimatePeriod(times, 2e6, 120e6);
        if (fit.Coherence < 0.90 || !double.IsFinite(fit.PeriodNs)) return null;
        double chosen = SlopeCalibration.ChoosePeriod(fit.PeriodNs, fit.Coherence, times, diffs, expectedTheta);
        // Refine T from the paired phase differences: dt/T = k + theta/2pi, so each pair gives
        // an independent estimate once k is fixed by the chosen period. The median is robust to
        // a wrong k on a few pairs and removes the periodogram's 0.1-0.5 % bin bias.
        double expectedFraction = expectedTheta / (2 * Math.PI);
        var refined = new List<double>(diffs.Count);
        foreach (double diff in diffs)
        {
            double raw = diff / chosen;
            double k = Math.Round(raw - expectedFraction);
            double candidate = diff / (k + expectedFraction);
            if (double.IsFinite(candidate) && candidate is > 2e6 and < 120e6) refined.Add(candidate);
        }
        if (refined.Count >= diffs.Count / 2)
        {
            refined.Sort();
            chosen = refined[refined.Count / 2];
        }
        return new PhaseMath.PeriodFit(chosen, fit.Coherence);
    }
}
