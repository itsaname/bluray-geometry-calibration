namespace BluRayGeometryCalibration;

/// <summary>
/// Switching integer-phase unwrapping with a minimum state-segment length and per-segment
/// period refinement. The drive changes speed state between reads; a single period biases every
/// interval. This DP jointly chooses, for each interval, one of a small set of period states and
/// the integer latency k, minimising the phase residual plus a penalty for state changes.
/// A state cannot be left until it has lasted at least `minSegment` intervals, so a single noisy
/// interval cannot masquerade as a state switch.
/// </summary>
public static class SwitchingUnwrap
{
    public readonly record struct Result(double Turns, int Switches, int Outliers, int Repaired,
        int[] States, double[] Periods);

    public static Result Unwrap(IReadOnlyList<double> dtNs, IReadOnlyList<double> thetaTurns,
        IReadOnlyList<double> periodsNs, double switchPenalty = 25.0, double sigmaTurns = 0.05,
        int minSegment = 10)
    {
        if (dtNs.Count != thetaTurns.Count)
            throw new ArgumentException("dt and theta must have the same length.");
        int n = dtNs.Count, stateCount = periodsNs.Count;
        if (n == 0 || stateCount == 0) return new Result(0, 0, 0, 0, Array.Empty<int>(), Array.Empty<double>());
        minSegment = Math.Max(1, minSegment);
        var periods = periodsNs.ToArray();
        var path = Decode(dtNs, thetaTurns, periods, switchPenalty, sigmaTurns, minSegment, out var chosenK);
        double bestCost = EmissionCost(dtNs, thetaTurns, periods, path, chosenK, sigmaTurns);
        // Refine each state's period from the intervals assigned to it, then decode once more.
        // A refinement is accepted only when it lowers the total phase cost; otherwise the
        // original (audited) periods and path are kept.
        for (int iteration = 0; iteration < 2; iteration++)
        {
            var refined = (double[])periods.Clone();
            bool changed = false;
            for (int s = 0; s < stateCount; s++)
            {
                var candidates = new List<double>();
                for (int i = 0; i < n; i++)
                {
                    if (path[i] != s) continue;
                    double raw = dtNs[i] / periods[s];
                    int k = (int)Math.Round(raw - thetaTurns[i]);
                    double denominator = k + thetaTurns[i];
                    if (denominator <= 0.05) continue;
                    double candidate = dtNs[i] / denominator;
                    if (double.IsFinite(candidate)) candidates.Add(candidate);
                }
                if (candidates.Count < Math.Max(20, minSegment)) continue;
                candidates.Sort();
                double median = candidates[candidates.Count / 2];
                if (Math.Abs(median / periods[s] - 1) > 0.005) continue;
                if (Math.Abs(median - periods[s]) > 1e-3)
                {
                    refined[s] = median;
                    changed = true;
                }
            }
            if (!changed) break;
            var trialPath = Decode(dtNs, thetaTurns, refined, switchPenalty, sigmaTurns, minSegment, out var trialK);
            double trialCost = EmissionCost(dtNs, thetaTurns, refined, trialPath, trialK, sigmaTurns);
            if (trialCost >= bestCost) break;
            periods = refined;
            path = trialPath;
            chosenK = trialK;
            bestCost = trialCost;
        }
        // Segment-wise period fit: the speed state can have a slightly different period in each
        // contiguous segment, so refine the period per segment (not only globally per state)
        // and require the shift to stay within 0.2 % of the state period.
        var segmentPeriod = new double[n];
        int segmentStart = 0;
        for (int i = 1; i <= n; i++)
        {
            if (i < n && path[i] == path[i - 1]) continue;
            int length = i - segmentStart;
            double statePeriod = periods[path[segmentStart]];
            double refined = statePeriod;
            if (length >= Math.Max(4, minSegment / 2))
            {
                var candidates = new List<double>(length);
                for (int j = segmentStart; j < i; j++)
                {
                    double raw = dtNs[j] / statePeriod;
                    int k = (int)Math.Round(raw - thetaTurns[j]);
                    double denominator = k + thetaTurns[j];
                    if (denominator <= 0.05) continue;
                    candidates.Add(dtNs[j] / denominator);
                }
                if (candidates.Count >= 4)
                {
                    candidates.Sort();
                    double median = candidates[candidates.Count / 2];
                    if (Math.Abs(median / statePeriod - 1) <= 0.002) refined = median;
                }
            }
            for (int j = segmentStart; j < i; j++) segmentPeriod[j] = refined;
            segmentStart = i;
        }
        var dthetas = new double[n];
        for (int i = 0; i < n; i++)
        {
            double raw = dtNs[i] / segmentPeriod[i];
            int k = (int)Math.Round(raw - thetaTurns[i]);
            double dtheta = raw - k;
            dthetas[i] = dtheta > 0 && dtheta <= Math.Max(1.0, thetaTurns[i] + 0.25)
                ? dtheta : dtNs[i] / periods[path[i]] - chosenK[i, path[i]];
        }
        // A read that straddles a state change does not belong to either period. Bridge the two
        // intervals around each switch with the geometric angle instead of letting one bad
        // interval bias the winding.
        var bridged = new bool[n];
        int switches = 0, repaired = 0;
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
        double turns = 0;
        int outliers = 0;
        for (int i = 0; i < n; i++)
        {
            double dtheta = bridged[i] ? thetaTurns[i] : dthetas[i];
            if (!bridged[i] && Math.Abs(dtheta - thetaTurns[i]) > 0.25) outliers++;
            turns += dtheta;
        }
        return new Result(turns, switches, outliers, repaired, path, periods);
    }

