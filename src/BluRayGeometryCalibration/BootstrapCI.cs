namespace BluRayGeometryCalibration;

/// <summary>
/// Non-parametric bootstrap confidence intervals for the endpoint geometry and the cubic
/// coefficients. Resampling the measured points with replacement gives honest intervals that
/// include the weak-identification spread of the cubic fit; the local covariance SE is not
/// trustworthy when coefficients sit on a clamp or are collinear.
/// </summary>
public static class BootstrapCI
{
    public readonly record struct Interval(double Low, double Median, double High);
    public sealed record Result(Interval Inner, Interval Outer, Interval Pitch,
        Interval? C1, Interval? C2, Interval? C3, int Reps, int CubicHits);

    public static Result Run(IReadOnlyList<CalibrationPoint> points, DiscProfile profile,
        int reps = 400, int seed = 20261208)
    {
        if (points.Count < 8) throw new InvalidOperationException("Need at least eight points to bootstrap.");
        var rng = new Random(seed);
        var inners = new List<double>(reps);
        var outers = new List<double>(reps);
        var pitches = new List<double>(reps);
        var c1 = new List<double>(reps);
        var c2 = new List<double>(reps);
        var c3 = new List<double>(reps);
        int cubicHits = 0;
        for (int rep = 0; rep < reps; rep++)
        {
            var sample = new List<CalibrationPoint>(points.Count);
            for (int i = 0; i < points.Count; i++) sample.Add(points[rng.Next(points.Count)]);
            var fit = SlopeCalibration.FitPoints(sample, profile);
            inners.Add(fit.InnerRadiusMm);
            outers.Add(fit.OuterRadiusMm);
            pitches.Add(fit.PitchUm);
            try
            {
                var cubic = CubicPitchFit.FitPoints(sample, profile);
                c1.Add(cubic.Linear);
                c2.Add(cubic.Quadratic);
                c3.Add(cubic.Cubic);
                cubicHits++;
            }
            catch (Exception)
            {
                // A degenerate resample is skipped for the cubic part only.
            }
        }
        static Interval Make(List<double> values)
        {
            values.Sort();
            static double At(List<double> sorted, double q)
                => sorted.Count == 0 ? double.NaN : sorted[Math.Clamp((int)Math.Round(q * (sorted.Count - 1)), 0, sorted.Count - 1)];
            return new Interval(At(values, 0.025), At(values, 0.5), At(values, 0.975));
        }
        return new Result(Make(inners), Make(outers), Make(pitches),
            c1.Count > 0 ? Make(c1) : null, c2.Count > 0 ? Make(c2) : null,
            c3.Count > 0 ? Make(c3) : null, reps, cubicHits);
    }
}
