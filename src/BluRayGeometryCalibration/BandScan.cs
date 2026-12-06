using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>
/// Contiguous band scan. Unlike the paired-probe estimator, this reads a band sequentially and
/// measures the absolute winding angle from the elapsed time and the local spindle period:
/// theta = elapsed / T. That is the quantity a burn actually needs, and it does not require
/// fitting radii. A local radius also follows from the mean chunk time.
/// </summary>
public static class BandScan
{
    public sealed record Band(
        uint StartLba, uint EndLba, int Chunks,
        double PeriodStartMs, double PeriodEndMs, double PeriodDriftPercent,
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
        int speedKbps = 0, string label = "", int gapMs = 0, double innerMm = 24.0, double outerMm = 58.0, Action<string>? log = null,
        CancellationToken cancel = default)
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

        for (int b = 0; b < bands; b++)
        {
            cancel.ThrowIfCancellationRequested();
            uint start = (uint)(total * startFraction) + (uint)(b * stride);
            start = (start + 31) / 32 * 32;
            uint end = Math.Min(total, start + (uint)lengthSectors);
            end = end / 32 * 32;
            if (end <= start + (uint)chunk * 4) continue;

            var periodStart = MeasurePeriod(drive, profile, start, 48, cancel);
            var periodEnd = MeasurePeriod(drive, profile, end - 64, 48, cancel);
            if (periodStart is null || periodEnd is null)
            {
                log?.Invoke($"band {b}: period unavailable, skipped");
                continue;
            }
            double tStart = periodStart.Value.PeriodNs, tEnd = periodEnd.Value.PeriodNs;
            double drift = Math.Abs(tEnd - tStart) / tStart * 100;
            double period = 0.5 * (tStart + tEnd);

            var buffer = new byte[chunk * 2048];
            var times = new List<double>(1024);
            int failures = 0;
            for (uint lba = start; lba + (uint)chunk <= end; lba += (uint)chunk)
            {
                cancel.ThrowIfCancellationRequested();
                bool ok = false;
                double ns = 0;
                for (int attempt = 0; attempt < 2 && !ok; attempt++)
                    ok = drive.TryReadBlocks(lba, (ushort)chunk, buffer, out ns);
                if (!ok)
                {
                    failures++;
                    if (failures > 4) break;
                    continue;
                }
                times.Add(ns);
            }
            if (times.Count < 8)
            {
                log?.Invoke($"band {b}: only {times.Count} chunks, skipped");
                continue;
            }
            double meanTau = (times[^1] - times[0]) / (times.Count - 1);
            // A READ command has a rotational latency of several turns on this drive, so the
            // elapsed time is not the winding. Unwrap the phase increment of each consecutive
            // pair instead: dt/T = k + dtheta, with k chosen from the nominal angle.
            double measuredTurns = 0, radiusSum = 0;
            int intervals = 0;
            for (int i = 1; i < times.Count; i++)
            {
                // Interpolate the spindle period across the band; a 0.5 % drift over 600 turns
                // would otherwise bias the winding by several turns.
                double localPeriod = tStart + (tEnd - tStart) * (i - 0.5) / (times.Count - 1);
                double raw = (times[i] - times[i - 1]) / localPeriod;
                double midFrac = (start + (uint)((i - 0.5) * chunk)) / total;
                double nominalRadius = Math.Sqrt(innerMm * innerMm + (outerMm * outerMm - innerMm * innerMm) * midFrac);
                double expected = chunkBits * bit / (2 * Math.PI * nominalRadius);
                double dtheta = raw - Math.Round(raw - expected);
                if (dtheta <= 0) dtheta += 1;
                measuredTurns += dtheta;
                radiusSum += chunkBits * bit / (2 * Math.PI * dtheta);
                intervals++;
            }
            double measuredRadius = radiusSum / intervals;
            double modelTurns = 0;
            double modelRadiusSum = 0;
            // Measured winding covers the n-1 intervals; compare with the same n-1 chunks.
            for (int i = 1; i < times.Count; i++)
            {
                double frac = (start + (uint)(i * chunk) + chunk / 2.0) / total;
                double radius = Math.Sqrt(innerMm * innerMm + (outerMm * outerMm - innerMm * innerMm) * frac);
                modelTurns += chunkBits * bit / (2 * Math.PI * radius);
                modelRadiusSum += radius;
            }
            double modelRadius = modelRadiusSum / times.Count;
            double residual = measuredTurns - modelTurns;
            results.Add(new Band(start, end, times.Count, tStart / 1e6, tEnd / 1e6, drift,
                meanTau / 1e6, measuredTurns, modelTurns, residual, measuredRadius, modelRadius));
            log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"band {b}: winding={measuredTurns:F4} model={modelTurns:F4} residual={residual:F4} turns " +
                $"r={measuredRadius:F4}/{modelRadius:F4} mm drift={drift:F2}%"));
        }
        if (results.Count == 0) throw new InvalidOperationException("No usable band.");
        double meanResidual = results.Average(v => v.ResidualTurns);
        double maxResidual = results.Max(v => Math.Abs(v.ResidualTurns));
        double meanDelta = results.Average(v => v.MeasuredRadiusMm - v.ModelRadiusMm);
        double maxDelta = results.Max(v => Math.Abs(v.MeasuredRadiusMm - v.ModelRadiusMm));
        return new Result(label, speedKbps, total, results, meanResidual, maxResidual, meanDelta, maxDelta);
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
        return new PhaseMath.PeriodFit(chosen, fit.Coherence);
    }
}
