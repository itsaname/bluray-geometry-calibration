using System.Collections.Concurrent;
using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>One measured (LBA, radius) sample with its fitting weight.</summary>
public readonly record struct CalibrationPoint(uint Lba, double RadiusMm, double Weight)
{
    public double PeriodMs { get; init; }
    public int UsableAngles { get; init; }
    public int DroppedAngles { get; init; }
    public double ElapsedMs { get; init; }
}

/// <summary>Result of a slope calibration, optionally with cubic pitch coefficients.</summary>
public sealed record CalibrationResult(
    double InnerRadiusMm,
    double OuterRadiusMm,
    double PitchUm,
    double RmsResidualMm,
    double InnerStdErrMm,
    double OuterStdErrMm,
    double ReducedChiSquare,
    double UnweightedRmsMm,
    bool Suspect,
    IReadOnlyList<CalibrationPoint> Points,
    CubicPitchFit.Fit? Cubic);

/// <summary>One candidate evaluation recorded for the period audit log.</summary>
public sealed record PeriodAudit(
    uint Lba, uint Spacing, double BasePeriodMs, double ExpectedThetaDeg, bool AllowRecovery,
    double[] CandidatePeriodMs, double[] Coherence, double[] PhaseDistance, bool[] Recovery,
    int SelectedIndex, string Outcome);

/// <summary>Blu-ray 25 GB single-layer geometry constants.</summary>
public sealed record DiscProfile(double BitMm, double SectorBits, uint AlignSectors,
    double NominalInnerRadiusMm, double NominalPitchMm, uint TotalSectors)
{
    public static DiscProfile BluRay(uint totalSectors)
    {
        if (totalSectors is < 11_000_000 or > 12_219_392 || totalSectors % 32 != 0)
            throw new NotSupportedException(
                "Only single-layer 25 GB Blu-ray is supported (11,000,000-12,219,392 sectors, multiple of 32).");
        // Physical recording-unit constant: (2760 run-in/out + 496*1932 data + 1104) / 32
        // = 30,066.75 channel bits per 2048-byte sector. Fixed by the format, independent of
        // the reported capacity (spare-area formatting changes the sector count, not this).
        const double sectorBits = (2760.0 + 496 * 1932 + 1104) / 32;
        return new(74.5e-6, sectorBits, 32, 24.0, 0.32e-3, totalSectors);
    }

    /// <summary>Channel bit reached when the cluster containing <paramref name="lba"/> finishes.</summary>
    public double CompletionBit(uint lba)
        => (Math.Floor(lba / (double)AlignSectors) + 1) * AlignSectors * SectorBits;
}

public interface ITimedReadDrive
{
    uint Capacity { get; }
    bool SupportsFua { get; }
    bool TryRead(uint lba, out double completionNs, out string error);
    bool TryReadBlocks(uint lba, ushort blocks, byte[] buffer, out double completionNs);
}

