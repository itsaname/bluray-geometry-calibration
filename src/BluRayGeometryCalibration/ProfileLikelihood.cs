namespace BluRayGeometryCalibration;

/// <summary>
/// Profile likelihood for the cubic coefficient c1. For each fixed c1 the remaining four
/// parameters (inner, outer, c2, c3) are re-optimised with a bounded Nelder-Mead simplex;
/// the resulting RSS profile gives a likelihood interval that includes the weak-identification
/// spread instead of the local covariance SE.
/// </summary>
public static class ProfileLikelihood
{
    public readonly record struct Point(double C1, double RmsMm, double DeltaChiSquare);
    public sealed record Result(double BestC1, double Low, double High, IReadOnlyList<Point> Profile);

    public static Result Run(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        int grid = 21, double limit = 1e-3)
    {
        var initial = CubicPitchFit.FitPoints(points, profile, limit);
        double trackLength = profile.TotalSectors * profile.SectorBits * profile.BitMm;
        double bestRss = double.PositiveInfinity;
        double bestC1 = initial.Linear;
        var profilePoints = new List<Point>(grid);
        for (int i = 0; i < grid; i++)
        {
            double c1 = grid == 1 ? initial.Linear : -limit + 2 * limit * i / (grid - 1);
            var start = new[] { initial.InnerMm, initial.OuterMm, initial.Quadratic, initial.Cubic };
            var optimized = Minimize(points, profile, trackLength, c1, start, limit);
            double rss = optimized.Rss;
            if (rss < bestRss) { bestRss = rss; bestC1 = c1; }
            profilePoints.Add(new Point(c1, Math.Sqrt(rss / points.Count), rss));
        }
        double sigma2 = bestRss / Math.Max(1, points.Count - 5);
        var converted = profilePoints.Select(p => new Point(p.C1, p.RmsMm, (p.RmsMm * p.RmsMm * points.Count - bestRss) / Math.Max(1e-18, sigma2))).ToList();
        double low = double.NaN, high = double.NaN;
        foreach (var p in converted)
        {
            if (p.DeltaChiSquare > 1.0) continue;
            if (double.IsNaN(low) || p.C1 < low) low = p.C1;
            if (double.IsNaN(high) || p.C1 > high) high = p.C1;
        }
        return new Result(bestC1, low, high, converted);
    }

    private readonly record struct SimplexResult(double Rss, double[] Parameters);

    private static SimplexResult Minimize(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        double trackLength, double c1, double[] start, double limit)
    {
        double[] lo = { 12, start[0] + 5, -limit, -limit };
        double[] hi = { 45, 70, limit, limit };
        double Objective(double[] v)
        {
            if (v[0] < lo[0] || v[0] > hi[0] || v[1] < v[0] + 5 || v[1] > hi[1]
                || v[2] < -limit || v[2] > limit || v[3] < -limit || v[3] > limit) return 1e9;
            try
            {
                var geometry = SpiralGeometry.Create(v[0], v[1], trackLength, c1, v[2], v[3]);
                double rss = 0;
                foreach (var point in points)
                {
                    double arc = Math.Clamp(point.Lba * trackLength / profile.TotalSectors, 0, trackLength);
                    double residual = geometry.RadiusAtArcLength(arc) - point.RadiusMm;
                    rss += residual * residual;
                }
                return rss;
            }
            catch (ArgumentOutOfRangeException) { return 1e9; }
        }

        int n = 4;
        var simplex = new double[n + 1][];
        simplex[0] = (double[])start.Clone();
        for (int i = 0; i < n; i++)
        {
            simplex[i + 1] = (double[])start.Clone();
            double step = i == 0 || i == 1 ? 1e-3 : 1e-5;
            simplex[i + 1][i] += step;
        }
        var values = simplex.Select(Objective).ToArray();
        for (int iteration = 0; iteration < 350; iteration++)
        {
            var order = Enumerable.Range(0, n + 1).OrderBy(i => values[i]).ToArray();
            simplex = order.Select(i => simplex[i]).ToArray();
            values = order.Select(i => values[i]).ToArray();
            var centroid = new double[n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++) centroid[j] += simplex[i][j];
                centroid[j] /= n;
            }
            var reflected = Move(centroid, simplex[n], 1.0);
            double reflectedValue = Objective(reflected);
            if (reflectedValue < values[0])
            {
                var expanded = Move(centroid, simplex[n], 2.0);
                double expandedValue = Objective(expanded);
                if (expandedValue < reflectedValue)
                {
                    simplex[n] = expanded; values[n] = expandedValue;
                }
                else
                {
                    simplex[n] = reflected; values[n] = reflectedValue;
                }
            }
            else if (reflectedValue < values[n - 1])
            {
                simplex[n] = reflected; values[n] = reflectedValue;
            }
            else
            {
                var contracted = Move(centroid, simplex[n], 0.5);
                double contractedValue = Objective(contracted);
                if (contractedValue < values[n])
                {
                    simplex[n] = contracted; values[n] = contractedValue;
                }
                else
                {
                    for (int i = 1; i <= n; i++)
                    {
                        for (int j = 0; j < n; j++)
                            simplex[i][j] = simplex[0][j] + 0.5 * (simplex[i][j] - simplex[0][j]);
                        values[i] = Objective(simplex[i]);
                    }
                }
            }
        }
        int best = 0;
        for (int i = 1; i <= n; i++) if (values[i] < values[best]) best = i;
        return new SimplexResult(values[best], simplex[best]);
    }

    private static double[] Move(double[] centroid, double[] worst, double factor)
    {
        var result = new double[centroid.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = centroid[i] + factor * (centroid[i] - worst[i]);
        return result;
    }
}