    private static double EmissionCost(IReadOnlyList<double> dtNs, IReadOnlyList<double> thetaTurns,
        double[] periods, int[] path, int[,] chosenK, double sigmaTurns)
    {
        double cost = 0;
        for (int i = 0; i < path.Length; i++)
        {
            double dtheta = dtNs[i] / periods[path[i]] - chosenK[i, path[i]];
            double residual = dtheta - thetaTurns[i];
            cost += residual * residual / (sigmaTurns * sigmaTurns);
        }
        return cost;
    }

    private static int[] Decode(IReadOnlyList<double> dtNs, IReadOnlyList<double> thetaTurns,
        double[] periods, double switchPenalty, double sigmaTurns, int minSegment, out int[,] chosenK)
    {
        int n = dtNs.Count, states = periods.Length;
        int runs = minSegment; // run length is capped at minSegment
        chosenK = new int[n, states];
        var emission = new double[n, states];
        for (int i = 0; i < n; i++)
        {
            for (int s = 0; s < states; s++)
            {
                double raw = dtNs[i] / periods[s];
                int k = (int)Math.Round(raw - thetaTurns[i]);
                double dtheta = raw - k;
                double maxTheta = Math.Max(1.0, thetaTurns[i] + 0.25);
                double residual = dtheta - thetaTurns[i];
                bool valid = k >= 0 && dtheta > 0 && dtheta <= maxTheta;
                emission[i, s] = valid ? residual * residual / (sigmaTurns * sigmaTurns) : 1e9;
                chosenK[i, s] = valid ? k : 0;
            }
        }
        var cost = new double[states, runs];
        var next = new double[states, runs];
        var prevState = new int[n, states * runs];
        var prevRun = new int[n, states * runs];
        for (int s = 0; s < states; s++)
            for (int r = 0; r < runs; r++)
                cost[s, r] = r == 0 ? emission[0, s] : double.PositiveInfinity;
        for (int i = 1; i < n; i++)
        {
            for (int s = 0; s < states; s++)
                for (int r = 0; r < runs; r++) next[s, r] = double.PositiveInfinity;
            for (int s = 0; s < states; s++)
            {
                for (int r = 0; r < runs; r++)
                {
                    double baseCost = cost[s, r];
                    if (!double.IsFinite(baseCost)) continue;
                    // Stay in the same state: run length grows and saturates.
                    int sameRun = Math.Min(runs - 1, r + 1);
                    double stay = baseCost + emission[i, s];
                    if (stay < next[s, sameRun])
                    {
                        next[s, sameRun] = stay;
                        prevState[i, s * runs + sameRun] = s;
                        prevRun[i, s * runs + sameRun] = r;
                    }
                    // Switch only after the minimum segment length.
                    if (r < runs - 1) continue;
                    for (int t = 0; t < states; t++)
                    {
                        if (t == s) continue;
                        double change = baseCost + switchPenalty + emission[i, t];
                        if (change < next[t, 0])
                        {
                            next[t, 0] = change;
                            prevState[i, t * runs] = s;
                            prevRun[i, t * runs] = r;
                        }
                    }
                }
            }
            (cost, next) = (next, cost);
        }
        int bestState = 0, bestRun = 0;
        double bestCost = double.PositiveInfinity;
        for (int s = 0; s < states; s++)
            for (int r = 0; r < runs; r++)
                if (cost[s, r] < bestCost) { bestCost = cost[s, r]; bestState = s; bestRun = r; }
        var path = new int[n];
        int cs = bestState, cr = bestRun;
        for (int i = n - 1; i >= 0; i--)
        {
            path[i] = cs;
            if (i == 0) break;
            int index = cs * runs + cr;
            cs = prevState[i, index];
            cr = prevRun[i, index];
        }
        return path;
    }
}
