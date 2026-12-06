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
        int speedKbps = 0, string label = "", Action<string>? log = null,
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

            var periodStart = MeasurePeriod(drive, start, 48, cancel);
            var periodEnd = MeasurePeriod(drive, end - 64, 48, cancel);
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
            for (uint lba = start; lba + (uint)chunk <= end; lba += (uint)chunk)
            {
                cancel.ThrowIfCancellationRequested();
                if (!drive.TryReadBlocks(lba, (ushort)chunk, buffer, out double ns)) break;
                times.Add(ns);
            }
            if (times.Count < 8)
            {
                log?.Invoke($"band {b}: only {times.Count} chunks, skipped");
                continue;
            }
            double tau = (times[^1] - times[0]) / (times.Count - 1);
            double elapsed = times[^1] - times[0] + tau;
            double measuredTurns = elapsed / period;
            double measuredRadius = chunkBits * bit * period / (2 * Math.PI * tau);
            double modelTurns = 0;
            double modelRadiusSum = 0;
            for (int i = 0; i < times.Count; i++)
            {
                double frac = (start + (uint)(i * chunk) + chunk / 2.0) / total;
                double radius = Math.Sqrt(24.0 * 24.0 + (58.0 * 58.0 - 24.0 * 24.0) * frac);
                modelTurns += chunkBits * bit / (2 * Math.PI * radius);
                modelRadiusSum += radius;
            }
            double modelRadius = modelRadiusSum / times.Count;
            double residual = measuredTurns - modelTurns;
            results.Add(new Band(start, end, times.Count, tStart / 1e6, tEnd / 1e6, drift,
                tau / 1e6, measuredTurns, modelTurns, residual, measuredRadius, modelRadius));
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

    private static PhaseMath.PeriodFit? MeasurePeriod(ITimedReadDrive drive, uint lba, int count,
        CancellationToken cancel)
    {
        var times = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(Random.Shared.Next(0, 12));
            if (drive.TryRead(lba, out double ns, out _)) times.Add(ns);
        }
        if (times.Count < count * 2 / 3) return null;
        var fit = PhaseMath.EstimatePeriod(times, 2e6, 120e6);
        return fit.Coherence < 0.90 || !double.IsFinite(fit.PeriodNs) ? null : fit;
    }
}
