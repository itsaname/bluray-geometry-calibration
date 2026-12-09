using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>
/// Maps the drive's speed zones from fixed-LBA period probes. ZCLV drives switch linear
/// velocity at a few radii (36 mm and 48 mm are common for 4x/6x/8x), so a period that looks
/// like a random "state" is usually a zone boundary. The map lets calibration and band scans
/// use explicit states and avoid treating a boundary crossing as a measurement outlier.
/// </summary>
public static class SpeedZones
{
    public readonly record struct Sample(double RadiusMm, double PeriodMs, double Coherence);

    public sealed record Zone(double StartMm, double EndMm, double PeriodMs, int Samples);

    public sealed record Map(
        IReadOnlyList<Sample> Samples,
        IReadOnlyList<Zone> Zones,
        IReadOnlyList<double> Boundaries,
        IReadOnlyList<double> StatesMs,
        double SlopeMsPerMm = 0,
        double InterceptMs = 0);

    public static Map Detect(IReadOnlyList<Sample> samples)
    {
        var valid = samples.Where(s => double.IsFinite(s.PeriodMs) && s.PeriodMs > 0)
            .OrderBy(s => s.RadiusMm).ToList();
        if (valid.Count == 0) return new([], [], [], []);

        // The period estimator can lock onto a 1/2, 1/3 ... subharmonic. Find the expected
        // CLV slope from the aliases themselves, then restore each sample by the integer
        // multiplier that lands closest to that slope. This is a diagnostic-only correction;
        // calibration still measures every point independently.
        double[] ratios = valid.Select(s => s.PeriodMs / s.RadiusMm)
            .Where(value => value is > 0.4 and < 0.9).ToArray();
        double expectedSlope = ratios.Length > 0 ? Median(ratios) : 0.63;
        var corrected = new List<Sample>(valid.Count);
        foreach (Sample sample in valid)
        {
            double period = sample.PeriodMs;
            if (expectedSlope > 0)
            {
                double expected = expectedSlope * sample.RadiusMm;
                for (int multiplier = 2; multiplier <= 8; multiplier++)
                {
                    double candidate = sample.PeriodMs * multiplier;
                    if (Math.Abs(candidate - expected) / expected < 0.04)
                    {
                        period = candidate;
                        break;
                    }
                }
            }
            corrected.Add(sample with { PeriodMs = period });
        }

        // Fit T(r) = a*r + b for a constant-linear-velocity drive. If the residual stays
        // small, the drive has one effective CLV zone and no boundary should be invented.
        double meanR = corrected.Average(s => s.RadiusMm);
        double meanT = corrected.Average(s => s.PeriodMs);
        double cov = corrected.Sum(s => (s.RadiusMm - meanR) * (s.PeriodMs - meanT));
        double var = corrected.Sum(s => Math.Pow(s.RadiusMm - meanR, 2));
        double slope = var > 0 ? cov / var : 0;
        double intercept = meanT - slope * meanR;
        double residual = corrected.Max(s => Math.Abs(s.PeriodMs - (slope * s.RadiusMm + intercept)));
        if (residual / Math.Max(1e-9, meanT) < 0.03)
            return new(corrected, [new Zone(corrected[0].RadiusMm, corrected[^1].RadiusMm, meanT, corrected.Count)], [], [],
                slope, intercept);

        // Otherwise split at residual discontinuities above 3 % of the median period.
        var zones = new List<Zone>();
        var current = new List<Sample> { corrected[0] };
        for (int i = 1; i < corrected.Count; i++)
        {
            double predicted = slope * corrected[i].RadiusMm + intercept;
            double previous = slope * current[^1].RadiusMm + intercept;
            if (Math.Abs(corrected[i].PeriodMs - predicted) / meanT > 0.03
                && Math.Abs(corrected[i].PeriodMs - previous) / meanT > 0.03)
            {
                zones.Add(MakeZone(current));
                current = [corrected[i]];
            }
            else current.Add(corrected[i]);
        }
        zones.Add(MakeZone(current));

        var boundaries = new List<double>();
        for (int i = 1; i < zones.Count; i++)
            boundaries.Add((zones[i - 1].EndMm + zones[i].StartMm) / 2);
        var states = zones.Select(z => z.PeriodMs).Distinct().ToList();
        return new(corrected, zones, boundaries, states, slope, intercept);
    }

    private static Zone MakeZone(IReadOnlyList<Sample> samples)
        => new(samples.Min(s => s.RadiusMm), samples.Max(s => s.RadiusMm),
            Median(samples.Select(s => s.PeriodMs)), samples.Count);

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
    }

    public static uint RadiusToLba(double radiusMm)
    {
        // r^2 = 24^2 + pitch * arc / pi, arc = lba * 2.23997 mm.
        const double pitch = 0.00032, sectorMm = 2.23997;
        double arc = Math.PI * (radiusMm * radiusMm - 24.0 * 24.0) / pitch;
        return (uint)Math.Max(0, Math.Round(arc / sectorMm));
    }

    public static string Describe(Map map)
    {
        var text = new System.Text.StringBuilder();
        foreach (Zone zone in map.Zones)
            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"zone {zone.StartMm:F2}-{zone.EndMm:F2} mm: {zone.PeriodMs:F4} ms ({zone.Samples} probes)"));
        foreach (double boundary in map.Boundaries)
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"boundary: {boundary:F2} mm"));
        return text.ToString();
    }
}
