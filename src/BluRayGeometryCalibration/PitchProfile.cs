using System.Globalization;

namespace BluRayGeometryCalibration;

/// <summary>
/// Penalised piecewise-linear pitch profile. Instead of three global cubic coefficients it fits
/// r^2(n) with a small linear spline and a roughness penalty, then reports p(r) with a standard
/// error band. This is the honest replacement for the unidentifiable cubic model: it can detect
/// steps/curvature at the percent level without claiming 1e-5 coefficients.
/// </summary>
public static class PitchProfile
{
    public sealed record Point(double RadiusMm, double PitchUm, double StdErrUm);
    public sealed record Fit(double Lambda, double RmsMm, double LinearRmsMm, IReadOnlyList<Point> Profile);

    public static Fit Run(IReadOnlyList<CalibrationPoint> points, DiscProfile profile, int knots = 6, bool monotone = false)
    {
        if (monotone) return RunMonotone(points, profile, segments: Math.Max(4, knots));
        if (points.Count < knots + 4) throw new InvalidOperationException("Too few points for a pitch profile.");
        var ordered = points.OrderBy(p => p.Lba).ToList();
        uint min = ordered[0].Lba, max = ordered[^1].Lba;
        double span = Math.Max(1, max - min);
        int k = Math.Min(knots, ordered.Count / 4);
        k = Math.Max(2, k);
        var knotX = Enumerable.Range(1, k).Select(i => i / (double)(k + 1)).ToArray();
        int columns = 2 + k;
        var x = ordered.Select(p => (p.Lba - min) / span).ToArray();
        var y = ordered.Select(p => p.RadiusMm * p.RadiusMm).ToArray();
        var w = ordered.Select(p => p.Weight).ToArray();
        var design = new double[ordered.Count, columns];
        for (int i = 0; i < ordered.Count; i++)
        {
            design[i, 0] = 1;
            design[i, 1] = x[i];
            for (int j = 0; j < k; j++) design[i, 2 + j] = Math.Max(0, x[i] - knotX[j]);
        }
        var penalty = new double[columns, columns];
        for (int j = 2; j < columns; j++) penalty[j, j] = 1;

        var lambdas = new[] { 0.0, 1e-4, 1e-3, 1e-2, 0.1, 1 };
        var fits = new List<(double Lambda, double[] Beta, double Rss, double Trace, double[,] Inv)>();
        foreach (double lambda in lambdas)
        {
            var normal = new double[columns, columns];
            var rhs = new double[columns];
            for (int i = 0; i < ordered.Count; i++)
                for (int r = 0; r < columns; r++)
                {
                    rhs[r] += w[i] * design[i, r] * y[i];
                    for (int c = 0; c < columns; c++)
                        normal[r, c] += w[i] * design[i, r] * design[i, c];
                }
            for (int r = 2; r < columns; r++) normal[r, r] += lambda * penalty[r, r];
            var inverse = Invert(normal);
            var beta = Multiply(inverse, rhs);
            double rss = 0, trace = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                double predicted = 0;
                for (int c = 0; c < columns; c++) predicted += design[i, c] * beta[c];
                rss += w[i] * (y[i] - predicted) * (y[i] - predicted);
                double h = 0;
                for (int r = 0; r < columns; r++)
                    for (int c = 0; c < columns; c++)
                        h += design[i, r] * inverse[r, c] * design[i, c];
                trace += w[i] * h;
            }
            if (Environment.GetEnvironmentVariable("PITCH_DEBUG") == "1")
                Console.WriteLine($"lambda={lambda} rss={rss:F6} trace={trace:F2} beta0={beta[0]:F3} beta1={beta[1]:E3}");
            fits.Add((lambda, beta, rss, trace, inverse));
        }
        var best = fits
            .Select(f => (f, Gcv: Gcv(f.Rss, f.Trace, ordered.Count)))
            .OrderBy(v => v.Gcv)
            .First().f;
        var covariance = Covariance(best.Inv, best.Rss, ordered.Count, columns, w);
        var profilePoints = new List<Point>();
        int steps = 24;
        for (int i = 0; i < steps; i++)
        {
            double xi = i / (double)(steps - 1);
            int lba = (int)(min + xi * span);
            double derivative = best.Beta[1];
            for (int j = 0; j < k; j++) if (xi > knotX[j]) derivative += best.Beta[2 + j];
            double pitchMm = Math.PI / (profile.SectorBits * profile.BitMm) * derivative / span;
            double variance = 0;
            var gradient = new double[columns];
            gradient[1] = 1 / span;
            for (int j = 0; j < k; j++) if (xi > knotX[j]) gradient[2 + j] = 1 / span;
            for (int r = 0; r < columns; r++)
                for (int c = 0; c < columns; c++)
                    variance += gradient[r] * covariance[r, c] * gradient[c];
            double radius = Math.Sqrt(Math.Max(0, best.Beta[0] + best.Beta[1] * xi
                + Enumerable.Range(0, k).Sum(j => best.Beta[2 + j] * Math.Max(0, xi - knotX[j]))));
            profilePoints.Add(new Point(radius, pitchMm * 1000, Math.Sqrt(Math.Max(0, variance)) * 1000));
        }
        double meanRadius = ordered.Average(p => p.RadiusMm);
        double rms = Math.Sqrt(best.Rss / w.Sum()) / (2 * meanRadius);
        var linear = SlopeCalibration.FitPoints(ordered, profile);
        return new Fit(best.Lambda, rms, linear.RmsResidualMm, profilePoints);
    }

    private static double Gcv(double rss, double trace, int n)
    {
        double denominator = 1 - trace / n;
        return denominator <= 0 ? double.PositiveInfinity : rss / n / (denominator * denominator);
    }

    private static double[,] Covariance(double[,] inverse, double rss, int n, int columns, double[] w)
    {
        int dof = Math.Max(1, n - columns);
        double mean = w.Average();
        double sigma2 = rss / dof / Math.Max(1e-12, mean);
        var result = new double[columns, columns];
        for (int r = 0; r < columns; r++)
            for (int c = 0; c < columns; c++)
                result[r, c] = sigma2 * inverse[r, c];
        return result;
    }


    /// <summary>
    /// Shape-constrained fit: r^2(x) is modelled as a + sum_m s_m*ramp_m(x) with s_m >= 0,
    /// so the radius is monotone by construction. A small roughness penalty keeps the slope
    /// profile smooth; the fit uses projected gradient descent and reports the active-set
    /// covariance for the pitch band.
    /// </summary>
    private static Fit RunMonotone(IReadOnlyList<CalibrationPoint> points, DiscProfile profile, int segments)
    {
        var ordered = points.OrderBy(p => p.Lba).ToList();
        uint min = ordered[0].Lba, max = ordered[^1].Lba;
        double span = Math.Max(1, max - min);
        var x = ordered.Select(p => (p.Lba - min) / span).ToArray();
        var y = ordered.Select(p => p.RadiusMm * p.RadiusMm).ToArray();
        var w = ordered.Select(p => p.Weight).ToArray();
        int n = ordered.Count;
        int m = Math.Clamp(segments, 4, 16);
        double width = 1.0 / m;
        var design = new double[n, m + 1];
        for (int i = 0; i < n; i++)
        {
            design[i, 0] = 1;
            for (int j = 0; j < m; j++)
                design[i, j + 1] = Math.Clamp(x[i] - j * width, 0, width);
        }
        var beta = new double[m + 1];
        beta[0] = w.Zip(y, (a, b) => a * b).Sum() / w.Sum();
        double globalSlope = (y[^1] - y[0]) / Math.Max(1e-9, x[^1] - x[0]);
        for (int j = 0; j < m; j++) beta[j + 1] = Math.Max(0, globalSlope * width);
        double lambda = 1e-2 * w.Sum();
        double maxCurvature = 0;
        for (int j = 0; j <= m; j++) maxCurvature = Math.Max(maxCurvature, w.Sum());
        double step = 1.0 / (2 * maxCurvature);
        for (int iteration = 0; iteration < 4000; iteration++)
        {
            var grad = new double[m + 1];
            for (int i = 0; i < n; i++)
            {
                double predicted = 0;
                for (int j = 0; j <= m; j++) predicted += design[i, j] * beta[j];
                double residual = predicted - y[i];
                for (int j = 0; j <= m; j++) grad[j] += 2 * w[i] * residual * design[i, j];
            }
            for (int j = 1; j <= m; j++)
            {
                double neighbour = 2 * beta[j] - (j > 1 ? beta[j - 1] : beta[j]) - (j < m ? beta[j + 1] : beta[j]);
                grad[j] += 2 * lambda * neighbour;
            }
            beta[0] -= step * grad[0];
            for (int j = 1; j <= m; j++) beta[j] = Math.Max(0, beta[j] - step * grad[j]);
        }
        var residualRadius = new double[n];
        double rss = 0, sw = w.Sum();
        for (int i = 0; i < n; i++)
        {
            double predicted = 0;
            for (int j = 0; j <= m; j++) predicted += design[i, j] * beta[j];
            residualRadius[i] = ordered[i].RadiusMm - Math.Sqrt(Math.Max(0, predicted));
            rss += w[i] * residualRadius[i] * residualRadius[i];
        }
        double rms = Math.Sqrt(rss / sw);
        var linear = SlopeCalibration.FitPoints(ordered, profile);
        // Active-set covariance: only non-zero slope segments are free parameters.
        var active = new List<int> { 0 };
        for (int j = 1; j <= m; j++) if (beta[j] > 1e-12) active.Add(j);
        int p = active.Count;
        var normal = new double[p, p];
        for (int i = 0; i < n; i++)
            for (int a = 0; a < p; a++)
                for (int b = 0; b < p; b++)
                    normal[a, b] += w[i] * design[i, active[a]] * design[i, active[b]];
        var inverse = Invert(normal);
        double dof = Math.Max(1, n - p);
        double meanW = sw / n;
        double sigma2 = rss / dof / Math.Max(1e-12, meanW);
        var covariance = new double[p, p];
        for (int a = 0; a < p; a++)
            for (int b = 0; b < p; b++)
                covariance[a, b] = sigma2 * inverse[a, b];
        var profilePoints = new List<Point>(24);
        for (int i = 0; i < 24; i++)
        {
            double xi = i / 23.0;
            double predicted = 0;
            for (int j = 0; j <= m; j++) predicted += designAt(xi, j, width) * beta[j];
            int segment = Math.Min(m - 1, (int)(xi / width));
            double derivative = beta[segment + 1];
            double pitchMm = Math.PI / (profile.SectorBits * profile.BitMm) * derivative / span;
            int activeIndex = active.IndexOf(segment + 1);
            double variance = activeIndex >= 0 ? covariance[activeIndex, activeIndex] : 0;
            double se = Math.Sqrt(Math.Max(0, variance)) / span * Math.PI / (profile.SectorBits * profile.BitMm) * 1000;
            profilePoints.Add(new Point(Math.Sqrt(Math.Max(0, predicted)), pitchMm * 1000, se));
        }
        return new Fit(lambda, rms, linear.RmsResidualMm, profilePoints);
    }

    private static double designAt(double x, int column, double width)
        => column == 0 ? 1 : Math.Clamp(x - (column - 1) * width, 0, width);

    private static double[,] Invert(double[,] matrix)

    {
        int n = matrix.GetLength(0);
        var a = new double[n, 2 * n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++) a[i, j] = matrix[i, j];
            a[i, n + i] = 1;
        }
        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < n; row++)
                if (Math.Abs(a[row, col]) > Math.Abs(a[pivot, col])) pivot = row;
            for (int j = 0; j < 2 * n; j++) (a[col, j], a[pivot, j]) = (a[pivot, j], a[col, j]);
            double diagonal = a[col, col];
            if (Math.Abs(diagonal) < 1e-15) continue;
            for (int j = 0; j < 2 * n; j++) a[col, j] /= diagonal;
            for (int row = 0; row < n; row++)
            {
                if (row == col) continue;
                double factor = a[row, col];
                if (factor == 0) continue;
                for (int j = 0; j < 2 * n; j++) a[row, j] -= factor * a[col, j];
            }
        }
        var inverse = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) inverse[i, j] = a[i, n + j];
        return inverse;
    }

    private static double[] Multiply(double[,] matrix, double[] vector)
    {
        int n = matrix.GetLength(0);
        var result = new double[n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) result[i] += matrix[i, j] * vector[j];
        return result;
    }
}
