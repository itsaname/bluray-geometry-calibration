using System.Globalization;
using System.Text.Json;

namespace BluRayGeometryCalibration;

/// <summary>
/// Offline comparison of band/calibration results: per-group means, a control chart on the
/// pooled within-group sigma, and a simple normal-normal shrinkage estimate across media/sessions.
/// It cannot create information; it makes session drift and batch spread visible.
/// </summary>
public static class Analyze
{
    public sealed record Sample(string File, string Group, double ResidualTurns, double RadiusDeltaMm,
        int SpeedKbps, int Points);

    public sealed record Group(string Name, int Count, double MeanResidual, double SdResidual,
        double MeanRadiusDelta, double SdRadiusDelta, double ShrunkResidual);

    public sealed record Result(IReadOnlyList<Sample> Samples, IReadOnlyList<Group> Groups,
        double GrandResidual, double PooledSd, double BetweenGroupSd, double Tau);

    public static Result Run(IReadOnlyList<string> files)
    {
        var samples = new List<Sample>();
        foreach (string file in files)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            string group = root.TryGetProperty("label", out var label) && !string.IsNullOrWhiteSpace(label.GetString())
                ? label.GetString()!
                : Path.GetFileNameWithoutExtension(file);
            double residual = Value(root, "meanResidualTurns");
            double radius = Value(root, "meanRadiusDeltaMm");
            int speed = (int)Value(root, "speedKbps");
            int points = root.TryGetProperty("bands", out var bands) ? bands.GetArrayLength() : 0;
            if (double.IsNaN(residual) && root.TryGetProperty("innerRadiusMm", out var inner))
            {
                // Calibration result: use the outer radius as the comparison quantity.
                residual = double.NaN;
                radius = inner.GetDouble();
            }
            samples.Add(new Sample(Path.GetFileName(file), group, residual, radius, speed, points));
        }
        if (samples.Count == 0) throw new InvalidOperationException("No samples.");
        bool useResidual = samples.Count(s => !double.IsNaN(s.ResidualTurns)) >= samples.Count / 2.0;
        double ValueOf(Sample s) => useResidual ? s.ResidualTurns : s.RadiusDeltaMm;
        var valid = samples.Where(s => !double.IsNaN(ValueOf(s))).ToList();
        var groups = valid.GroupBy(s => s.Group).Select(g =>
        {
            var values = g.Select(ValueOf).ToList();
            double mean = values.Average();
            double sd = values.Count > 1 ? Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1)) : 0;
            return new { Name = g.Key, Count = values.Count, Mean = mean, Sd = sd, Values = values };
        }).ToList();
        double grand = valid.Average(ValueOf);
        double sumSquares = 0;
        int degrees = 0;
        foreach (var group in groups)
        {
            if (group.Count <= 1) continue;
            sumSquares += group.Sd * group.Sd * (group.Count - 1);
            degrees += group.Count - 1;
        }
        double pooled = degrees > 0 ? Math.Sqrt(sumSquares / degrees) : 0;
        double between = groups.Count > 1
            ? Math.Sqrt(Math.Max(0, groups.Sum(g => (g.Mean - grand) * (g.Mean - grand)) / (groups.Count - 1)
                - pooled * pooled / Math.Max(1, groups.Average(g => g.Count))))
            : 0;
        double tau = Math.Max(1e-9, between);
        double shrinkWeight = tau * tau / (tau * tau + pooled * pooled / Math.Max(1, valid.Count));
        var result = groups.Select(g => new Group(g.Name, g.Count, g.Mean, g.Sd,
            g.Values.Average(), g.Sd, grand + shrinkWeight * (g.Mean - grand))).ToList();
        return new Result(samples, result, grand, pooled, between, tau);
    }

    public static string Render(Result result)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine($"samples={result.Samples.Count} groups={result.Groups.Count} " +
                        $"grandResidual={result.GrandResidual:F4} pooledSd={result.PooledSd:F4} " +
                        $"betweenSd={result.BetweenGroupSd:F4}");
        foreach (var group in result.Groups)
        {
            double z = result.PooledSd > 1e-12 ? (group.MeanResidual - result.GrandResidual) / result.PooledSd : 0;
            string flag = Math.Abs(z) > 3 ? "  <-- out of control" : "";
            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{group.Name,-28} n={group.Count,3} mean={group.MeanResidual,8:F4} sd={group.SdResidual,7:F4} " +
                $"shrunk={group.ShrunkResidual,8:F4} z={z,6:F2}{flag}"));
        }
        return text.ToString();
    }

    private static double Value(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : double.NaN;
}
