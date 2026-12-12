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
                "band" => Band(args[1..]),
                "info" => Info(args[1..]),
                "perioddiag" => PeriodDiag(args[1..]),
    "zones" => Zones(args[1..]),
    "harmonics" => Harmonics(args[1..]),
    "angleprobe" => AngleProbe(args[1..]),
                "analyze" => AnalyzeCommand(args[1..]),
                "joint" => JointCommand(args[1..]),
                "pipeline" => PipelineCommand(args[1..]),
                "compare" => Compare(args[1..]),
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
              bluray-geometry-calibration band --drive E: [options]
              bluray-geometry-calibration perioddiag --drive E: --lba-frac 0.05 --count 32 --reps 8
              bluray-geometry-calibration zones --drive E: [--samples 10] [--count 32] [--json zones.json]
              bluray-geometry-calibration harmonics --drive E: [--radii 26,29,32] [--count 64] [--json out.json]
              bluray-geometry-calibration angleprobe --drive E: --lba-frac 0.61 [--angles 12] [--reps 4]
              bluray-geometry-calibration pipeline --drive E: --profile best [--dry-run]
              bluray-geometry-calibration info --drive E: [--json out.json]
              bluray-geometry-calibration analyze file.json... [--json out.json]
              bluray-geometry-calibration joint a.json b.json [--json out.json]
              bluray-geometry-calibration compare a.json b.json
              bluray-geometry-calibration fit --csv points.csv [--sectors N] [--cubic] [--json out.json]
              bluray-geometry-calibration selftest

            Band options:
              --bands <n>          Number of bands (default 20)
              --length <sectors>   Sectors per band (default 100000)
              --chunk <sectors>    Sequential chunk size (default 32)
              --start-frac <f>     First band position (default 0.02)
              --end-frac <f>       Last band position (default 0.92)
              --speed <kbps>       SET CD SPEED before scanning (0 = leave as is)
              --scsi-timeout <s>   SCSI command timeout (default 30, use 5 for fragile drives)
              --no-fua             Do not set FUA (diagnostic for failing reads)
              --multi-spacing      Measure 32/64/96-sector spacings and combine by Fisher weight
              --empirical-weights  Fit with radial-bin empirical sigma instead of timing weights
              --student-t          Student-t IRLS robust weights (nu=4)
              --angle-mode fixed|random|stratified  Angular sampling mode (default fixed)
              --angle-seed <n>     Seed for random/stratified angular sampling
              --period-prior <ms/mm> Constrain period estimates to this slope (e.g. 0.635)
              --point-timeout <s>   Skip a point after this many seconds (0 = no limit)
              --chunk-points <n>    Cool down after every n points
              --cooldown <s>         Cool-down duration in seconds
              --delay-ms <ms>      Delay between points (default 0)
              --exclude-lba a-b    Skip this absolute LBA range (repeatable)
              --period-scale <f>   Scale the measured period (sensitivity test)
              --fixed-period-ms <x> Use this period and skip re-estimation (controlled test)
              --period-states <a,b> Period states in ms; enables switching-state unwrap
              --period-auto          Multi-pass (3) period-state discovery
              --period-at-start     Measure period at each band start with perioddiag
              --period-slope <ms/mm> Extrapolate start period with radius (CLV: 0.635)
              --cubic-model <file> Use the cubic fit from a calibration JSON as radius model
              --radius-model <file> Use linear inner/outer from a calibration JSON as radius model
              --label <text>       Session/media label used by analyze
              --json <file>        Full result as JSON
              --csv <file>         Per-band CSV

            Calibrate options:
              --drive <letter>     Optical drive, e.g. E: (required)
              --points <n>         Target radii across the disc (default 60)
              --angles <n>         Angular positions averaged per radius (default 6)
              --reps <n>           Read pairs per block (default 16)
              --max-frac <f>       Fraction of the disc to measure (default 0.92)
              --cubic              Also fit cubic pitch coefficients (experimental)
              --profile <file>     Write a penalised pitch profile (fit command)
              --profile-monotone  Constrain the pitch profile to a monotone radius
              --bootstrap <n>      Bootstrap CI for endpoints and cubic (fit command)
              --bootstrap-json <f> Write bootstrap CI as JSON
              --profile-likelihood Profile-likelihood CI for cubic c1
              --profile-likelihood-json <f> Write the c1 profile as JSON
              --json <file>        Write full result as JSON
              --csv <file>         Write measured (LBA, radius, weight) points
              --dis-preset <file>  Write a DIS schema-v4 preset document
              --dis-merge <file>   Merge into a DIS disc-presets.json (makes a .bak)
              --cubic-mode <m>    zero|fit|bound cubic preset output (default zero; bound writes zero unless all coefficients identified)
              --cubic-report <f>  Write timing-only cubic report JSON
              --expect-inner <mm> Nominal inner radius for scale check (default 24)
              --expect-outer <mm> Nominal outer radius for scale check (default 58)
              --expect-pitch <um> Nominal pitch for scale check (default 0.32)
              --scale-tolerance <f> Relative scale tolerance (default 0.005)
              --strict-scale      Exit 6 if scale check fails
              --quiet              Only print the final summary

            Requires Windows, an elevated process, and a burned readable disc (single-layer 25 GB).
            """);
    }

    private static int Calibrate(string[] args)
    {
        string? drive = null, json = null, csv = null, disPreset = null, disMerge = null, cubicReportPath = null;
        CubicMode cubicMode = CubicMode.Zero;
        int speed = 0;
        string? progressFile = null;
        int scsiTimeout = 30, delayMs = 0;
        bool noFua = false, multiSpacing = false;
        var exclude = new List<(uint Start, uint End)>();
        int points = 60, angles = 6, reps = 16;
    string angleMode = "fixed";
    int angleSeed = 0;
    double periodPrior = 0;
    double minFrac = 0.02;
    bool allowPeriodRecovery = false;
    bool strictSpacingVote = false;
    string? periodLog = null;
    double pointTimeout = 0;
    int chunkPoints = 0;
    double cooldown = 0;
        double maxFraction = 0.92;
        bool cubic = false, quiet = false, strictScale = false;
        double expectInner = 24.0, expectOuter = 58.0, expectPitch = 0.32, scaleTolerance = 0.005;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--points" when i + 1 < args.Length: points = int.Parse(args[++i]); break;
                case "--angles" when i + 1 < args.Length: angles = int.Parse(args[++i]); break;
                case "--reps" when i + 1 < args.Length: reps = int.Parse(args[++i]); break;
            case "--angle-mode" when i + 1 < args.Length: angleMode = args[++i]; break;
            case "--angle-seed" when i + 1 < args.Length: angleSeed = int.Parse(args[++i]); break;
            case "--period-prior" when i + 1 < args.Length: periodPrior = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--min-frac" when i + 1 < args.Length: minFrac = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--allow-period-recovery": allowPeriodRecovery = true; break;
            case "--strict-spacing-vote": strictSpacingVote = true; break;
            case "--period-log" when i + 1 < args.Length: periodLog = args[++i]; break;
            case "--point-timeout" when i + 1 < args.Length: pointTimeout = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--chunk-points" when i + 1 < args.Length: chunkPoints = int.Parse(args[++i]); break;
            case "--cooldown" when i + 1 < args.Length: cooldown = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--max-frac" when i + 1 < args.Length: maxFraction = double.Parse(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                case "--csv" when i + 1 < args.Length: csv = args[++i]; break;
                case "--dis-preset" when i + 1 < args.Length: disPreset = args[++i]; break;
                case "--dis-merge" when i + 1 < args.Length: disMerge = args[++i]; break;
                case "--cubic-mode" when i + 1 < args.Length: cubicMode = Enum.Parse<CubicMode>(args[++i], true); break;
                case "--cubic-report" when i + 1 < args.Length: cubicReportPath = args[++i]; break;
                case "--speed" when i + 1 < args.Length: speed = int.Parse(args[++i]); break;
                case "--progress" when i + 1 < args.Length: progressFile = args[++i]; break;
                case "--scsi-timeout" when i + 1 < args.Length: scsiTimeout = int.Parse(args[++i]); break;
                case "--no-fua": noFua = true; break;
                case "--multi-spacing": multiSpacing = true; break;
                case "--delay-ms" when i + 1 < args.Length: delayMs = int.Parse(args[++i]); break;
                case "--exclude-lba" when i + 1 < args.Length:
                {
                    var parts = args[++i].Split('-');
                    if (parts.Length == 2) exclude.Add((uint.Parse(parts[0]), uint.Parse(parts[1])));
                    break;
                }
                case "--cubic": cubic = true; break;
                case "--quiet": quiet = true; break;
                case "--expect-inner" when i + 1 < args.Length: expectInner = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--expect-outer" when i + 1 < args.Length: expectOuter = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--expect-pitch" when i + 1 < args.Length: expectPitch = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--scale-tolerance" when i + 1 < args.Length: scaleTolerance = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--strict-scale": strictScale = true; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");

        SptiDrive.TimeoutSeconds = scsiTimeout;
        using var reader = SptiDrive.Open(drive);
        if (noFua)
        {
            reader.SetFua(false);
            Console.Error.WriteLine("warning: FUA disabled; completion timestamps may include cache effects");
        }
        if (speed > 0 && !reader.SetSpeed((ushort)speed))
            Console.Error.WriteLine($"warning: SET CD SPEED {speed} kB/s failed (status {reader.LastStatus})");
        var profile = DiscProfile.BluRay(reader.Capacity);
        Action<string>? log = quiet ? null : line => Console.WriteLine("  " + line);
        StreamWriter? progress = null;
        if (progressFile is not null)
        {
            progress = new StreamWriter(progressFile, append: true) { AutoFlush = true };
            var baseLog = log;
            log = line =>
            {
                baseLog?.Invoke(line);
                progress.WriteLine(line);
            };
        }
        var result = SlopeCalibration.Run(reader, profile, points, angles, reps, maxFraction, delayMs, exclude, multiSpacing, log,
                angleMode: angleMode, angleSeed: angleSeed, periodPriorMsPerMm: periodPrior, minFraction: minFrac, allowPeriodRecovery: allowPeriodRecovery, strictSpacingVote: strictSpacingVote,
                pointTimeoutSeconds: pointTimeout, chunkPoints: chunkPoints, cooldownSeconds: cooldown);
        if (cubic) result = SlopeCalibration.FitPoints(result.Points, profile, cubic: true);
        if (periodLog is not null)
        {
            using var logWriter = new StreamWriter(periodLog);
            foreach (var entry in SlopeCalibration.PeriodAudits)
                logWriter.WriteLine(JsonSerializer.Serialize(entry));
            Console.WriteLine($"wrote {periodLog} ({SlopeCalibration.PeriodAudits.Count} period audits)");
        }
        Print(result);
        var scaleCheck = ScaleCheck.Run(result, profile, expectInner, expectOuter, expectPitch, scaleTolerance);
        Console.WriteLine(scaleCheck.Message);
        if (json is not null) WriteJson(result, profile, json, scaleCheck);
        if (csv is not null) WriteCsv(result, csv);
        if (cubicMode != CubicMode.Zero && result.Cubic is null)
            result = result with { Cubic = CubicPitchFit.FitPoints(result.Points, profile) };
        CubicReport.Result? cubicReport = null;
        if (cubicMode == CubicMode.Bound || cubicReportPath is not null)
            cubicReport = CubicReport.Run(result.Points, profile, 100);
        if (cubicReportPath is not null)
        {
            var cubicOptions = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
            File.WriteAllText(cubicReportPath, JsonSerializer.Serialize(cubicReport, cubicOptions));
            Console.WriteLine("wrote " + cubicReportPath);
        }
        WriteDis(result, profile, disPreset, disMerge, cubicMode, cubicReport);
        if (strictScale && !scaleCheck.Consistent) return 6;
        return result.Suspect ? 5 : 0;
    }

    private static int Fit(string[] args)
    {
        string? csv = null, json = null, disPreset = null, disMerge = null, profilePath = null, cubicReportPath = null;
        CubicMode cubicMode = CubicMode.Zero;
        bool profileMonotone = false;
        int bootstrap = 0;
        string? bootstrapJson = null;
        bool profileLikelihood = false;
        string? profileLikelihoodJson = null;
        uint sectors = 12_219_392;
        bool cubic = false, strictScale = false, empiricalWeights = false, studentT = false;
        double expectInner = 24.0, expectOuter = 58.0, expectPitch = 0.32, scaleTolerance = 0.005;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--csv" when i + 1 < args.Length: csv = args[++i]; break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                case "--dis-preset" when i + 1 < args.Length: disPreset = args[++i]; break;
                case "--dis-merge" when i + 1 < args.Length: disMerge = args[++i]; break;
                case "--cubic-mode" when i + 1 < args.Length: cubicMode = Enum.Parse<CubicMode>(args[++i], true); break;
                case "--cubic-report" when i + 1 < args.Length: cubicReportPath = args[++i]; break;
                case "--profile" when i + 1 < args.Length: profilePath = args[++i]; break;
                case "--profile-monotone": profileMonotone = true; break;
                case "--bootstrap" when i + 1 < args.Length: bootstrap = int.Parse(args[++i]); break;
                case "--bootstrap-json" when i + 1 < args.Length: bootstrapJson = args[++i]; break;
                case "--profile-likelihood": profileLikelihood = true; break;
                case "--profile-likelihood-json" when i + 1 < args.Length: profileLikelihoodJson = args[++i]; break;
                case "--sectors" when i + 1 < args.Length: sectors = uint.Parse(args[++i]); break;
                case "--cubic": cubic = true; break;
                case "--empirical-weights": empiricalWeights = true; break;
                case "--student-t": studentT = true; break;
                case "--expect-inner" when i + 1 < args.Length: expectInner = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--expect-outer" when i + 1 < args.Length: expectOuter = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--expect-pitch" when i + 1 < args.Length: expectPitch = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--scale-tolerance" when i + 1 < args.Length: scaleTolerance = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--strict-scale": strictScale = true; break;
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
            points.Add(new CalibrationPoint(uint.Parse(parts[0], CultureInfo.InvariantCulture), radius, weight)
            {
                PeriodMs = parts.Length > 3 && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double period) ? period : 0,
                UsableAngles = parts.Length > 4 && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int usable) ? usable : 0,
                DroppedAngles = parts.Length > 5 && int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dropped) ? dropped : 0,
            });
        }
        uint maxLba = points.Max(p => p.Lba);
        if (maxLba >= sectors)
            throw new ArgumentException($"--sectors {sectors} must exceed the largest CSV LBA {maxLba}");
        var profile = DiscProfile.BluRay(sectors);
        var result = SlopeCalibration.FitPoints(points, profile, cubic, empiricalWeights, studentT);
        Print(result);
        var scaleCheck = ScaleCheck.Run(result, profile, expectInner, expectOuter, expectPitch, scaleTolerance);
        Console.WriteLine(scaleCheck.Message);
        if (json is not null) WriteJson(result, profile, json, scaleCheck);
        if (cubicMode != CubicMode.Zero && result.Cubic is null)
            result = result with { Cubic = CubicPitchFit.FitPoints(result.Points, profile) };
        CubicReport.Result? cubicReport = null;
        if (cubicMode == CubicMode.Bound || cubicReportPath is not null)
            cubicReport = CubicReport.Run(result.Points, profile, 100);
        if (cubicReportPath is not null)
        {
            var cubicOptions = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
            File.WriteAllText(cubicReportPath, JsonSerializer.Serialize(cubicReport, cubicOptions));
            Console.WriteLine("wrote " + cubicReportPath);
        }
        WriteDis(result, profile, disPreset, disMerge, cubicMode, cubicReport);
        if (profilePath is not null)
        {
            var pitch = PitchProfile.Run(result.Points, profile, monotone: profileMonotone);
            var profileOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            File.WriteAllText(profilePath, JsonSerializer.Serialize(pitch, profileOptions));
            Console.WriteLine($"pitch profile: lambda={pitch.Lambda} rms={pitch.RmsMm:F4} mm " +
                              $"linearRms={pitch.LinearRmsMm:F4} mm wrote {profilePath}");
        }
        if (profileLikelihood)
        {
            var pl = ProfileLikelihood.Run(result.Points, profile);
            Console.WriteLine($"profile c1: best={pl.BestC1:E3} 1sigma=[{pl.Low:E3}, {pl.High:E3}]");
            if (profileLikelihoodJson is not null)
            {
                var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                File.WriteAllText(profileLikelihoodJson, JsonSerializer.Serialize(pl, options));
                Console.WriteLine("wrote " + profileLikelihoodJson);
            }
        }
        if (bootstrap > 0)
        {
            var ci = BootstrapCI.Run(result.Points, profile, bootstrap);
            static string F(BootstrapCI.Interval v) => $"{v.Median:F4} [{v.Low:F4}, {v.High:F4}]";
            Console.WriteLine($"bootstrap({ci.Reps}): inner {F(ci.Inner)}, outer {F(ci.Outer)}, pitch {F(ci.Pitch)}");
            if (ci.C1 is { } c1)
                Console.WriteLine($"bootstrap cubic: c1 {c1.Median:E3} [{c1.Low:E3}, {c1.High:E3}], " +
                                  $"c2 {ci.C2!.Value.Median:E3}, c3 {ci.C3!.Value.Median:E3}, hits={ci.CubicHits}");
            if (bootstrapJson is not null)
            {
                var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                File.WriteAllText(bootstrapJson, JsonSerializer.Serialize(ci, options));
                Console.WriteLine("wrote " + bootstrapJson);
            }
        }
        if (strictScale && !scaleCheck.Consistent) return 6;
        return result.Suspect ? 5 : 0;
    }


    private static int JointCommand(string[] args)
    {
        var files = new List<string>();
        string? json = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--json" && i + 1 < args.Length) json = args[++i];
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"unknown option '{args[i]}'");
            else files.Add(args[i]);
        }
        if (files.Count < 2) throw new ArgumentException("joint needs at least two result JSON files");
        var sessions = new List<JointFit.Session>();
        uint total = 0;
        foreach (string file in files)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            if (total == 0) total = root.GetProperty("totalSectors").GetUInt32();
            var points = new List<CalibrationPoint>();
            foreach (var p in root.GetProperty("points").EnumerateArray())
                points.Add(new CalibrationPoint(p.GetProperty("lba").GetUInt32(),
                    p.GetProperty("radiusMm").GetDouble(), p.GetProperty("weight").GetDouble()));
            sessions.Add(new JointFit.Session(Path.GetFileNameWithoutExtension(file), points));
        }
        var profile = DiscProfile.BluRay(total);
        var result = JointFit.Run(sessions, profile);
        Console.WriteLine($"joint: inner={result.InnerMm:F4} outer={result.OuterMm:F4} " +
                          $"pitch={result.PitchUm:F4} rms={result.RmsMm:F4} mm");
        foreach (var s in result.Sessions)
            Console.WriteLine($"  {s.Name}: scale={s.Scale:F6} offset={s.OffsetUm:+0.000;-0.000} um " +
                              $"rms={s.RmsMm:F4} mm n={s.Points}");
        if (json is not null)
        {
            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            File.WriteAllText(json, JsonSerializer.Serialize(result, options));
            Console.WriteLine("wrote " + json);
        }
        return 0;
    }


    private static int AngleProbe(string[] args)
    {
        string? drive = null;
        double frac = 0.5;
        uint absoluteLba = 0;
        int angles = 12, reps = 4, timeoutSeconds = 5, spacing = 0;
        bool useAbsolute = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--lba-frac" when i + 1 < args.Length: frac = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--lba" when i + 1 < args.Length: { absoluteLba = uint.Parse(args[++i]); useAbsolute = true; break; }
                case "--angles" when i + 1 < args.Length: angles = Math.Max(3, int.Parse(args[++i])); break;
                case "--reps" when i + 1 < args.Length: reps = Math.Max(1, int.Parse(args[++i])); break;
                case "--timeout" when i + 1 < args.Length: timeoutSeconds = int.Parse(args[++i]); break;
                case "--spacing" when i + 1 < args.Length: spacing = int.Parse(args[++i]); break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        SptiDrive.TimeoutSeconds = Math.Clamp(timeoutSeconds, 1, 120);
        using var reader = SptiDrive.Open(drive);
        var profile = DiscProfile.BluRay(reader.Capacity);
        uint lba = useAbsolute ? absoluteLba : (uint)(profile.TotalSectors * frac);
        lba = lba / 32 * 32;
        double radius = Math.Sqrt(24 * 24 + 0.00032 * lba * 2.23997 / Math.PI);
        double sectorsPerTurn = 2 * Math.PI * radius / (profile.SectorBits * profile.BitMm);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"lba={lba} radius={radius:F3} mm turn={sectorsPerTurn:F1} sectors timeout={timeoutSeconds}s"));
        Console.WriteLine("angleDeg,probeLba,success,attempts,medianMs");
        for (int k = 0; k < angles; k++)
        {
            uint probe = lba + (uint)Math.Round(k * sectorsPerTurn / angles);
            int ok = 0;
            var durations = new List<double>();
            for (int r = 0; r < reps; r++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool success = reader.TryRead(probe, out _, out _);
                if (success && spacing > 0) success = reader.TryRead(probe + (uint)spacing, out _, out _);
                watch.Stop();
                if (success) { ok++; durations.Add(watch.Elapsed.TotalMilliseconds); }
            }
            durations.Sort();
            double median = durations.Count == 0 ? double.NaN : durations[durations.Count / 2];
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{360.0 * k / angles:F1},{probe},{ok},{reps},{median:F2}"));
        }
        return 0;
    }

    private static int Harmonics(string[] args)
    {
        string? drive = null, json = null;
        int count = 64, gapMs = 10;
        var radii = new List<double> { 26, 29, 32, 36, 39, 43, 46, 50, 53, 57 };
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--radii" when i + 1 < args.Length: radii = args[++i].Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList(); break;
                case "--count" when i + 1 < args.Length: count = int.Parse(args[++i]); break;
                case "--gap-ms" when i + 1 < args.Length: gapMs = int.Parse(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        using var reader = SptiDrive.Open(drive);
        var profile = DiscProfile.BluRay(reader.Capacity);
        var rows = new List<object>();
        foreach (double radius in radii)
        {
            double fraction = (radius * radius - 24.0 * 24.0) / (58.0 * 58.0 - 24.0 * 24.0);
            uint lba = (uint)(profile.TotalSectors * fraction);
            lba = lba / 32 * 32;
            var harmonics = PeriodDiagnostics.Harmonics(reader, profile, lba, count, 0.635 * radius, gapMs);
            Console.WriteLine($"== {radius:F2} mm");
            foreach (var harmonic in harmonics)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  1/{harmonic.Ratio}: nominal {harmonic.NominalPeriodMs:F4} ms power {harmonic.Power:F4}; best {harmonic.BestPeriodMs:F4} ms power {harmonic.BestPower:F4}"));
                rows.Add(new { radiusMm = radius, ratio = harmonic.Ratio,
                    nominalPeriodMs = harmonic.NominalPeriodMs, power = harmonic.Power,
                    bestPeriodMs = harmonic.BestPeriodMs, bestPower = harmonic.BestPower });
            }
        }
        if (json is not null)
        {
            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            File.WriteAllText(json, JsonSerializer.Serialize(rows, options));
            Console.WriteLine("wrote " + json);
        }
        return 0;
    }

    private static int Zones(string[] args)
    {
        string? drive = null, json = null;
        int samples = 10, count = 32, gapMs = 10;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--samples" when i + 1 < args.Length: samples = int.Parse(args[++i]); break;
                case "--count" when i + 1 < args.Length: count = int.Parse(args[++i]); break;
                case "--gap-ms" when i + 1 < args.Length: gapMs = int.Parse(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        using var reader = SptiDrive.Open(drive);
        var profile = DiscProfile.BluRay(reader.Capacity);
        var probes = new List<SpeedZones.Sample>(samples);
        for (int i = 0; i < samples; i++)
        {
            double radius = 26 + (57 - 26) * i / Math.Max(1, samples - 1);
            double fraction = (radius * radius - 24.0 * 24.0) / (58.0 * 58.0 - 24.0 * 24.0);
            uint lba = (uint)(profile.TotalSectors * fraction);
            lba = lba / 32 * 32;
            double expectedPeriodMs = 0.635 * radius;
            var probe = PeriodDiagnostics.Run(reader, profile, lba, count, gapMs, expectedPeriodMs: expectedPeriodMs);
            probes.Add(new SpeedZones.Sample(radius, probe.FullPeriodMs, probe.Coherence));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{radius:F2} mm: {probe.FullPeriodMs:F4} ms coherence {probe.Coherence:F3}"));
        }
        var map = SpeedZones.Detect(probes);
        Console.WriteLine(SpeedZones.Describe(map));
        if (json is not null)
        {
            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            File.WriteAllText(json, JsonSerializer.Serialize(map, options));
            Console.WriteLine("wrote " + json);
        }
        return 0;
    }

    private static int PeriodDiag(string[] args)
    {
        string? drive = null;
        double frac = 0.05;
        int count = 32, reps = 10, gapMs = 10;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--lba-frac" when i + 1 < args.Length: frac = double.Parse(args[++i]); break;
                case "--count" when i + 1 < args.Length: count = int.Parse(args[++i]); break;
                case "--reps" when i + 1 < args.Length: reps = int.Parse(args[++i]); break;
                case "--gap-ms" when i + 1 < args.Length: gapMs = int.Parse(args[++i]); break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        using var reader = SptiDrive.Open(drive);
        var profile = DiscProfile.BluRay(reader.Capacity);
        uint lba = (uint)(profile.TotalSectors * frac);
        lba = lba / 32 * 32;
        Console.WriteLine("rep,fullMs,firstHalfMs,secondHalfMs,coherence,spanMs,samples");
        for (int r = 0; r < reps; r++)
        {
            var probe = PeriodDiagnostics.Run(reader, profile, lba, count, gapMs);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{r},{probe.FullPeriodMs:F5},{probe.FirstHalfMs:F5},{probe.SecondHalfMs:F5}," +
                $"{probe.Coherence:F3},{probe.SpanMs:F1},{probe.Samples}"));
        }
        return 0;
    }


    private static int PipelineCommand(string[] args)
    {
        string? drive = null, outputDir = null;
        var profile = Pipeline.Profile.Best;
        string stage = "all";
        bool dryRun = false;
        string? zoneMap = null;
        double periodPrior = 0;
    double minFrac = 0.02;
    double pointTimeout = 0;
    int chunkPoints = 0;
    double cooldown = 0;
        List<double>? states = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--profile" when i + 1 < args.Length: profile = Enum.Parse<Pipeline.Profile>(args[++i], true); break;
                case "--output-dir" when i + 1 < args.Length: outputDir = args[++i]; break;
                case "--stage" when i + 1 < args.Length: stage = args[++i].ToLowerInvariant(); break;
                case "--dry-run": dryRun = true; break;
                case "--zone-map" when i + 1 < args.Length: zoneMap = args[++i]; break;
                case "--period-prior" when i + 1 < args.Length: periodPrior = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--min-frac" when i + 1 < args.Length: minFrac = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--point-timeout" when i + 1 < args.Length: pointTimeout = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--chunk-points" when i + 1 < args.Length: chunkPoints = int.Parse(args[++i]); break;
            case "--cooldown" when i + 1 < args.Length: cooldown = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--period-states" when i + 1 < args.Length:
                    states = args[++i].Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList();
                    break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        if (stage is not ("all" or "geo" or "band" or "stats")) throw new ArgumentException("--stage must be all|geo|band|stats");
        outputDir ??= Path.Combine("runs", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        List<double>? boundaries = null;
        if (zoneMap is not null)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(zoneMap));
            if (document.RootElement.TryGetProperty("boundaries", out JsonElement items))
                boundaries = items.EnumerateArray().Select(value => value.GetDouble()).ToList();
        }
        return Pipeline.Run(profile, drive, outputDir, states, stage, dryRun, boundaries, periodPrior);
    }

    private static void WriteDis(CalibrationResult result, DiscProfile profile,
        string? fragment, string? merge, CubicMode cubicMode = CubicMode.Zero,
        CubicReport.Result? cubicReport = null)
    {
        if (fragment is null && merge is null) return;
        var preset = DisPreset.CreatePreset(result, profile, cubicMode: cubicMode, cubicReport: cubicReport);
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
        Console.WriteLine($"se(inner)={result.InnerStdErrMm:F5} mm se(outer)={result.OuterStdErrMm:F5} mm " +
                          $"chi2/dof={result.ReducedChiSquare:F2} unweightedRms={result.UnweightedRmsMm:F4} mm");
        if (result.Cubic is { } fit)
            Console.WriteLine($"cubic: inner={fit.InnerMm:F4} outer={fit.OuterMm:F4} " +
                              $"c1={fit.Linear:E4} c2={fit.Quadratic:E4} c3={fit.Cubic:E4} rms={fit.RmsMm:F4} mm");
    }

    private static void WriteJson(CalibrationResult result, DiscProfile profile, string path, ScaleCheck.Result? scaleCheck = null)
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
            innerStdErrMm = result.InnerStdErrMm,
            outerStdErrMm = result.OuterStdErrMm,
            reducedChiSquare = result.ReducedChiSquare,
            unweightedRmsMm = result.UnweightedRmsMm,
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
            scaleCheck = scaleCheck is { } scale ? new
            {
                expectedInnerMm = scale.ExpectedInnerMm,
                expectedOuterMm = scale.ExpectedOuterMm,
                expectedPitchUm = scale.ExpectedPitchUm,
                impliedInnerScale = scale.ImpliedInnerScale,
                impliedOuterScale = scale.ImpliedOuterScale,
                impliedPitchScale = scale.ImpliedPitchScale,
                declaredCapacityScale = scale.ImpliedCapacityScale,
                tolerance = scale.Tolerance,
                consistent = scale.Consistent,
                message = scale.Message,
            } : null,
            points = result.Points.Select(p => new { lba = p.Lba, radiusMm = p.RadiusMm, weight = p.Weight }),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("wrote " + path);
    }

    private static int AnalyzeCommand(string[] args)
    {
        var files = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        string? json = null;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--json" && i + 1 < args.Length) json = args[i + 1];
        if (files.Count == 0) throw new ArgumentException("analyze needs at least one result JSON");
        var result = Analyze.Run(files);
        Console.Write(Analyze.Render(result));
        if (json is not null)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            File.WriteAllText(json, JsonSerializer.Serialize(result, options));
            Console.WriteLine("wrote " + json);
        }
        return 0;
    }

    private static int Info(string[] args)
    {
        string? drive = null, json = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        using var reader = SptiDrive.Open(drive);
        var info = DriveInfo.Read(reader, line => Console.WriteLine("  " + line));
        Console.WriteLine($"vendor={info.Vendor} product={info.Product} rev={info.Revision} " +
                          $"profile=0x{info.CurrentProfile:X4} fua={info.SupportsFua} sectors={info.TotalSectors}");
        foreach (var structure in info.Structures)
            Console.WriteLine($"  {structure.Name}: {structure.Length} bytes sha256={structure.Sha256}");
        if (json is not null)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            File.WriteAllText(json, JsonSerializer.Serialize(info, options));
            Console.WriteLine("wrote " + json);
        }
        return 0;
    }

    private static int Band(string[] args)
    {
        string? drive = null, json = null, csv = null, label = "";
        int bands = 20, length = 100_000, chunk = 32, speed = 0, gapMs = 0;
        double innerMm = 24.0, outerMm = 58.0, periodScale = 1.0;
        double? fixedPeriodMs = null;
        List<double>? periodStates = null;
        bool periodAuto = false;
    bool periodAtStart = false;
    double periodSlope = 0;
        string? cubicModel = null;
    string? radiusModelPath = null;
        var bandExclude = new List<(uint Start, uint End)>();
        double start = 0.02, end = 0.92;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drive" when i + 1 < args.Length: drive = args[++i]; break;
                case "--bands" when i + 1 < args.Length: bands = int.Parse(args[++i]); break;
                case "--length" when i + 1 < args.Length: length = int.Parse(args[++i]); break;
                case "--chunk" when i + 1 < args.Length: chunk = int.Parse(args[++i]); break;
                case "--start-frac" when i + 1 < args.Length: start = double.Parse(args[++i]); break;
                case "--end-frac" when i + 1 < args.Length: end = double.Parse(args[++i]); break;
                case "--speed" when i + 1 < args.Length: speed = int.Parse(args[++i]); break;
                case "--gap-ms" when i + 1 < args.Length: gapMs = int.Parse(args[++i]); break;
                case "--exclude-lba" when i + 1 < args.Length:
                {
                    var parts = args[++i].Split('-');
                    if (parts.Length == 2) bandExclude.Add((uint.Parse(parts[0]), uint.Parse(parts[1])));
                    break;
                }
                case "--inner" when i + 1 < args.Length: innerMm = double.Parse(args[++i]); break;
                case "--outer" when i + 1 < args.Length: outerMm = double.Parse(args[++i]); break;
                case "--period-scale" when i + 1 < args.Length: periodScale = double.Parse(args[++i]); break;
                case "--cubic-model" when i + 1 < args.Length: cubicModel = args[++i]; break;
                case "--radius-model" when i + 1 < args.Length: radiusModelPath = args[++i]; break;
                case "--fixed-period-ms" when i + 1 < args.Length: fixedPeriodMs = double.Parse(args[++i]); break;
                case "--period-auto": periodAuto = true; break;
                case "--period-at-start": periodAtStart = true; break;
                case "--period-slope" when i + 1 < args.Length: periodSlope = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--period-states" when i + 1 < args.Length:
                    periodStates = args[++i].Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList();
                    break;
                case "--label" when i + 1 < args.Length: label = args[++i]; break;
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
                case "--csv" when i + 1 < args.Length: csv = args[++i]; break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (drive is null) throw new ArgumentException("--drive is required");
        using var reader = SptiDrive.Open(drive);
        if (speed > 0 && !reader.SetSpeed((ushort)speed))
            Console.Error.WriteLine($"warning: SET CD SPEED {speed} kB/s failed (status {reader.LastStatus})");
        var profile = DiscProfile.BluRay(reader.Capacity);
        Func<double, double>? radiusModel = null;
        if (radiusModelPath is not null)
        {
            using var modelDoc = JsonDocument.Parse(File.ReadAllText(radiusModelPath));
            var root = modelDoc.RootElement;
            double ri = root.GetProperty("innerRadiusMm").GetDouble();
            double ro = root.GetProperty("outerRadiusMm").GetDouble();
            double sectorArc = profile.SectorBits * profile.BitMm;
            var spiral = SpiralGeometry.Create(ri, ro, profile.TotalSectors * sectorArc, 0, 0, 0);
            radiusModel = lba => spiral.RadiusAtArcLength(Math.Min(spiral.TrackLengthMm, lba * sectorArc));
            Console.WriteLine($"using radius model: ri={ri:F4} ro={ro:F4}");
        }
        else if (cubicModel is not null)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(cubicModel));
            var c = document.RootElement.GetProperty("cubic");
            double ci = c.GetProperty("innerRadiusMm").GetDouble();
            double co = c.GetProperty("outerRadiusMm").GetDouble();
            double Read(string primary, string fallback)
                => c.TryGetProperty(primary, out var value) ? value.GetDouble()
                   : c.GetProperty(fallback).GetDouble();
            double c1 = Read("pitchLinear", "linear");
            double c2 = Read("pitchQuadratic", "quadratic");
            double c3 = Read("pitchCubic", "cubic");
            double sectorArc = profile.SectorBits * profile.BitMm;
            var spiral = SpiralGeometry.Create(ci, co, profile.TotalSectors * sectorArc, c1, c2, c3);
            radiusModel = lba => spiral.RadiusAtArcLength(Math.Min(spiral.TrackLengthMm, lba * sectorArc));
            Console.WriteLine($"using cubic model: ri={ci:F4} ro={co:F4} c=({c1:E2},{c2:E2},{c3:E2})");
        }
        var result = BandScan.Run(reader, profile, bands, length, chunk, start, end, speed, label, gapMs, innerMm, outerMm, periodScale, radiusModel, fixedPeriodMs, periodStates, periodAuto, periodAtStart, periodSlope, bandExclude,
            line => Console.WriteLine("  " + line));
        Console.WriteLine($"bands={result.Bands.Count} rejected={result.RejectedBands} " +
                          $"meanResidual={result.MeanResidualTurns:F4} turns " +
                          $"maxAbs={result.MaxAbsResidualTurns:F4} meanRadiusDelta={result.MeanRadiusDeltaMm:F4} mm " +
                          $"maxAbs={result.MaxAbsRadiusDeltaMm:F4} mm");
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        if (json is not null)
        {
            File.WriteAllText(json, JsonSerializer.Serialize(result, options));
            Console.WriteLine("wrote " + json);
        }
        if (csv is not null)
        {
            using var writer = new StreamWriter(csv);
            writer.WriteLine("startLba,endLba,chunks,failures,periodStartMs,periodEndMs,periodFitRmsPercent,meanChunkMs,measuredTurns,modelTurns,residualTurns,measuredRadiusMm,modelRadiusMm,retried,endPeriodMs,periodDriftPercent,switches,repaired,statesMs");
            foreach (var band in result.Bands)
                writer.WriteLine($"{band.StartLba},{band.EndLba},{band.Chunks},{band.Failures},{band.PeriodStartMs:F4},{band.PeriodEndMs:F4},{band.PeriodFitRmsPercent:F3},{band.MeanChunkMs:F5},{band.MeasuredTurns:F6},{band.ModelTurns:F6},{band.ResidualTurns:F6},{band.MeasuredRadiusMm:F6},{band.ModelRadiusMm:F6},{band.Retried},{(band.EndPeriodMs is { } ep ? ep.ToString("F4", CultureInfo.InvariantCulture) : "")},{(band.PeriodDriftPercent is { } pd ? pd.ToString("F4", CultureInfo.InvariantCulture) : "")},{band.Switches},{band.Repaired},{string.Join(";", band.StatesMs.Select(v => v.ToString("F6", CultureInfo.InvariantCulture)))}");
            Console.WriteLine("wrote " + csv);
        }
        return 0;
    }

    private static int Compare(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("compare needs two band JSON files");
        using var a = JsonDocument.Parse(File.ReadAllText(args[0]));
        using var b = JsonDocument.Parse(File.ReadAllText(args[1]));
        static double Value(JsonDocument doc, string name)
            => doc.RootElement.TryGetProperty(name, out var value) ? value.GetDouble() : double.NaN;
        static string Label(JsonDocument doc, string fallback)
            => doc.RootElement.TryGetProperty("label", out var value) && !string.IsNullOrEmpty(value.GetString())
                ? value.GetString()! : fallback;
        double ar = Value(a, "meanResidualTurns"), br = Value(b, "meanResidualTurns");
        double ad = Value(a, "meanRadiusDeltaMm"), bd = Value(b, "meanRadiusDeltaMm");
        Console.WriteLine($"A={Label(a, args[0])}: residual={ar:F4} turns radiusDelta={ad:F4} mm");
        Console.WriteLine($"B={Label(b, args[1])}: residual={br:F4} turns radiusDelta={bd:F4} mm");
        Console.WriteLine($"delta: residual={br - ar:+0.0000;-0.0000} turns, radius={bd - ad:+0.0000;-0.0000} mm");
        if (Math.Abs(bd - ad) > 0.005)
            Console.WriteLine("interpretation: radius changes with the condition -> completion-latency/systematic bias");
        else
            Console.WriteLine("interpretation: radius stable -> difference is winding/geometry, not latency");
        return 0;
    }

    private static void WriteCsv(CalibrationResult result, string path)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("lba,radius_mm,weight,period_ms,usable_angles,dropped_angles,elapsed_ms");
        foreach (var point in result.Points)
            writer.WriteLine($"{point.Lba},{point.RadiusMm:F9},{point.Weight:F12}," +
                $"{point.PeriodMs:F5},{point.UsableAngles},{point.DroppedAngles},{point.ElapsedMs:F1}");
        Console.WriteLine("wrote " + path);
    }
}
