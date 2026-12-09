using System.Diagnostics;
using System.Reflection;

namespace BluRayGeometryCalibration;

/// <summary>
/// Orchestrates the validated calibration workflow. The stages are deliberately separate
/// processes so each run starts with a clean handle and the operator can stop after any stage.
/// `--dry-run` prints the exact commands without touching the drive, which is what the
/// self-test and the independent audit use.
/// </summary>
public static class Pipeline
{
    public enum Profile { Fast, Best, Research }
    public sealed record Step(string Name, string Arguments, string? Redirect = null);

    public static IReadOnlyList<Step> Build(Profile profile, string drive, string outputDir,
        IReadOnlyList<double>? states = null, string stage = "all",
        IReadOnlyList<double>? zoneBoundaries = null, double periodPriorMsPerMm = 0)
    {
        var steps = new List<Step>();
        string Q(string name) => Path.Combine(outputDir, name);
        int points = profile switch { Profile.Fast => 60, Profile.Best => 60, _ => 120 };
        int calibrations = profile == Profile.Best ? 2 : 1;
        int bands = profile switch { Profile.Fast => 3, Profile.Best => 4, _ => 6 };
        double endFraction = profile == Profile.Research ? 0.75 : 0.45;
        bool multi = true;

        void Add(string name, string args, string? redirect = null)
        {
            if (stage == "all" || stage == name) steps.Add(new Step(name, args, redirect));
        }

        Add("geo", $"info --drive {drive} --json \"{Q("info.json")}\"");
        for (int i = 0; i < 3; i++)
        {
            double frac = i switch { 0 => 0.05, 1 => 0.35, _ => 0.65 };
            Add("geo", $"perioddiag --drive {drive} --lba-frac {frac:F2} --count 32 --reps 8",
                Q($"period-{i}.csv"));
        }
        string excludes = zoneBoundaries is { Count: > 0 }
            ? string.Join(" ", zoneBoundaries.Select(boundary =>
            {
                uint low = SpeedZones.RadiusToLba(Math.Max(24, boundary - 0.75));
                uint high = SpeedZones.RadiusToLba(boundary + 0.75);
                return $"--exclude-lba {low}-{high}";
            }))
            : "";
        string priorArg = periodPriorMsPerMm > 0
            ? $"--period-prior {periodPriorMsPerMm.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}"
            : "";
        string calibrationArgs = $"--points {points} --angles 6 {(multi ? "--multi-spacing" : "")} " +
                                 $"--delay-ms 20 --scsi-timeout 5 --scale-tolerance 0.005 {priorArg} {excludes}";
        Add("geo", $"calibrate --drive {drive} {calibrationArgs} " +
            $"--progress \"{Q("prog-a.txt")}\" --json \"{Q("cal-a.json")}\" --csv \"{Q("cal-a.csv")}\"");
        if (calibrations == 2)
            Add("geo", $"calibrate --drive {drive} {calibrationArgs} --speed 9000 " +
                $"--progress \"{Q("prog-b.txt")}\" --json \"{Q("cal-b.json")}\" --csv \"{Q("cal-b.csv")}\"");
        if (calibrations == 2)
            Add("geo", $"joint \"{Q("cal-a.json")}\" \"{Q("cal-b.json")}\" --json \"{Q("joint.json")}\"");

        string stateArg = states is { Count: > 1 }
            ? $"--period-states {string.Join(",", states.Select(v => v.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}"
            : "--period-auto";
        Add("band", $"band --drive {drive} --bands {bands} --length 100000 --chunk 64 " +
            $"--start-frac 0.05 --end-frac {endFraction:F2} {stateArg} {excludes} --json \"{Q("band.json")}\" --csv \"{Q("band.csv")}\"");

        Add("stats", $"fit --csv \"{Q("cal-a.csv")}\" --profile-monotone --bootstrap 300 " +
            $"--bootstrap-json \"{Q("fit-bootstrap.json")}\" " +
            $"--profile-likelihood --profile-likelihood-json \"{Q("fit-profile.json")}\" " +
            $"--cubic-report \"{Q("cubic.json")}\" --json \"{Q("fit.json")}\"");
        if (calibrations == 2)
            Add("stats", $"analyze \"{Q("cal-a.json")}\" \"{Q("cal-b.json")}\" --json \"{Q("sessions.json")}\"");
        return steps;
    }

    public static int Run(Profile profile, string drive, string outputDir,
        IReadOnlyList<double>? states, string stage, bool dryRun,
        IReadOnlyList<double>? zoneBoundaries = null, double periodPriorMsPerMm = 0)
    {
        Directory.CreateDirectory(outputDir);
        string? executable = Environment.ProcessPath;
        if (executable is null) throw new InvalidOperationException("Cannot locate the running executable.");
#pragma warning disable IL3000
        string? entryAssembly = Assembly.GetEntryAssembly()?.Location;
#pragma warning restore IL3000
        bool hostedByDotnet = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var steps = Build(profile, drive, outputDir, states, stage, zoneBoundaries, periodPriorMsPerMm);
        foreach (var step in steps)
        {
            string command = $"{Path.GetFileName(executable)} {step.Arguments}";
            Console.WriteLine($"[pipeline] {command}");
            if (dryRun) continue;
            string arguments = hostedByDotnet && entryAssembly is not null
                ? $"\"{entryAssembly}\" {step.Arguments}" : step.Arguments;
            var info = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = step.Redirect is not null,
                RedirectStandardError = false,
            };
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Failed to start " + step.Name);
            Task<string>? output = step.Redirect is not null ? process.StandardOutput.ReadToEndAsync() : null;
            process.WaitForExit();
            if (step.Redirect is not null)
                File.WriteAllText(step.Redirect, output!.Result);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"pipeline stage '{step.Name}' failed with exit code {process.ExitCode}: {command}");
        }
        if (!dryRun)
        {
            bool? scaleConsistent = null;
            double? scalePitch = null;
            string calPath = Path.Combine(outputDir, "cal-a.json");
            if (File.Exists(calPath))
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(calPath));
                if (document.RootElement.TryGetProperty("scaleCheck", out var check) && check.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (check.TryGetProperty("consistent", out var consistent)) scaleConsistent = consistent.GetBoolean();
                    if (check.TryGetProperty("impliedPitchScale", out var pitchScale)) scalePitch = pitchScale.GetDouble();
                }
            }
            var summary = new
            {
                profile = profile.ToString(),
                drive,
                outputDir = Path.GetFullPath(outputDir),
                scaleConsistent,
                scalePitch,
                steps = steps.Select(s => s.Arguments).ToArray(),
                finishedAt = DateTimeOffset.UtcNow,
            };
            File.WriteAllText(Path.Combine(outputDir, "summary.json"),
                System.Text.Json.JsonSerializer.Serialize(summary,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            string review = profile == Profile.Best
                ? "Review fit.json, cubic.json, band.json, sessions.json and joint.json.\n"
                : "Review fit.json, cubic.json and band.json.\n";
            File.WriteAllText(Path.Combine(outputDir, "README.txt"),
                "Generated by bluray-geometry-calibration pipeline.\n" + review +
                "cubic is timing-only (~1e-3) and not DIS-photo-equivalent.\n" +
                "The pipeline does not write a preset; run fit --dis-preset --cubic-mode zero separately.\n" +
                "scaleConsistent compares measured geometry with nominal 24/58/0.32; it is a format check, not an absolute scale proof.\n");
            Console.WriteLine("[pipeline] wrote " + Path.Combine(outputDir, "summary.json"));
        }
        return 0;
    }
}
