namespace BluRayGeometryCalibration;

/// <summary>
/// Levenberg-Marquardt fit of the cubic-pitch spiral to measured (LBA, radius) points.
/// DIS-compatible model, but self-contained: dr/dtheta = b(1 + c1x + c2x^2 + c3x^3).
/// Coefficients are clamped to +/-1e-3 because with ~0.05 mm point scatter the ~1e-5
/// coefficients of a real disc are far below the noise floor (they would run to a bound).
/// </summary>
public static class CubicPitchFit
{
    public readonly record struct Fit(double InnerMm, double OuterMm,
        double Linear, double Quadratic, double Cubic, double RmsMm);

    public static Fit FitPoints(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        double coefficientLimit = 1e-3)
    {
        if (points.Count < 6) throw new InvalidOperationException("Need at least six points for a cubic fit.");
        double trackLength = profile.TotalSectors * profile.SectorBits * profile.BitMm;

        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        foreach (var point in points)
        {
            double x = point.Lba, y = point.RadiusMm * point.RadiusMm;
            sx += x; sy += y; sxx += x * x; sxy += x * y;
        }
        int n = points.Count;
        double slope = (sxy - sx * sy / n) / (sxx - sx * sx / n);
        double intercept = (sy - slope * sx) / n;
        double inner0 = Math.Sqrt(Math.Max(intercept, 1));
        double outer0 = Math.Sqrt(Math.Max(intercept + slope * profile.TotalSectors, inner0 * inner0 + 1));

        var p = new[] { inner0, outer0, 0.0, 0.0, 0.0 };
        var residual = Residuals(p, points, trackLength, profile.TotalSectors);
        double cost = residual.Sum(v => v * v);
        double lambda = 1e-3;

        for (int iteration = 0; iteration < 40; iteration++)
        {
            var jacobian = new double[n, 5];
            bool valid = true;
            for (int j = 0; j < 5; j++)
            {
                double step = j < 2 ? 1e-4 : 1e-7;
                var probe = (double[])p.Clone();
                probe[j] += step;
                double[] shifted;
                try { shifted = Residuals(probe, points, trackLength, profile.TotalSectors); }
                catch (ArgumentOutOfRangeException) { valid = false; break; }
                for (int i = 0; i < n; i++) jacobian[i, j] = (shifted[i] - residual[i]) / step;
            }
            if (!valid) break;

            var normal = new double[5, 6];
            for (int j = 0; j < 5; j++)
            {
                for (int k = 0; k < 5; k++)
                {
                    double sum = 0;
                    for (int i = 0; i < n; i++) sum += jacobian[i, j] * jacobian[i, k];
                    normal[j, k] = sum;
                }
                double rhs = 0;
                for (int i = 0; i < n; i++) rhs -= jacobian[i, j] * residual[i];
                normal[j, 5] = rhs;
                normal[j, j] *= 1 + lambda;
            }
            var delta = Solve(normal);
            if (delta is null) break;

            var candidate = new double[5];
            for (int j = 0; j < 5; j++) candidate[j] = p[j] + delta[j];
            candidate[0] = Math.Clamp(candidate[0], 12, 45);
            candidate[1] = Math.Clamp(candidate[1], candidate[0] + 5, 70);
            for (int j = 2; j < 5; j++) candidate[j] = Math.Clamp(candidate[j], -coefficientLimit, coefficientLimit);

            double[] trial;
            try { trial = Residuals(candidate, points, trackLength, profile.TotalSectors); }
            catch (ArgumentOutOfRangeException) { lambda *= 10; continue; }
            double trialCost = trial.Sum(v => v * v);
            if (trialCost < cost)
            {
                p = candidate;
                residual = trial;
                cost = trialCost;
                lambda = Math.Max(1e-6, lambda / 3);
            }
            else
            {
                lambda *= 10;
                if (lambda > 1e6) break;
            }
        }

        return new(p[0], p[1], p[2], p[3], p[4], Math.Sqrt(cost / n));
    }

    private static double[] Residuals(double[] p, IReadOnlyList<CalibrationPoint> points,
        double trackLength, uint totalSectors)
    {
        var geometry = SpiralGeometry.Create(p[0], p[1], trackLength, p[2], p[3], p[4]);
        var result = new double[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            double arc = Math.Clamp(points[i].Lba * trackLength / totalSectors, 0, trackLength);
            result[i] = geometry.RadiusAtArcLength(arc) - points[i].RadiusMm;
        }
        return result;
    }

    private static double[]? Solve(double[,] augmented)
    {
        const int size = 5;
        for (int column = 0; column < size; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < size; row++)
                if (Math.Abs(augmented[row, column]) > Math.Abs(augmented[pivot, column])) pivot = row;
            if (Math.Abs(augmented[pivot, column]) < 1e-18) return null;
            if (pivot != column)
                for (int k = 0; k <= size; k++)
                    (augmented[column, k], augmented[pivot, k]) = (augmented[pivot, k], augmented[column, k]);
            for (int row = column + 1; row < size; row++)
            {
                double factor = augmented[row, column] / augmented[column, column];
                for (int k = column; k <= size; k++) augmented[row, k] -= factor * augmented[column, k];
            }
        }
        var solution = new double[size];
        for (int row = size - 1; row >= 0; row--)
        {
            double sum = augmented[row, size];
            for (int k = row + 1; k < size; k++) sum -= augmented[row, k] * solution[k];
            solution[row] = sum / augmented[row, row];
        }
        return solution;
    }
}
