using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>
/// Contiguous band scan. A READ command on this drive has a rotational latency of several
/// turns, so elapsed time is not the winding: unwrap the phase increment of each consecutive
/// completion instead. The spindle period is measured at five positions in each band and a
/// linear T(lba) fit is used. Recovered retries are dropped (their error-recovery time is not
/// a whole number of turns); persistent failures are bridged with the model angle. A band is
/// rejected unless its residual, radius and unwrap count are physically consistent.
/// </summary>
public static class BandScan
{
    public sealed record Band(
        uint StartLba, uint EndLba, int Chunks, int Failures,
        double PeriodStartMs, double PeriodEndMs, double PeriodFitRmsPercent,
        double MeanChunkMs, double MeasuredTurns, double ModelTurns,
        double ResidualTurns, double MeasuredRadiusMm, double ModelRadiusMm,
        int Retried, double? EndPeriodMs, double? PeriodDriftPercent, int Switches, int Repaired,
        double[] StatesMs);

    public sealed record Result(
        string Label, int SpeedKbps, uint TotalSectors,
        IReadOnlyList<Band> Bands,
        double MeanResidualTurns, double MaxAbsResidualTurns,
        double MeanRadiusDeltaMm, double MaxAbsRadiusDeltaMm,
        int RejectedBands, IReadOnlyList<string> RejectedReasons);

