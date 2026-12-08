namespace BluRayGeometryCalibration;

/// <summary>
/// Multi-candidate periodic-state discovery. Starting from the periods seen at the band probes,
/// it repeatedly decodes the band with the current state set, finds the longest contiguous runs
/// whose phase residual is too large for any current state, estimates a candidate period from
/// each run, and adds up to two candidates per pass. Three passes are enough for the observed
/// two-state drive and also allow a third state to appear.
/// </summary>
public static class PeriodStateDiscovery
{
    public static IReadOnlyList<double> Discover(IReadOnlyList<double> dtNs, IReadOnlyList<double> thetaTurns,
        IReadOnlyList<double> initialPeriods, int minSegment = 10, int passes = 3,
        double residualThreshold = 0.15)
    {
        var states = initialPeriods.Where(double.IsFinite).Distinct().ToList();
        if (states.Count == 0 || dtNs.Count == 0) return states;
        for (int pass = 0; pass < Math.Max(1, passes); pass++)
        {
            var decoded = SwitchingUnwrap.Unwrap(dtNs, thetaTurns, states, minSegment: minSegment);
            var residuals = new double[dtNs.Count];
            for (int i = 0; i < dtNs.Count; i++)
            {
                double period = decoded.Periods[decoded.States[i]];
                double raw = dtNs[i] / period;
                int k = (int)Math.Round(raw - thetaTurns[i]);
                residuals[i] = raw - k - thetaTurns[i];
            }
            var runs = new List<(int Start, int Length)>();
            int runStart = -1;
            for (int i = 0; i <= residuals.Length; i++)
            {
                bool bad = i < residuals.Length && Math.Abs(residuals[i]) > residualThreshold;
                if (bad)
                {
                    if (runStart < 0) runStart = i;
                }
                else if (runStart >= 0)
                {
                    runs.Add((runStart, i - runStart));
                    runStart = -1;
                }
            }
            int added = 0;
            foreach (var run in runs.OrderByDescending(r => r.Length).Take(2))
            {
                if (run.Length < Math.Max(4, minSegment / 2)) continue;
                double dtMid = dtNs[run.Start + run.Length / 2];
                double thetaMid = thetaTurns[run.Start + run.Length / 2];
                double minState = states.Min(), maxState = states.Max();
                double bestScore = double.MaxValue, estimate = 0;
                for (int m = 0; m <= 12; m++)
                {
                    double denominator = m + thetaMid;
                    if (denominator <= 0.05) continue;
                    double candidate = dtMid / denominator;
                    if (candidate < 0.5 * minState || candidate > 2.0 * maxState) continue;
                    var estimates = new List<double>();
                    for (int i = run.Start; i < run.Start + run.Length; i++)
                    {
                        double raw = dtNs[i] / candidate;
                        int k = (int)Math.Round(raw - thetaTurns[i]);
                        double d = k + thetaTurns[i];
                        if (d <= 0.05) continue;
                        estimates.Add(dtNs[i] / d);
                    }
                    if (estimates.Count < 4) continue;
                    double mean = estimates.Average();
                    double score = estimates.Sum(v => (v - mean) * (v - mean)) / (estimates.Count * mean * mean);
                    if (score < bestScore) { bestScore = score; estimate = mean; }
                }
                if (!(estimate > 0)) continue;
                if (states.All(p => Math.Abs(estimate / p - 1) > 0.003))
                {
                    states.Add(estimate);
                    added++;
                }
            }
            if (added == 0 || states.Count >= 4) break;
        }
        states.Sort();
        return states;
    }
}
