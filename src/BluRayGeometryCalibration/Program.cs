using System.Globalization;
using System.Text.Json;

namespace BluRayGeometryCalibration;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintHelp();
            return args.Length == 0 ? 1 : 0;
        }
        try
        {
            return args[0] switch
            {
                "calibrate" => Calibrate(args[1..]),
                "fit" => Fit(args[1..]),
                "selftest" => SelfTest.Run(),
                _ => Unknown(args[0]),
            };
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("error: " + error.Message);
            return 2;
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"unknown command '{command}'");
        PrintHelp();
        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            bluray-geometry-calibration - camera-free Blu-ray geometry calibration from drive read timing

            Usage:
              bluray-geometry-calibration calibrate --drive E: [options]
              bluray-geometry-calibration fit --csv points.csv [--sectors N] [--cubic] [--json out.json]
              bluray-geometry-calibration selftest

            Calibrate options:
              --drive <letter>     Optical drive, e.g. E: (required)
              --points <n>         Target radii across the disc (default 60)
              --angles <n>         Angular positions averaged per radius (default 6)
              --reps <n>           Read pairs per block (default 16)
              --max-frac <f>       Fraction of the disc to measure (default 0.92)
              --cubic              Also fit cubic pitch coefficients (experimental)
              --json <file>        Write full result as JSON
              --csv <file>         Write measured (LBA, radius, weight) points
              --dis-preset <file>  Write a DIS schema-v4 preset document
              --dis-merge <file>   Merge into a DIS disc-presets.json (makes a .bak)
              --quiet              Only print the final summary

            Requires Windows, an elevated process, and a burned readable disc (single-layer 25 GB).
            """);
    }

    private static int Calibrate(string[] args)
    {
        string? drive = null, json = null, csv = null, disPreset = null, disMerge = null;
        int points = 60, angles = 6, reps = 16;
        double maxFraction = 0.92;
        bool cubic = false, quiet = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--points" when i + 1 < args.Length: points = int.Parse(args[++i]); break;
                case "--angles" when i + 1 < args.Length: angles = int.Parse(args[++i]); break;
                case "--reps" when i + 1 < args.Length: reps = int.Parse(args[++i]); break;
                case "--max-frac" when i + 1 < args.Length: maxFraction = double.Parse(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                case "--csv" when i + 1 < args.Length: csv = args[++i]; break;
                case "--dis-preset" when i + 1 < args.Length: disPreset = args[++i]; break;
                case "--dis-merge" when i + 1 < args.Length: disMerge = args[++i]; break;
                case "--cubic": cubic = true; break;
                case "--quiet": quiet = true; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");

        using var reader = SptiDrive.Open(drive);
        var profile = DiscProfile.BluRay(reader.Capacity);
        Action<string>? log = quiet ? null : line => Console.WriteLine("  " + line);
        var result = SlopeCalibration.Run(reader, profile, points, angles, reps, maxFraction, log);
        if (cubic) result = SlopeCalibration.FitPoints(result.Points, profile, cubic: true);
        Print(result);
        if (json is not null) WriteJson(result, profile, json);
        if (csv is not null) WriteCsv(result, csv);
        WriteDis(result, profile, disPreset, disMerge);
        return result.Suspect ? 5 : 0;
    }

    private static int Fit(string[] args)
    {
        string? csv = null, json = null, disPreset = null, disMerge = null;
        uint sectors = 12_219_392;
        bool cubic = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--csv" when i + 1 < args.Length: csv = args[++i]; break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                case "--dis-preset" when i + 1 < args.Length: disPreset = args[++i]; break;
                case "--dis-merge" when i + 1 < args.Length: disMerge = args[++i]; break;
                case "--sectors" when i + 1 < args.Length: sectors = uint.Parse(args[++i]); break;
                case "--cubic": cubic = true; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (csv is null) throw new ArgumentException("--csv is required");
        var points = new List<CalibrationPoint>();
        foreach (string line in File.ReadLines(csv).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',');
            if (parts.Length < 2) continue;
            double radius = double.Parse(parts[1], CultureInfo.InvariantCulture);
            double weight = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 1;
            points.Add(new CalibrationPoint(uint.Parse(parts[0], CultureInfo.InvariantCulture), radius, weight));
        }
        uint maxLba = points.Max(p => p.Lba);
        if (maxLba >= sectors)
            throw new ArgumentException($"--sectors {sectors} must exceed the largest CSV LBA {maxLba}");
        var profile = DiscProfile.BluRay(sectors);
        var result = SlopeCalibration.FitPoints(points, profile, cubic);
        Print(result);
        if (json is not null) WriteJson(result, profile, json);
        WriteDis(result, profile, disPreset, disMerge);
        return result.Suspect ? 5 : 0;
    }

    private static void WriteDis(CalibrationResult result, DiscProfile profile,
        string? fragment, string? merge)
    {
        if (fragment is null && merge is null) return;
        var preset = DisPreset.CreatePreset(result, profile);
        if (fragment is not null)
        {
            DisPreset.WriteFragment(fragment, preset);
            Console.WriteLine("wrote DIS preset fragment " + fragment);
        }
        if (merge is not null)
        {
            string backup = DisPreset.Merge(merge, preset);
            Console.WriteLine("merged DIS preset into " + merge +
                              (backup.Length > 0 ? " (backup: " + backup + ")" : ""));
        }
    }

    private static void Print(CalibrationResult result)
    {
        Console.WriteLine($"inner={result.InnerRadiusMm:F4} mm outer={result.OuterRadiusMm:F4} mm " +
                          $"pitch={result.PitchUm:F4} um rms={result.RmsResidualMm:F4} mm " +
                          $"points={result.Points.Count} suspect={result.Suspect}");
        if (result.Cubic is { } fit)
            Console.WriteLine($"cubic: inner={fit.InnerMm:F4} outer={fit.OuterMm:F4} " +
                              $"c1={fit.Linear:E4} c2={fit.Quadratic:E4} c3={fit.Cubic:E4} rms={fit.RmsMm:F4} mm");
    }

    private static void WriteJson(CalibrationResult result, DiscProfile profile, string path)
    {
        var document = new
        {
            method = "read-timing-slope",
            profile = "BD-25",
            totalSectors = profile.TotalSectors,
            innerRadiusMm = result.InnerRadiusMm,
            outerRadiusMm = result.OuterRadiusMm,
            pitchUm = result.PitchUm,
            rmsResidualMm = result.RmsResidualMm,
            suspect = result.Suspect,
            cubic = result.Cubic is { } c
                ? new
                {
                    innerRadiusMm = c.InnerMm,
                    outerRadiusMm = c.OuterMm,
                    pitchLinear = c.Linear,
                    pitchQuadratic = c.Quadratic,
                    pitchCubic = c.Cubic,
                    rmsResidualMm = c.RmsMm,
                }
                : null,
            points = result.Points.Select(p => new { lba = p.Lba, radiusMm = p.RadiusMm, weight = p.Weight }),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("wrote " + path);
    }

    private static void WriteCsv(CalibrationResult result, string path)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("lba,radius_mm,weight");
        foreach (var point in result.Points)
            writer.WriteLine($"{point.Lba},{point.RadiusMm:F9},{point.Weight:F12}");
        Console.WriteLine("wrote " + path);
    }
}
