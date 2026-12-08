namespace BluRayGeometryCalibration;

/// <summary>
/// Global integer unwrapping of band phases by dynamic programming (Viterbi).
///
/// Each interval gives raw = dt/T = k + dtheta with an unknown integer k. The greedy choice
/// k = round(raw - expected) is locally optimal but a single noisy interval can jump by one
/// turn and bias the whole band. This DP chooses the integer sequence that minimizes
/// sum (raw - k - expected)^2 plus a small penalty for integer jumps, so an isolated outlier
/// is absorbed instead of shifting the cumulative winding.
/// </summary>
public static class ViterbiUnwrap
{
    public readonly record struct Result(double Turns, int Outliers, int Intervals);

    public static Result Unwrap(IReadOnlyList<double> rawTurns, IReadOnlyList<double> expectedTurns,
        double jumpPenalty = 1.0, int candidates = 2)
    {
        if (rawTurns.Count != expectedTurns.Count)
            throw new ArgumentException("raw and expected must have the same length.");
        int n = rawTurns.Count;
        if (n == 0) return new Result(0, 0, 0);
        candidates = Math.Clamp(candidates, 1, 4);
        int states = 2 * candidates + 1;
        var costs = new double[states];
        var previous = new int[n, states];
        var baseK = new int[n];
        for (int i = 0; i < n; i++)
        {
            baseK[i] = (int)Math.Round(rawTurns[i] - expectedTurns[i]);
            for (int s = 0; s < states; s++)
            {
                int k = baseK[i] + s - candidates;
                double local = rawTurns[i] - k - expectedTurns[i];
                double best = double.PositiveInfinity;
                int bestPrev = 0;
                if (i == 0)
                {
                    best = local * local;
                }
                else
                {
                    for (int p = 0; p < states; p++)
                    {
                        int pk = baseK[i - 1] + p - candidates;
                        double value = costs[p] + jumpPenalty * Math.Abs(k - pk);
                        if (value < best) { best = value; bestPrev = p; }
                    }
                    best += local * local;
                }
                costs[s] = best;
                previous[i, s] = bestPrev;
            }
        }
        int state = 0;
        for (int s = 1; s < states; s++) if (costs[s] < costs[state]) state = s;
        var chosen = new int[n];
        for (int i = n - 1; i >= 0; i--)
        {
            chosen[i] = baseK[i] + state - candidates;
            state = previous[i, state];
        }
        double turns = 0;
        int outliers = 0;
        for (int i = 0; i < n; i++)
        {
            double dtheta = rawTurns[i] - chosen[i];
            if (Math.Abs(dtheta - expectedTurns[i]) > 0.25) outliers++;
            turns += dtheta;
        }
        return new Result(turns, outliers, n);
    }
}