/// <summary>
/// Camera-free radius calibration from local phase slope. Two reads one or two clusters
/// apart give dtheta = dn / r, so r follows without cross-radius unwrapping. Each radius is
/// averaged over several angular positions one turn apart; points are SNR-weighted and the
/// fit is seeded with a Theil-Sen slope so a few zone-change outliers cannot bias it.
/// </summary>
public static class SlopeCalibration
{
    public static readonly ConcurrentQueue<PeriodAudit> PeriodAudits = new();
    public static CalibrationResult Run(ITimedReadDrive drive, DiscProfile profile,
        int points = 60, int angles = 6, int reps = 16, double maxFraction = 0.92,
        int delayMs = 0, IReadOnlyList<(uint Start, uint End)>? exclude = null,
        bool multiSpacing = false,
        Action<string>? log = null, CancellationToken cancel = default,
        string angleMode = "fixed", int angleSeed = 0, double periodPriorMsPerMm = 0,
        double pointTimeoutSeconds = 0, int chunkPoints = 0, double cooldownSeconds = 0,
        double minFraction = 0.02, bool allowPeriodRecovery = false, bool strictSpacingVote = false)
    {
        while (PeriodAudits.TryDequeue(out _)) { }
        ArgumentNullException.ThrowIfNull(drive);
        if (drive.Capacity == 0) throw new InvalidOperationException("No readable media.");
        uint total = Math.Min(drive.Capacity, profile.TotalSectors);
        profile = profile with { TotalSectors = total };
        double bit = profile.BitMm;
        angles = Math.Max(3, angles);

        var pointsOut = new List<CalibrationPoint>();
        int processed = 0;
        var order = Enumerable.Range(0, points).ToArray();
        Random.Shared.Shuffle(order);
        foreach (int i in order)
        {
            cancel.ThrowIfCancellationRequested();
            var pointWatch = System.Diagnostics.Stopwatch.StartNew();
            int auditStart = PeriodAudits.Count;
            if (chunkPoints > 0 && processed > 0 && processed % chunkPoints == 0 && cooldownSeconds > 0)
            {
                log?.Invoke($"cooldown {cooldownSeconds:F0} s after {processed} points");
                Thread.Sleep(TimeSpan.FromSeconds(cooldownSeconds));
            }
            processed++;
            if (delayMs > 0) Thread.Sleep(delayMs);
            double frac = minFraction + (maxFraction - minFraction) * i / Math.Max(1, points - 1);
            double rNominal = Math.Sqrt(24.0 * 24.0 + (58.0 * 58.0 - 24.0 * 24.0) * frac);
            // One cluster gives ~170 deg at the inner radius but only ~100 deg mid-disc;
            // two clusters exceed the 175 deg gate below 47 mm and give 141-175 deg above it.
            uint delta = rNominal < 47.0 ? profile.AlignSectors : profile.AlignSectors * 2;
            var spacings = multiSpacing
                ? FisherDesign.Choose(rNominal, profile, count: 3)
                : new[] { delta };
            uint maxSpacing = spacings.Max();
            uint lba = Align((uint)(total * frac), profile.AlignSectors);
            if (lba + maxSpacing >= total) continue;
            bool Blocked(uint x) => exclude is not null && exclude.Any(r => x >= r.Start && x <= r.End);
            if (Blocked(lba))
            {
                log?.Invoke($"skip LBA {lba}: excluded range");
                continue;
            }
            double sectorsPerTurn = 2 * Math.PI * rNominal / (profile.SectorBits * bit);
            double[] offsets = AngleOffsets(angleMode, angles, sectorsPerTurn, angleSeed + i);
            var radii = new List<(double Radius, double Weight)>(angles * spacings.Count);
            var periods = new List<double>(angles * spacings.Count);
            var spacingsUsed = new List<uint>(angles * spacings.Count);
            double firstPeriod = 0;
            for (int k = 0; k < angles; k++)
            {
                uint probe = lba + (uint)Math.Round(offsets[k]);
                foreach (uint spacing in spacings)
                {
                    if (probe + spacing >= total) continue;
                    if (Blocked(probe) || Blocked(probe + spacing)) continue;
                    double expectedThetaRad = spacing * profile.SectorBits * bit / rNominal;
                    log?.Invoke($"measure LBA {probe} -> {probe + spacing}");
                    double periodPriorMs = periodPriorMsPerMm > 0
                        ? periodPriorMsPerMm * rNominal : 0;
                    var measured = Measure(drive, probe, probe + spacing, reps, expectedThetaRad, cancel, periodPriorMs,
                        pointTimeoutSeconds, allowPeriodRecovery);
                    if (measured is null) continue;
                    var (phase, sigma, coherence, periodMs) = measured.Value;
                    if (phase < 8 || phase > 175) continue;
                    if (firstPeriod == 0) firstPeriod = periodMs;
                    else if (Math.Abs(periodMs - firstPeriod) / firstPeriod > 0.10) continue;
                    double dn = profile.CompletionBit(probe + spacing) - profile.CompletionBit(probe);
                    double radius = dn / (phase * Math.PI / 180) * bit;
                    double sigmaRad = Math.Max(sigma, 0.5) * Math.PI / 180;
                    double thetaRad = phase * Math.PI / 180;
                    radii.Add((radius, thetaRad * thetaRad / (radius * radius * sigmaRad * sigmaRad)));
                    periods.Add(periodMs);
                    spacingsUsed.Add(spacing);
                }
            }
            if (radii.Count < 3)
            {
                log?.Invoke($"skip LBA {lba}: {radii.Count} usable angles");
                continue;
            }
            // Candidate-level vote per spacing. Each spacing aggregates all candidates
            // from all blocks/angles (phase-consistent only); the winning cluster is the
            // one with the largest summed coherence. The winning periods of the spacings
            // must then agree, otherwise the point is dropped. This is stricter than a
            // median-of-selected-periods check.
            if (strictSpacingVote && spacings.Count > 1 && radii.Count >= 4)
            {
                var audits = PeriodAudits.ToArray().Skip(auditStart).ToArray();
                var spacingVotes = new List<double>();
                foreach (var group in audits.GroupBy(a => a.Spacing))
                {
                    var candidatePoints = new List<(double Period, double Coherence)>();
                    foreach (var audit in group)
                    {
                        if (audit.SelectedIndex < 0) continue;
                        // Vote with the candidate the per-block chooser actually selected.
                        // Including every phase-consistent harmonic would let a strong
                        // harmonic cluster displace the true fundamental.
                        int ci = Math.Clamp(audit.SelectedIndex, 0, audit.CandidatePeriodMs.Length - 1);
                        candidatePoints.Add((audit.CandidatePeriodMs[ci] * 1e6, audit.Coherence[ci]));
                    }
                    if (candidatePoints.Count < 2) continue;
                    candidatePoints.Sort((x, y) => x.Period.CompareTo(y.Period));
                    var cluster = new List<(double Period, double Coherence)>();
                    var clusters = new List<List<(double Period, double Coherence)>>();
                    foreach (var point in candidatePoints)
                    {
                        if (cluster.Count == 0 || Math.Abs(point.Period - cluster[^1].Period) > 0.005 * cluster[^1].Period)
                        {
                            cluster = new List<(double Period, double Coherence)>();
                            clusters.Add(cluster);
                        }
                        cluster.Add(point);
                    }
                    var best = clusters.OrderByDescending(c => c.Sum(v => v.Coherence)).First();
                    best.Sort((x, y) => x.Period.CompareTo(y.Period));
                    spacingVotes.Add(best[best.Count / 2].Period / 1e6);
                }
                spacingVotes.Sort();
                if (spacingVotes.Count >= 2 && (spacingVotes[^1] - spacingVotes[0]) / spacingVotes[0] > 0.02)
                {
                    log?.Invoke($"skip LBA {lba}: spacing candidate vote failed ({spacingVotes[0]:F4}-{spacingVotes[^1]:F4} ms)");
                    continue;
                }
                if (spacingVotes.Count >= 1)
                {
                    double consensus = spacingVotes[spacingVotes.Count / 2];
                    var keptRadii = new List<(double Radius, double Weight)>();
                    var keptPeriods = new List<double>();
                    var keptSpacings = new List<uint>();
                    for (int vi = 0; vi < periods.Count; vi++)
                    {
                        if (Math.Abs(periods[vi] - consensus) / consensus <= 0.02)
                        {
                            keptRadii.Add(radii[vi]);
                            keptPeriods.Add(periods[vi]);
                            keptSpacings.Add(spacingsUsed[vi]);
                        }
                    }
                    if (keptRadii.Count < 3)
                    {
                        log?.Invoke($"skip LBA {lba}: candidate vote left {keptRadii.Count} angles");
                        continue;
                    }
                    radii = keptRadii; periods = keptPeriods; spacingsUsed = keptSpacings;
                }
            }
            // Period consensus across all angles and spacings. A bimodal distribution means
            // at least one spacing locked an alias; keep the cluster carrying the most weight
            // rather than averaging two incompatible periods.
            if (radii.Count >= 4)
            {
                var orderPeriod = Enumerable.Range(0, periods.Count).OrderBy(i => periods[i]).ToArray();
                var clusters = new List<List<int>>();
                foreach (int idx in orderPeriod)
                {
                    if (clusters.Count == 0 || Math.Abs(periods[idx] - periods[clusters[^1][0]]) > 0.005 * periods[clusters[^1][0]])
                        clusters.Add(new List<int>());
                    clusters[^1].Add(idx);
                }
                var bestCluster = clusters.OrderByDescending(c => c.Sum(i => radii[i].Weight)).First();
                if (bestCluster.Count >= 3 && bestCluster.Count < radii.Count)
                {
                    var oldRadii = radii;
                    var oldPeriods = periods;
                    var oldSpacings = spacingsUsed;
                    radii = bestCluster.Select(i => oldRadii[i]).ToList();
                    periods = bestCluster.Select(i => oldPeriods[i]).ToList();
                    spacingsUsed = bestCluster.Select(i => oldSpacings[i]).ToList();
                    log?.Invoke($"period consensus kept {radii.Count} of {bestCluster.Count + (periods.Count - bestCluster.Count)}");
                }
            }
            if (spacings.Count > 1 && spacingsUsed.Distinct().Count() < 2)
            {
                log?.Invoke($"skip LBA {lba}: no two spacings agree on period");
                continue;
            }
            double weightR = radii.Sum(v => v.Weight);
            double weighted = radii.Sum(v => v.Radius * v.Weight) / weightR;
            // The global fit regresses r^2, so sigma_y = 2r*sigma_r and w_y = w_r/(4r^2).
            double weightY = weightR / (4 * weighted * weighted);
            periods.Sort();
            pointsOut.Add(new CalibrationPoint(lba, weighted, weightY)
            {
                PeriodMs = periods[periods.Count / 2],
                UsableAngles = radii.Count,
                DroppedAngles = angles * spacings.Count - radii.Count,
                ElapsedMs = pointWatch.Elapsed.TotalMilliseconds,
            });
            log?.Invoke($"{pointsOut.Count}/{points} LBA {lba} r {weighted:F4} mm " +
                        $"angles {radii.Count} spread {radii.Max(v => v.Radius) - radii.Min(v => v.Radius):F3} mm");
        }
        if (pointsOut.Count < 6) throw new InvalidOperationException($"Only {pointsOut.Count} usable points.");

        var result = FitPoints(pointsOut, profile);
        log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"linear fit inner={result.InnerRadiusMm:F4} outer={result.OuterRadiusMm:F4} " +
            $"rms={result.RmsResidualMm:F4} mm"));
        return result;
    }

    private static double[] AngleOffsets(string mode, int angles, double sectorsPerTurn, int seed)
    {
        if (mode == "fixed") return Enumerable.Range(0, angles)
            .Select(k => k * sectorsPerTurn / angles).ToArray();
        var random = new Random(seed);
        if (mode == "random") return Enumerable.Range(0, angles)
            .Select(_ => random.NextDouble() * sectorsPerTurn)
            .OrderBy(value => value).ToArray();
        // Stratified: one jittered sample per angular bin. Keeps low-order harmonics
        // balanced while decorrelating a fixed per-bin bias from radius to radius.
        double half = 0.5 * sectorsPerTurn / angles;
        return Enumerable.Range(0, angles).Select(k =>
            k * sectorsPerTurn / angles + (random.NextDouble() * 2 - 1) * 0.5 * half).ToArray();
    }

    /// <summary>Refit an existing set of measured points (used by the CLI `fit` command and tests).</summary>
    public static CalibrationResult FitPoints(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        bool cubic = false, bool empiricalWeights = false, bool studentT = false)
    {
        if (points.Count < 6) throw new InvalidOperationException($"Only {points.Count} points.");
        uint total = profile.TotalSectors;
        List<CalibrationPoint> fitting = points.ToList();
        if (empiricalWeights) fitting = ApplyEmpiricalWeights(fitting);
        if (studentT) fitting = ApplyStudentT(fitting);
        var fit = RobustFit(fitting);
        double inner = Math.Sqrt(Math.Max(0, fit.A));
        double outer = Math.Sqrt(Math.Max(0, fit.A + fit.B * total));
        double pitchUm = fit.B * Math.PI / (profile.SectorBits * profile.BitMm) * 1000;
        bool suspect = fit.RmsMm > 0.15 || fit.Kept < 12 || fit.Kept < 0.75 * fit.Input;
        CubicPitchFit.Fit? cubicFit = cubic ? CubicPitchFit.FitPoints(points, profile) : null;
        double seInner = inner > 0 ? Math.Sqrt(Math.Max(0, fit.VarA)) / (2 * inner) : 0;
        double varOuter2 = fit.VarA + (double)total * total * fit.VarB + 2 * total * fit.CovAb;
        double seOuter = outer > 0 ? Math.Sqrt(Math.Max(0, varOuter2)) / (2 * outer) : 0;
        return new(inner, outer, pitchUm, fit.RmsMm, seInner, seOuter, fit.ReducedChi2,
            fit.UnweightedRms, suspect, fitting, cubicFit);
    }

    /// <summary>
    /// Student-t IRLS weights (nu=4). Keeps the timing weights but lets large residuals
    /// reduce their own influence; unlike binning, this does not estimate a weight from the
    /// same point it is applied to.
    /// </summary>
    private static List<CalibrationPoint> ApplyStudentT(List<CalibrationPoint> points)
    {
        var current = points.ToList();
        for (int iteration = 0; iteration < 6; iteration++)
        {
            var stats = WeightedFit(current);
            double[] residuals = current.Select(p =>
                p.RadiusMm - Math.Sqrt(Math.Max(0, stats.A + stats.B * p.Lba))).ToArray();
            double[] abs = residuals.Select(Math.Abs).OrderBy(v => v).ToArray();
            double scale = Math.Max(0.002, 1.4826 * abs[abs.Length / 2]);
            for (int i = 0; i < current.Count; i++)
            {
                double u = Math.Pow(residuals[i] / scale, 2);
                double robust = 5.0 / (4.0 + u);
                current[i] = current[i] with { Weight = points[i].Weight * robust };
            }
        }
        double mean = current.Average(p => p.Weight);
        if (mean > 0)
            for (int i = 0; i < current.Count; i++) current[i] = current[i] with { Weight = current[i].Weight / mean };
        return current;
    }

    /// <summary>
    /// Replace the timing-derived weights with empirical radial variances. The timing weights
    /// are deliberately conservative (chi2/dof is typically 0.4-0.8), so a zone with genuinely
    /// larger point scatter is under-weighted. Binning by radius and using a robust sigma makes
    /// the fit honest about that heteroscedasticity without discarding the zone.
    /// </summary>
    private static List<CalibrationPoint> ApplyEmpiricalWeights(List<CalibrationPoint> points)
    {
        var result = new List<CalibrationPoint>(points.Count);
        double[] edges = [24, 30, 36, 40, 44, 48, 52, 56, 60];
        foreach (var point in points)
        {
            // Leave the point itself out of its sigma estimate; otherwise a single point can
            // set its own weight and the refit collapses the weighted RMS to zero.
            double lowEdge = edges.LastOrDefault(edge => edge <= point.RadiusMm, edges[0]);
            double highEdge = edges.FirstOrDefault(edge => edge > point.RadiusMm, edges[^1]);
            var bucket = points.Where(other => other.Lba != point.Lba
                && other.RadiusMm >= lowEdge && other.RadiusMm < highEdge).ToList();
            double sigma;
            if (bucket.Count >= 4)
            {
                double median = bucket.Select(p => p.RadiusMm).OrderBy(v => v).ElementAt(bucket.Count / 2);
                sigma = 1.4826 * bucket.Select(p => Math.Abs(p.RadiusMm - median)).OrderBy(v => v).ElementAt(bucket.Count / 2);
            }
            else sigma = 0.010;
            sigma = Math.Max(0.002, sigma);
            result.Add(point with { Weight = 1.0 / (4 * point.RadiusMm * point.RadiusMm * sigma * sigma) });
        }
        double mean = result.Average(p => p.Weight);
        if (mean > 0)
            for (int i = 0; i < result.Count; i++) result[i] = result[i] with { Weight = result[i].Weight / mean };
        return result;
    }

    private static (double Phase, double Sigma, double Coherence, double PeriodMs)? Measure(
        ITimedReadDrive drive, uint first, uint second, int reps, double expectedThetaRad,
        CancellationToken cancel, double periodPriorMs = 0, double pointTimeoutSeconds = 0,
        bool allowPeriodRecovery = false)
    {
        var deadline = pointTimeoutSeconds > 0
            ? DateTime.UtcNow.AddSeconds(pointTimeoutSeconds) : DateTime.MaxValue;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (DateTime.UtcNow > deadline) return null;
            cancel.ThrowIfCancellationRequested();
            // Short blocks bound CLV drift; honour the requested total pair count exactly.
            int blockSize = Math.Min(12, Math.Max(4, reps));
            int blocks = (int)Math.Ceiling(reps / (double)blockSize);
            var phases = new List<double>();
            double lastPeriodNs = 0;
            int used = 0;
            for (int block = 0; block < blocks; block++)
            {
                if (DateTime.UtcNow > deadline) return null;
                int take = Math.Min(blockSize, reps - block * blockSize);
                if (take <= 0) break;
                var times = new List<double>(take);
                var diffs = new List<double>(take);
                for (int i = 0; i < take; i++)
                {
                    Thread.Sleep(Random.Shared.Next(0, 10));
                    if (!drive.TryRead(first, out double a, out _)) continue;
                    Thread.Sleep(Random.Shared.Next(0, 6));
                    if (!drive.TryRead(second, out double b, out _)) continue;
                    times.Add(a);
                    diffs.Add(b - a);
                }
                if (times.Count < take * 2 / 3) continue;
                var period = PhaseMath.EstimatePeriod(times, 2e6, 120e6,
                    periodPriorMs > 0 ? periodPriorMs * 1e6 : 0);
                if (period.Coherence < 0.90 || !double.IsFinite(period.PeriodNs)) continue;
                double chosenPeriod = ChoosePeriod(period.PeriodNs, period.Coherence,
                    times, diffs, expectedThetaRad, allowRecovery: allowPeriodRecovery, log: null,
                    lba: first, spacing: second - first, expectedPeriodMs: periodPriorMs);
                if (!double.IsFinite(chosenPeriod)) continue;
                var blockPhases = diffs.Select(d => PhaseMath.PhaseDeg(d, chosenPeriod)).ToList();
                var blockStats = PhaseMath.Stats(blockPhases);
                if (blockStats.Coherence < 0.90) continue;
                // Guard against a residual period alias: the measured angle must agree with the
                // angle implied by the nominal radius and the 32/64-sector spacing.
                double expectedDeg = expectedThetaRad * 180 / Math.PI;
                double deviation = Math.Abs(blockStats.MeanDeg - expectedDeg);
                deviation = Math.Min(deviation, 360 - deviation);
                if (deviation > 35) continue;
                phases.AddRange(blockPhases);
                lastPeriodNs = chosenPeriod;
                used++;
            }
            if (used == 0 || phases.Count < reps / 2) continue;
            var stats = PhaseMath.StatsTrimmed(phases);
            if (stats.Coherence < 0.95) continue;
            return (stats.MeanDeg, stats.SigmaDeg, stats.Coherence, lastPeriodNs / 1e6);
        }
        return null;
    }

    /// <summary>
    /// Resolve the P vs 2P ambiguity of the periodogram. With samples at exact multiples both
    /// fold equally; the completion-time difference encodes theta (dt/T = theta/2*pi mod 1),
    /// so the candidate whose diff phases best match the nominal theta wins.
    /// </summary>
    public static double ChoosePeriod(double periodNs, double coherence,
        IReadOnlyList<double> times, IReadOnlyList<double> diffs, double expectedThetaRad,
        bool allowRecovery = false, Action<string>? log = null,
        uint lba = 0, uint spacing = 0, double expectedPeriodMs = 0)
    {
        if (expectedThetaRad <= 1e-6 || diffs.Count < 6) return double.NaN;
        double target = expectedThetaRad / (2 * Math.PI);
        double bestNormalDistance = double.MaxValue;
        double bestNormal = double.NaN;
        double bestRecoveryDistance = double.MaxValue;
        double bestRecovery = double.NaN;
        double bestRecoveryCoherence = 0;
        double shortestCoherent = double.MaxValue;
        var candidatePeriods = new List<double>();
        var candidateCoherence = new List<double>();
        var candidateDistance = new List<double>();
        var candidateRecovery = new List<bool>();
        for (int multiple = 1; multiple <= 8; multiple++)
        {
            foreach (double candidate in new[] { periodNs * multiple, periodNs / multiple })
            {
                if (candidate is < 2e6 or > 120e6) continue;
                double candidateCoherenceValue = PhaseMath.Coherence(times, candidate);
                if (candidateCoherenceValue < 0.5) continue;
                shortestCoherent = Math.Min(shortestCoherent, candidate);
                double re = 0, im = 0;
                foreach (double diff in diffs)
                {
                    double frac = diff / candidate;
                    frac -= Math.Floor(frac);
                    re += Math.Cos(2 * Math.PI * frac);
                    im += Math.Sin(2 * Math.PI * frac);
                }
                if (Math.Sqrt(re * re + im * im) / diffs.Count < 0.5) continue;
                double meanFraction = Math.Atan2(im, re) / (2 * Math.PI);
                if (meanFraction < 0) meanFraction += 1;
                double distance = Math.Abs(meanFraction - target);
                distance = Math.Min(distance, 1 - distance);
                bool recovery = candidate > 2 * periodNs;
                candidatePeriods.Add(candidate);
                candidateCoherence.Add(candidateCoherenceValue);
                candidateDistance.Add(distance);
                candidateRecovery.Add(recovery);
                if (!recovery && distance <= 0.02)
                {
                    // Among normal candidates prefer the smallest phase distance; on a tie
                    // prefer the shorter period, because a narrow pulse can also fold at 2P.
                    if (distance < bestNormalDistance - 1e-12 ||
                        (Math.Abs(distance - bestNormalDistance) <= 1e-12 && candidate < bestNormal))
                    {
                        bestNormalDistance = distance;
                        bestNormal = candidate;
                    }
                }
                else if (allowRecovery && recovery && distance <= 0.01 && candidateCoherenceValue > bestRecoveryCoherence)
                {
                    bestRecoveryDistance = distance;
                    bestRecovery = candidate;
                    bestRecoveryCoherence = candidateCoherenceValue;
                }
            }
        }
        int selectedIndex = double.IsFinite(bestNormal) ? candidatePeriods.IndexOf(bestNormal) : -1;
        string outcome = selectedIndex >= 0 ? "normal" : (double.IsFinite(bestRecovery) ? "recovery" : "rejected");
        if (double.IsFinite(bestRecovery) && selectedIndex < 0) selectedIndex = candidatePeriods.IndexOf(bestRecovery);
        PeriodAudits.Enqueue(new PeriodAudit(lba, spacing, periodNs / 1e6, expectedThetaRad * 180 / Math.PI,
            allowRecovery, candidatePeriods.ToArray(), candidateCoherence.ToArray(), candidateDistance.ToArray(),
            candidateRecovery.ToArray(), selectedIndex, outcome));
        double chosen = double.IsFinite(bestNormal) ? bestNormal : bestRecovery;
        if (expectedPeriodMs > 0 && double.IsFinite(chosen)
            && Math.Abs(chosen / (expectedPeriodMs * 1e6) - 1) > 0.20)
        {
            log?.Invoke($"period independent check rejected {chosen / 1e6:F4} vs expected {expectedPeriodMs:F4} ms");
            chosen = double.NaN;
        }
        if (double.IsFinite(bestNormal)) return chosen;
        if (double.IsFinite(bestRecovery))
        {
            log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"period recovery {bestRecovery / 1e6:F4} ms (base {periodNs / 1e6:F4}, distance {bestRecoveryDistance:F4} cycle)"));
            return chosen;
        }
        log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"period alias rejected (base {periodNs / 1e6:F4} ms, shortest coherent {shortestCoherent / 1e6:F4})"));
        return chosen;
    }

    private sealed record FitStats(double A, double B, double RmsMm, double[] Residuals,
        double Weight, int Kept, int Input, double VarA, double VarB, double CovAb,
        double UnweightedRms, double ReducedChi2);

    private static FitStats RobustFit(List<CalibrationPoint> points)
    {
        int input = points.Count;
        var current = points.OrderBy(p => p.Lba).ToList();
        var slopes = new List<double>();
        for (int i = 0; i < current.Count; i++)
            for (int j = i + 1; j < current.Count; j++)
            {
                double dx = current[j].Lba - current[i].Lba;
                if (dx == 0) continue;
                slopes.Add((current[j].RadiusMm * current[j].RadiusMm
                    - current[i].RadiusMm * current[i].RadiusMm) / dx);
            }
        double seedB = slopes.Count > 0 ? Median(slopes) : 2.3e-4;
        double seedA = Median(current.Select(p => p.RadiusMm * p.RadiusMm - seedB * p.Lba).ToList());
        var trimmed = current.Where(p => Math.Abs(p.RadiusMm
            - Math.Sqrt(Math.Max(0, seedA + seedB * p.Lba))) < 0.6).ToList();
        if (trimmed.Count >= 9) current = trimmed;

        for (int pass = 0; pass < 5; pass++)
        {
            var fit = WeightedFit(current);
            double a = fit.A, b = fit.B, rms = fit.RmsMm;
            var residuals = fit.Residuals;
            // The cut needs enough samples to estimate sigma.
            if (current.Count < 12) return fit with { Kept = current.Count, Input = input };
            // Cap the cut: with several real outliers the rms itself is inflated, and
            // max(0.2, 3*rms) would then retain them.
            double limit = Math.Min(Math.Max(0.18, 3 * rms), 0.30);
            var kept = current.Where((_, i) => Math.Abs(residuals[i]) <= limit).ToList();
            if (kept.Count < 9 || kept.Count == current.Count)
                return fit with { Kept = current.Count, Input = input };
            current = kept;
        }
        return WeightedFit(current) with { Kept = current.Count, Input = input };
    }

    private static FitStats WeightedFit(List<CalibrationPoint> points)
    {
        double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
        foreach (var point in points)
        {
            double x = point.Lba, y = point.RadiusMm * point.RadiusMm;
            sw += point.Weight;
            sx += point.Weight * x;
            sy += point.Weight * y;
            sxx += point.Weight * x * x;
            sxy += point.Weight * x * y;
        }
        double det = sw * sxx - sx * sx;
        double b = (sxy - sx * sy / sw) / (sxx - sx * sx / sw);
        double a = (sy - b * sx) / sw;
        var residuals = points.Select(p => p.RadiusMm - Math.Sqrt(Math.Max(0, a + b * p.Lba))).ToArray();
        // point.Weight is w_y for the r^2 regression; radius residuals need w_r = 4r^2*w_y.
        double swr = 0, sum = 0, chi2 = 0, sumResidual2 = 0;
        for (int i = 0; i < points.Count; i++)
        {
            double predicted = Math.Sqrt(Math.Max(0, a + b * points[i].Lba));
            double wr = 4 * predicted * predicted * points[i].Weight;
            double y = points[i].RadiusMm * points[i].RadiusMm;
            swr += wr;
            sum += wr * residuals[i] * residuals[i];
            chi2 += points[i].Weight * Math.Pow(y - (a + b * points[i].Lba), 2);
            sumResidual2 += residuals[i] * residuals[i];
        }
        double rms = Math.Sqrt(sum / swr);
        int dof = points.Count - 2;
        double meanWeight = sw / points.Count;
        double sigma2 = dof > 0 ? chi2 / dof : 1.0;
        // Covariance of (a,b) for relative weights: sigma2 * inv(X'WX). Overall weight scale cancels.
        double varA = sigma2 * sxx / det;
        double varB = sigma2 * sw / det;
        double covAb = -sigma2 * sx / det;
        double reducedChi2 = dof > 0 && meanWeight > 0 ? chi2 / dof / meanWeight : 0;
        double unweighted = points.Count > 0 ? Math.Sqrt(sumResidual2 / points.Count) : 0;
        return new FitStats(a, b, rms, residuals, sw, points.Count, points.Count,
            varA, varB, covAb, unweighted, reducedChi2);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }

    private static uint Align(uint lba, uint alignment)
        => (lba + alignment - 1) / alignment * alignment;
}
