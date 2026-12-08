namespace BluRayGeometryCalibration;

/// <summary>
/// Joint fit of several calibration sessions that share one physical spiral but have
/// session/speed-dependent scale and radial offset (completion-latency proxy). The common
/// geometry is r^2 = a + b*lba; each session gets r_obs = scale*r_model + offset, with a
/// ridge towards (1, 0) so the split is identifiable. Alternating weighted least squares
/// separates the common shape from per-session systematics.
/// </summary>
public static class JointFit
{
    public sealed record Session(string Name, IReadOnlyList<CalibrationPoint> Points);
    public sealed record SessionResult(string Name, double Scale, double OffsetUm, double RmsMm, int Points);
    public sealed record Result(double InnerMm, double OuterMm, double PitchUm, double RmsMm,
        IReadOnlyList<SessionResult> Sessions);

    public static Result Run(IReadOnlyList<Session> sessions, DiscProfile profile,
        double offsetPriorMm = 0.05, int iterations = 25)
    {
        if (sessions.Count == 0) throw new ArgumentException("No sessions.");
        var all = sessions.SelectMany(s => s.Points).ToList();
        var fit = SlopeCalibration.FitPoints(all, profile);
        double a = fit.InnerRadiusMm * fit.InnerRadiusMm;
        double b = (fit.OuterRadiusMm * fit.OuterRadiusMm - a) / profile.TotalSectors;
        var scales = Enumerable.Repeat(1.0, sessions.Count).ToArray();
        var offsets = new double[sessions.Count];
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            // Session step: fit r_obs = scale*r_model + offset with a ridge towards (1,0).
            for (int j = 0; j < sessions.Count; j++)
            {
                double s11 = 0, s12 = 0, s22 = 0, t1 = 0, t2 = 0;
                foreach (var point in sessions[j].Points)
                {
                    double model = Math.Sqrt(Math.Max(0, a + b * point.Lba));
                    double w = point.Weight;
                    s11 += w * model * model;
                    s12 += w * model;
                    s22 += w;
                    t1 += w * model * point.RadiusMm;
                    t2 += w * point.RadiusMm;
                }
                double ridgeScale = 1e-3 * Math.Max(1, s11);
                double ridgeOffset = 1e-3 * Math.Max(1, s22);
                s11 += ridgeScale;
                s22 += ridgeOffset;
                t1 += ridgeScale * 1.0;
                // t2 gets no prior because the offset prior is zero.
                double det = s11 * s22 - s12 * s12;
                if (Math.Abs(det) < 1e-18) continue;
                double scale = (t1 * s22 - s12 * t2) / det;
                double offset = (s11 * t2 - s12 * t1) / det;
                scales[j] = double.IsFinite(scale) ? scale : 1;
                offsets[j] = double.IsFinite(offset) ? Math.Clamp(offset, -offsetPriorMm, offsetPriorMm) : 0;
            }
            // Normalise the common scale (mean log scale = 0) and centre the offsets
            // (weighted mean offset = 0). Without centring, scale and offset trade against
            // the common intercept and the geometry drifts away from every session.
            double meanLog = scales.Average(v => Math.Log(Math.Max(1e-6, v)));
            double meanOffset = 0, weightSum = 0;
            for (int j = 0; j < sessions.Count; j++)
            {
                scales[j] /= Math.Exp(meanLog);
                double weight = sessions[j].Points.Sum(p => p.Weight);
                meanOffset += weight * offsets[j];
                weightSum += weight;
            }
            meanOffset /= Math.Max(1e-12, weightSum);
            for (int j = 0; j < sessions.Count; j++) offsets[j] -= meanOffset;
            a = Math.Pow(Math.Sqrt(Math.Max(0, a)) + meanOffset, 2);
            // Common step: refit r^2 on corrected radii.
            double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
            foreach (var (session, j) in sessions.Select((s, j) => (s, j)))
            {
                foreach (var point in session.Points)
                {
                    double corrected = (point.RadiusMm - offsets[j]) / scales[j];
                    double y = corrected * corrected;
                    double w = point.Weight;
                    sw += w; sx += w * point.Lba; sy += w * y;
                    sxx += w * (double)point.Lba * point.Lba;
                    sxy += w * (double)point.Lba * y;
                }
            }
            b = (sxy - sx * sy / sw) / (sxx - sx * sx / sw);
            a = (sy - b * sx) / sw;
            if (a <= 0) a = 1;
        }
        double inner = Math.Sqrt(Math.Max(0, a));
        double outer = Math.Sqrt(Math.Max(0, a + b * profile.TotalSectors));
        double pitchUm = b * Math.PI / (profile.SectorBits * profile.BitMm) * 1000;
        var results = new List<SessionResult>();
        double totalRss = 0, totalW = 0;
        for (int j = 0; j < sessions.Count; j++)
        {
            double rss = 0, sw = 0;
            foreach (var point in sessions[j].Points)
            {
                double model = Math.Sqrt(Math.Max(0, a + b * point.Lba));
                double predicted = scales[j] * model + offsets[j];
                rss += point.Weight * Math.Pow(point.RadiusMm - predicted, 2);
                sw += point.Weight;
            }
            totalRss += rss; totalW += sw;
            results.Add(new SessionResult(sessions[j].Name, scales[j], offsets[j] * 1000,
                Math.Sqrt(rss / Math.Max(1e-12, sw)), sessions[j].Points.Count));
        }
        return new Result(inner, outer, pitchUm, Math.Sqrt(totalRss / Math.Max(1e-12, totalW)), results);
    }
}
