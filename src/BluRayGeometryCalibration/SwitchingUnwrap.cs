namespace BluRayGeometryCalibration;

/// <summary>
/// Switching integer-phase unwrapping. The drive can change speed state between reads, so a
/// single period biases every interval. This DP jointly chooses, for each interval, one of a
/// small set of period states and the integer latency k, minimising the phase residual plus a
/// penalty for state changes. The winding is then summed with the period of the chosen state.
/// </summary>
public static class SwitchingUnwrap
{
    public readonly record struct Result(double Turns, int Switches, int Outliers, int Repaired, int[] States);

    public static Result Unwrap(IReadOnlyList<double> dtNs, IReadOnlyList<double> thetaTurns,
        IReadOnlyList<double> periodsNs, double switchPenalty = 25.0, double sigmaTurns = 0.05)
    {
        if (dtNs.Count != thetaTurns.Count)
            throw new ArgumentException("dt and theta must have the same length.");
        int n = dtNs.Count, states = periodsNs.Count;
        if (n == 0 || states == 0) return new Result(0, 0, 0, 0, Array.Empty<int>());
        var cost = new double[states];
        var next = new double[states];
        var previous = new int[n, states];
        var chosenK = new int[n, states];
        var emission = new double[n, states];
        for (int i = 0; i < n; i++)
        {
            for (int s = 0; s < states; s++)
            {
                double raw = dtNs[i] / periodsNs[s];
                int k = (int)Math.Round(raw - thetaTurns[i]);
                double dtheta = raw - k;
                double maxTheta = Math.Max(1.0, thetaTurns[i] + 0.25);
                double residual = dtheta - thetaTurns[i];
                bool valid = k >= 0 && dtheta > 0 && dtheta <= maxTheta;
                emission[i, s] = valid ? residual * residual / (sigmaTurns * sigmaTurns) : 1e9;
                chosenK[i, s] = valid ? k : 0;
            }
        }
        for (int s = 0; s < states; s++) cost[s] = emission[0, s];
        for (int i = 1; i < n; i++)
        {
            for (int s = 0; s < states; s++)
            {
                double best = double.PositiveInfinity;
                int bestPrev = s;
                for (int p = 0; p < states; p++)
                {
                    double value = cost[p] + (p == s ? 0 : switchPenalty);
                    if (value < best) { best = value; bestPrev = p; }
                }
                next[s] = best + emission[i, s];
                previous[i, s] = bestPrev;
            }
            (cost, next) = (next, cost);
        }
        int state = 0;
        for (int s = 1; s < states; s++) if (cost[s] < cost[state]) state = s;
        var path = new int[n];
        for (int i = n - 1; i >= 0; i--)
        {
            path[i] = state;
            if (i > 0) state = previous[i, state];
        }
        double turns = 0;
        int switches = 0, outliers = 0, repaired = 0;
        var dthetas = new double[n];
        for (int i = 0; i < n; i++)
            dthetas[i] = dtNs[i] / periodsNs[path[i]] - chosenK[i, path[i]];
        // A read that straddles a state change does not belong to either period. Bridge the
        // two intervals around each switch with the model angle instead of letting one bad
        // interval bias the winding.
        var bridged = new bool[n];
        for (int i = 1; i < n; i++)
        {
            if (path[i] == path[i - 1]) continue;
            switches++;
            foreach (int j in new[] { i - 1, i })
            {
                if (j < 0 || j >= n || bridged[j]) continue;
                bridged[j] = true;
                repaired++;
            }
        }
        for (int i = 0; i < n; i++)
        {
            double dtheta = bridged[i] ? thetaTurns[i] : dthetas[i];
            if (!bridged[i] && Math.Abs(dtheta - thetaTurns[i]) > 0.25) outliers++;
            turns += dtheta;
        }
        return new Result(turns, switches, outliers, repaired, path);
    }
}
