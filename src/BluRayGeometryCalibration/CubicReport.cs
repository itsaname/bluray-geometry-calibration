namespace BluRayGeometryCalibration;

/// <summary>
/// Timing-only cubic report. The three coefficients are measurable only as a bounded,
/// ill-conditioned estimate: with ~0.02 mm point noise the usable precision is ~1e-3, not the
/// 1e-5 of a photo calibration. The report therefore carries the bootstrap and profile
/// intervals, clamp hits, a condition number and an explicit `identified` flag alongside the
/// point estimate.
/// </summary>
public static class CubicReport
{
    public readonly record struct Interval(double Low, double Median, double High);
    public sealed record Result(
        double C1, double C2, double C3, double RmsMm,
        Interval BootstrapC1, Interval BootstrapC2, Interval BootstrapC3,
        Interval ProfileC1,
        bool ClampHit, double ConditionNumber, bool Identified, bool DiagnosticOnly,
        string PrecisionClass);

    public static Result Run(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        int bootstrapReps = 200)
    {
        var fit = CubicPitchFit.FitPoints(points, profile);
        var bootstrap = BootstrapCI.Run(points, profile, bootstrapReps);
        var profileC1 = ProfileLikelihood.Run(points, profile, grid: 11);
        bool clampHit = Math.Abs(fit.Linear) >= 0.9995e-3
            || Math.Abs(fit.Quadratic) >= 0.9995e-3
            || Math.Abs(fit.Cubic) >= 0.9995e-3;
        double condition = ConditionNumber(points, profile, fit);
        bool identified = !clampHit
            && condition < 1e4
            && !double.IsNaN(profileC1.Low) && !double.IsNaN(profileC1.High)
            && profileC1.High - profileC1.Low < 1e-3;
        Interval Boot(double median, double low, double high) => new(low, median, high);
        return new Result(fit.Linear, fit.Quadratic, fit.Cubic, fit.RmsMm,
            Boot(bootstrap.C1?.Median ?? double.NaN, bootstrap.C1?.Low ?? double.NaN, bootstrap.C1?.High ?? double.NaN),
            Boot(bootstrap.C2?.Median ?? double.NaN, bootstrap.C2?.Low ?? double.NaN, bootstrap.C2?.High ?? double.NaN),
            Boot(bootstrap.C3?.Median ?? double.NaN, bootstrap.C3?.Low ?? double.NaN, bootstrap.C3?.High ?? double.NaN),
            new Interval(profileC1.Low, profileC1.BestC1, profileC1.High),
            clampHit, condition, identified, true, "~1e-3");
    }

    private static double ConditionNumber(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        CubicPitchFit.Fit fit)
    {
        double trackLength = profile.TotalSectors * profile.SectorBits * profile.BitMm;
        int n = points.Count;
        var jacobian = new double[n, 5];
        var baseline = Residuals(points, profile, trackLength, fit.InnerMm, fit.OuterMm, fit.Linear, fit.Quadratic, fit.Cubic);
        for (int j = 0; j < 5; j++)
        {
            double step = j < 2 ? 1e-4 : 1e-7;
            double[] shifted;
            try
            {
                shifted = Residuals(points, profile, trackLength,
                    fit.InnerMm + (j == 0 ? step : 0),
                    fit.OuterMm + (j == 1 ? step : 0),
                    fit.Linear + (j == 2 ? step : 0),
                    fit.Quadratic + (j == 3 ? step : 0),
                    fit.Cubic + (j == 4 ? step : 0));
            }
            catch (ArgumentOutOfRangeException) { return double.PositiveInfinity; }
            for (int i = 0; i < n; i++) jacobian[i, j] = (shifted[i] - baseline[i]) / step;
        }
        var normal = new double[5, 5];
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
            {
                double sum = 0;
                for (int i = 0; i < n; i++) sum += jacobian[i, a] * jacobian[i, b];
                normal[a, b] = sum;
            }
        var eigenvalues = SymmetricEigenvalues(normal);
        double min = eigenvalues.Where(v => v > 1e-18).DefaultIfEmpty(1e-18).Min();
        double max = eigenvalues.Max();
        return Math.Sqrt(max / Math.Max(1e-18, min));
    }

    private static double[] Residuals(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        double trackLength, double inner, double outer, double c1, double c2, double c3)
    {
        var geometry = SpiralGeometry.Create(inner, outer, trackLength, c1, c2, c3);
        var result = new double[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            double arc = Math.Clamp(points[i].Lba * trackLength / profile.TotalSectors, 0, trackLength);
            result[i] = geometry.RadiusAtArcLength(arc) - points[i].RadiusMm;
        }
        return result;
    }

    private static double[] SymmetricEigenvalues(double[,] matrix)
    {
        int n = matrix.GetLength(0);
        var a = (double[,])matrix.Clone();
        for (int sweep = 0; sweep < 50; sweep++)
        {
            double off = 0;
            for (int p = 0; p < n; p++)
                for (int q = p + 1; q < n; q++) off += a[p, q] * a[p, q];
            if (off < 1e-24) break;
            for (int p = 0; p < n; p++)
                for (int q = p + 1; q < n; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-24) continue;
                    double angle = 0.5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]);
                    double c = Math.Cos(angle), s = Math.Sin(angle);
                    for (int k = 0; k < n; k++)
                    {
                        double akp = a[k, p], akq = a[k, q];
                        a[k, p] = c * akp - s * akq;
                        a[k, q] = s * akp + c * akq;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        double apk = a[p, k], aqk = a[q, k];
                        a[p, k] = c * apk - s * aqk;
                        a[q, k] = s * apk + c * aqk;
                    }
                }
        }
        var values = new double[n];
        for (int i = 0; i < n; i++) values[i] = a[i, i];
        return values;
    }
}