    public static Result Run(ITimedReadDrive drive, DiscProfile profile,
        int bands = 20, int lengthSectors = 100_000, int chunk = 32,
        double startFraction = 0.02, double endFraction = 0.92,
        int speedKbps = 0, string label = "", int gapMs = 0,
        double innerMm = 24.0, double outerMm = 58.0,
        double periodScale = 1.0, Func<double, double>? radiusModel = null, double? fixedPeriodMs = null,
        IReadOnlyList<double>? periodStatesMs = null, bool periodAuto = false,
        bool periodAtStart = false, double periodSlopeMsPerMm = 0,
        IReadOnlyList<(uint Start, uint End)>? exclude = null,
        Action<string>? log = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(drive);
        if (periodAuto && periodStatesMs is { Count: > 0 })
            throw new ArgumentException("--period-states and --period-auto cannot be combined.");
        uint total = Math.Min(drive.Capacity, profile.TotalSectors);
        profile = profile with { TotalSectors = total };
        double bit = profile.BitMm;
        chunk = Math.Max(8, chunk);
        var results = new List<Band>();
        var rejected = new List<string>();
        var observedPeriodsMs = new List<double>();
        double span = (endFraction - startFraction) * total;
        int stride = Math.Max(chunk, (int)(span / Math.Max(1, bands)) / chunk * chunk);
        double chunkBits = chunk * profile.SectorBits;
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
            if (exclude is not null && exclude.Any(range => start <= range.End && end >= range.Start))
            {
                rejected.Add($"band {b} overlaps an excluded speed-zone boundary");
                continue;
            }

            Func<double, double> periodAt;
            double fitRmsPercent, tStart, tEnd;
            IReadOnlyList<double>? activeStatesMs = periodStatesMs;
            if (periodAtStart)
            {
                // Measure period at the actual band start (and end when possible) instead of
                // assuming a global state. This avoids the start-frac vs radius mismatch that
                // made fixed-period bands fail.
                double expected = 0.635 * RadiusAt(start);
                PeriodDiagnostics.Probe startProbe = default;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var probe = PeriodDiagnostics.Run(drive, profile, start, 64, gapMs: 4, cancel: cancel, expectedPeriodMs: expected);
                    if (probe.Coherence > startProbe.Coherence) startProbe = probe;
                    if (startProbe.Coherence >= 0.95) break;
                }
                log?.Invoke($"band {b}: start probe period={startProbe.FullPeriodMs:F4} ms coherence={startProbe.Coherence:F3} samples={startProbe.Samples}");
                if (!double.IsFinite(startProbe.FullPeriodMs) || startProbe.Coherence < 0.90)
                {
                    rejected.Add($"band {b}: start period unavailable");
                    log?.Invoke($"band {b}: start period unavailable, skipped");
                    continue;
                }
                double startMs = startProbe.FullPeriodMs;
                double startRadius = RadiusAt(start);
                // CLV: T grows with radius. A caller-supplied slope (ms/mm) extrapolates from
                // the measured start period without relying on a second, noisier probe.
                periodAt = lba => (startMs + periodSlopeMsPerMm * (RadiusAt(lba) - startRadius)) * 1e6;
                fitRmsPercent = 0;
                tStart = startMs * 1e6;
                tEnd = (startMs + periodSlopeMsPerMm * (RadiusAt(end) - startRadius)) * 1e6;
                observedPeriodsMs.Add(startMs);
            }
            else if (fixedPeriodMs is { } fixedPeriod)
            {
                // Controlled experiment: use a caller-supplied period and do NOT re-estimate it.
                double fixedNs = fixedPeriod * 1e6;
                periodAt = _ => fixedNs;
                fitRmsPercent = 0;
                tStart = tEnd = fixedNs;
            }
            else if (periodStatesMs is { Count: > 0 })
            {
                double firstState = periodStatesMs[0] * 1e6;
                periodAt = _ => firstState;
                fitRmsPercent = 0;
                tStart = tEnd = firstState;
            }
            else
            {
                var periodPoints = new List<(double Lba, double PeriodNs)>();
                foreach (double f in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                {
                    uint probe = (uint)(start + (end - start) * f);
                    probe = Math.Min(probe, end - profile.AlignSectors - 1);
                    probe = probe / 32 * 32;
                    double expectedTheta = profile.AlignSectors * profile.SectorBits * profile.BitMm / RadiusAt(probe);
                    var measured = MeasurePeriod(drive, profile, probe, 32, expectedTheta, cancel);
                    if (measured is { } period)
                    {
                        periodPoints.Add((probe, period.PeriodNs));
                        observedPeriodsMs.Add(period.PeriodNs / 1e6);
                    }
                }
                if (periodPoints.Count < 2)
                {
                    rejected.Add($"band {b}: period unavailable");
                    log?.Invoke($"band {b}: period unavailable, skipped");
                    continue;
                }
                (periodAt, fitRmsPercent) = FitPeriod(periodPoints, start, end);
                tStart = periodAt(start);
                tEnd = periodAt(end);
            }

            var buffer = new byte[chunk * 2048];
            var samples = new List<(uint Lba, double Time)>(1024);
            int failures = 0, retried = 0, maxChunks = (int)((end - start) / (uint)chunk);
            for (uint lba = start; lba + (uint)chunk <= end; lba += (uint)chunk)
            {
                cancel.ThrowIfCancellationRequested();
                if (gapMs > 0) Thread.Sleep(gapMs);
                bool ok = false, recovered = false;
                double ns = 0;
                for (int attempt = 0; attempt < 3 && !ok; attempt++)
                {
                    ok = drive.TryReadBlocks(lba, (ushort)chunk, buffer, out ns);
                    if (!ok) Thread.Sleep(20);
                    else if (attempt > 0) recovered = true;
                }
                if (!ok)
                {
                    failures++;
                    if (failures > Math.Max(8, maxChunks / 20)) break;
                    continue;
                }
                // A retry folds the drive's error-recovery time into the interval; that time
                // is not a whole number of turns, so drop the interval instead of bridging it.
                if (recovered) { retried++; continue; }
                samples.Add((lba, ns));
            }
            if (samples.Count < 8)
            {
                rejected.Add($"band {b}: only {samples.Count} chunks");
                log?.Invoke($"band {b}: only {samples.Count} chunks, skipped");
                continue;
            }

            // Post-scan period check: the drive can switch speed state between the start probes
            // and the scan. A period change during the scan biases every interval, so a band is
            // only accepted when the end period matches the start fit.
            double? endPeriodMs = null, periodDriftPercent = null;
            if (!periodAtStart && fixedPeriodMs is null && periodStatesMs is null)
            {
                uint endProbe = end > profile.AlignSectors * 2
                    ? Math.Max(start, (end - profile.AlignSectors * 2) / 32 * 32) : start;
                if (endProbe + profile.AlignSectors > end)
                {
                    rejected.Add($"band {b}: too short for end period gate");
                    log?.Invoke($"band {b}: too short for end period gate, skipped");
                    continue;
                }
                double endExpected = profile.AlignSectors * profile.SectorBits * profile.BitMm / RadiusAt(endProbe);
                var endProbePeriod = MeasurePeriod(drive, profile, endProbe, 32, endExpected, cancel);
                if (endProbePeriod is not { } endFit)
                {
                    rejected.Add($"band {b}: end period unavailable");
                    log?.Invoke($"band {b}: end period unavailable, skipped");
                    continue;
                }
                endPeriodMs = endFit.PeriodNs / 1e6;
                observedPeriodsMs.Add(endPeriodMs.Value);
                double startPeriodMs = periodAt(endProbe) / 1e6;
                periodDriftPercent = startPeriodMs > 0 ? (endPeriodMs.Value - startPeriodMs) / startPeriodMs * 100 : 0;
                if (periodAuto)
                {
                    var states = ClusterPeriods(observedPeriodsMs);
                    if (states.Count > 1)
                    {
                        activeStatesMs = states;
                        log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                            $"band {b}: period states {string.Join(",", states.Select(v => v.ToString("F4", CultureInfo.InvariantCulture)))} ms"));
                    }
                }
                if ((activeStatesMs is null || activeStatesMs.Count <= 1) && Math.Abs(periodDriftPercent.Value) > 0.05)
                {
                    string driftReason = string.Create(CultureInfo.InvariantCulture,
                        $"band {b}: period drift {periodDriftPercent:+0.000;-0.000}% (start {startPeriodMs:F4}, end {endPeriodMs:F4} ms)");
                    rejected.Add(driftReason);
                    log?.Invoke("rejected " + driftReason);
                    continue;
                }
            }

            var rawTurns = new List<double>(samples.Count);
            var expectedTurns = new List<double>(samples.Count);
            double totalArc = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                double midLba = 0.5 * (samples[i].Lba + samples[i - 1].Lba + chunk);
                double localPeriod = periodAt(midLba) * periodScale;
                rawTurns.Add((samples[i].Time - samples[i - 1].Time) / localPeriod);
                int gap = (int)((samples[i].Lba - samples[i - 1].Lba) / (uint)chunk) - 1;
                gap = Math.Max(0, gap);
                double nominalRadius = RadiusAt(midLba);
                double arc = (gap + 1) * chunkBits * bit;
                expectedTurns.Add(arc / (2 * Math.PI * nominalRadius));
                totalArc += arc;
            }
            if (rawTurns.Count == 0) { rejected.Add($"band {b}: no intervals"); continue; }
            // Integer unwrapping with physical bounds; with penalty 0 this is per-interval
            // rounding, and an outlier is counted rather than fitted away.
            if (periodAuto)
            {
                var discoveryDt = new List<double>(samples.Count - 1);
                for (int i = 1; i < samples.Count; i++) discoveryDt.Add(samples[i].Time - samples[i - 1].Time);
                var initial = ClusterPeriods(observedPeriodsMs);
                if (initial.Count == 0)
                {
                    double midLba = 0.5 * (start + end);
                    initial = new List<double> { periodAt(midLba) / 1e6 };
                }
                var discovered = PeriodStateDiscovery.Discover(discoveryDt, expectedTurns, initial);
                if (discovered.Count > 1)
                {
                    activeStatesMs = discovered;
                    log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                        $"band {b}: discovered periods {string.Join(",", discovered.Select(v => v.ToString("F4", CultureInfo.InvariantCulture)))} ms"));
                }
            }
            double measuredTurns;
            int intervals, unwrapOutliers, switchCount = 0, repairedCount = 0;
            if (activeStatesMs is { Count: > 0 })
            {
                var dts = new List<double>(samples.Count - 1);
                for (int i = 1; i < samples.Count; i++) dts.Add(samples[i].Time - samples[i - 1].Time);
                var statesNs = activeStatesMs.Select(v => v * 1e6).ToArray();
                var switched = SwitchingUnwrap.Unwrap(dts, expectedTurns, statesNs, minSegment: 10);
                measuredTurns = switched.Turns;
                intervals = dts.Count;
                unwrapOutliers = switched.Outliers;
                switchCount = switched.Switches;
                repairedCount = switched.Repaired;
            }
            else
            {
                var unwrapped = ViterbiUnwrap.Unwrap(rawTurns, expectedTurns);
                measuredTurns = unwrapped.Turns;
                intervals = unwrapped.Intervals;
                unwrapOutliers = unwrapped.Outliers;
            }
            if (measuredTurns <= 1e-9) { rejected.Add($"band {b}: zero winding"); continue; }
            double measuredRadius = totalArc / (2 * Math.PI * measuredTurns);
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
            // Reject physically impossible or period-biased bands instead of publishing them.
            bool switching = activeStatesMs is { Count: > 1 };
            double residualLimit = switching
                ? Math.Max(1.0, 0.0015 * Math.Abs(modelTurns))
                : Math.Max(2.0, 0.005 * Math.Abs(modelTurns));
            bool valid = fitRmsPercent <= 0.5
                && measuredRadius is > 20 and < 62
                && Math.Abs(measuredRadius - modelRadius) < 3.0
                && Math.Abs(residual) <= residualLimit
                && unwrapOutliers <= Math.Max(4, 0.01 * intervals)
                && (!switching || (switchCount <= Math.Max(2, 0.002 * intervals)
                    && repairedCount <= Math.Max(2, 0.005 * intervals)));
            if (!valid)
            {
                string reason = string.Create(CultureInfo.InvariantCulture,
                    $"band {b}: residual={residual:F2}, r={measuredRadius:F3}/{modelRadius:F3}, rms={fitRmsPercent:F2}%, unwrap={unwrapOutliers}/{intervals}, retried={retried}");
                rejected.Add(reason);
                log?.Invoke("rejected " + reason);
                continue;
            }
            double meanTau = (samples[^1].Time - samples[0].Time) / Math.Max(1, samples.Count - 1);
            results.Add(new Band(start, end, samples.Count, failures,
                tStart / 1e6, tEnd / 1e6, fitRmsPercent, meanTau / 1e6,
                measuredTurns, modelTurns, residual, measuredRadius, modelRadius, retried,
                endPeriodMs, periodDriftPercent, switchCount, repairedCount,
                activeStatesMs?.ToArray() ?? Array.Empty<double>()));
            log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"band {b}: winding={measuredTurns:F4} model={modelTurns:F4} residual={residual:F4} turns " +
                $"r={measuredRadius:F4}/{modelRadius:F4} mm period={tStart / 1e6:F3}-{tEnd / 1e6:F3} ms " +
                $"fit={fitRmsPercent:F2}% failures={failures} retried={retried} unwrap={unwrapOutliers} " +
                $"drift={(periodDriftPercent is { } d ? d.ToString("+0.000;-0.000", CultureInfo.InvariantCulture) : "n/a")}% switches={switchCount} bridged={repairedCount}"));
        }
        if (results.Count == 0)
            throw new InvalidOperationException("No usable band" +
                (rejected.Count > 0 ? ": " + string.Join("; ", rejected) : "."));
        double meanResidual = results.Average(v => v.ResidualTurns);
        double maxResidual = results.Max(v => Math.Abs(v.ResidualTurns));
        double meanDelta = results.Average(v => v.MeasuredRadiusMm - v.ModelRadiusMm);
        double maxDelta = results.Max(v => Math.Abs(v.MeasuredRadiusMm - v.ModelRadiusMm));
        return new Result(label, speedKbps, total, results, meanResidual, maxResidual, meanDelta, maxDelta,
            rejected.Count, rejected);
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

    private static List<double> ClusterPeriods(List<double> values)
    {
        var sorted = values.Where(double.IsFinite).OrderBy(v => v).ToList();
        if (sorted.Count < 4) return sorted.Count == 0 ? new List<double>() : new List<double> { sorted[sorted.Count / 2] };
        if (sorted[^1] / sorted[0] < 1.05) return new List<double> { sorted[sorted.Count / 2] };
        int split = 0;
        double bestGap = -1;
        for (int i = 1; i < sorted.Count; i++)
        {
            double gap = sorted[i] - sorted[i - 1];
            if (gap > bestGap) { bestGap = gap; split = i; }
        }
        if (split < 1 || sorted.Count - split < 1 || bestGap < 0.2) return new List<double> { sorted[sorted.Count / 2] };
        static double Median(List<double> v) => v[v.Count / 2];
        return new List<double> { Median(sorted.GetRange(0, split)), Median(sorted.GetRange(split, sorted.Count - split)) };
    }

    private static PhaseMath.PeriodFit? MeasurePeriod(ITimedReadDrive drive, DiscProfile profile,
        uint lba, int count, double expectedTheta, CancellationToken cancel)
    {
        uint second = lba + profile.AlignSectors;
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
        if (!double.IsFinite(chosen)) return null;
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
