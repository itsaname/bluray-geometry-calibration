namespace BluRayGeometryCalibration;

/// <summary>Dependency-free self-test used by CI and `bluray-geometry-calibration selftest`.</summary>
public static class SelfTest
{
    public static int Run()
    {
        int passed = 0, failed = 0;

        void Check(string name, bool condition)
        {
            if (condition) { passed++; }
            else { failed++; Console.Error.WriteLine("FAIL " + name); }
        }

        // Circular statistics.
        var phases = new List<double> { 28, 31, 29, 30, 32, 30, 29, 31 };
        var stats = PhaseMath.Stats(phases);
        Check("circular mean", Math.Abs(stats.MeanDeg - 30) < 0.5);
        Check("circular coherence", stats.Coherence > 0.99);

        var trimmed = PhaseMath.StatsTrimmed([30, 31, 29, 30, 30, 31, 200, 29, 30, 31]);
        Check("trimmed mean rejects outlier", Math.Abs(trimmed.MeanDeg - 30) < 1.0);

        // Period estimation from synthetic completion times.
        const double periodNs = 20_000_000;
        var random = new Random(1234);
        var times = new List<double>();
        for (int i = 0; i < 200; i++)
        {
            double turn = i * periodNs + random.NextDouble() * 200_000 - 100_000;
            times.Add(500_000_000 + turn);
        }
        var fit = PhaseMath.EstimatePeriod(times, 2e6, 120e6);

        Check("period estimate", Math.Abs(fit.PeriodNs - periodNs) / periodNs < 2e-4);

        // P vs 2P alias: samples every other turn also fold at 2P. The diff phases must
        // resolve the true period.
        var aliasTimes = Enumerable.Range(0, 12).Select(k => 500_000_000.0 + k * 20_000_000).ToList();
        const double expectedTheta = 1.2;
        var aliasDiffs = Enumerable.Range(0, 12)
            .Select(k => (expectedTheta / (2 * Math.PI) + k) * 10_000_000).ToList();
        var alias = PhaseMath.EstimatePeriod(aliasTimes, 2e6, 120e6);
        double resolved = SlopeCalibration.ChoosePeriod(alias.PeriodNs, alias.Coherence,
            aliasTimes, aliasDiffs, expectedTheta, allowRecovery: true);
        Check("period alias resolved with recovery", Math.Abs(resolved - 10_000_000) / 10_000_000 < 0.02);
        double strict = SlopeCalibration.ChoosePeriod(alias.PeriodNs, alias.Coherence,
            aliasTimes, aliasDiffs, expectedTheta);
        Check("period 5x rejected without recovery", double.IsNaN(strict));

        // Same alias at a fast-drive period (5.1 ms, samples every 10.2 ms).
        var fastTimes = Enumerable.Range(0, 12).Select(k => 500_000_000.0 + k * 10_200_000).ToList();
        var fastDiffs = Enumerable.Range(0, 12)
            .Select(k => (expectedTheta / (2 * Math.PI) + k) * 5_100_000).ToList();
        var fastAlias = PhaseMath.EstimatePeriod(fastTimes, 2e6, 120e6);
        double fastResolved = SlopeCalibration.ChoosePeriod(fastAlias.PeriodNs, fastAlias.Coherence,
            fastTimes, fastDiffs, expectedTheta);
        Check("fast period alias resolved", Math.Abs(fastResolved - 5_100_000) / 5_100_000 < 0.02);

        // Explicit narrow-pulse train: all completions cluster near one phase per
        // revolution, so P/8 is highly coherent. The default path must drop it; the
        // recovery path with an independent period prior may select P.
        const double narrowP = 10_000_000;
        var narrowRandom = new Random(777);
        var narrowTimes = Enumerable.Range(0, 24)
            .Select(k => 500_000_000.0 + k * narrowP + (narrowRandom.NextDouble() - 0.5) * 0.01 * narrowP).ToList();
        var narrowDiffs = Enumerable.Range(0, 24)
            .Select(k => (1.1 / (2 * Math.PI) + k) * narrowP).ToList();
        double narrowStrict = SlopeCalibration.ChoosePeriod(narrowP / 8, 0.999, narrowTimes, narrowDiffs, 1.1,
            expectedPeriodMs: narrowP / 1e6);
        double narrowRecovered = SlopeCalibration.ChoosePeriod(narrowP / 8, 0.999, narrowTimes, narrowDiffs, 1.1,
            allowRecovery: true, expectedPeriodMs: narrowP / 1e6);
        Check("narrow pulse strict rejects", double.IsNaN(narrowStrict));
        Check("narrow pulse recovery", Math.Abs(narrowRecovered - narrowP) / narrowP < 0.01);

        // Monte Carlo for the 8x low-lock recovery path: base period is P/8, the true
        // period is P, and the completion-time differences carry the true theta. The
        // default path must reject; the recovery path may select P but should not select
        // an unrelated period.
        int recovered = 0, falseRecovery = 0, rejectedStrict = 0;
        var mcRandom = new Random(12345);
        const double trueP = 10_000_000;
        for (int trial = 0; trial < 200; trial++)
        {
            double theta = 0.2 + mcRandom.NextDouble() * 2.6;
            var mcTimes = Enumerable.Range(0, 16)
                .Select(k => 500_000_000.0 + k * trueP + (mcRandom.NextDouble() - 0.5) * 0.002 * trueP).ToList();
            var mcDiffs = Enumerable.Range(0, 16)
                .Select(k => (theta / (2 * Math.PI) + k) * trueP + (mcRandom.NextDouble() - 0.5) * 0.002 * trueP).ToList();
            double strictMc = SlopeCalibration.ChoosePeriod(trueP / 8, 0.999, mcTimes, mcDiffs, theta, expectedPeriodMs: trueP / 1e6);
            if (double.IsNaN(strictMc)) rejectedStrict++;
            double got = SlopeCalibration.ChoosePeriod(trueP / 8, 0.999, mcTimes, mcDiffs, theta, allowRecovery: true, expectedPeriodMs: trueP / 1e6);
            if (Math.Abs(got - trueP) / trueP < 0.01) recovered++;
            else if (double.IsFinite(got)) falseRecovery++;
        }
        Check("8x recovery strict rejects", rejectedStrict == 200);
        Console.WriteLine($"8x recovery: recovered={recovered}/200 false={falseRecovery} strictRejected={rejectedStrict}");
        Check("8x recovery rate", recovered >= 190);
        Check("8x false recovery", falseRecovery <= 5);

        // Spiral endpoints and monotonicity.
        var spiral = SpiralGeometry.Create(24, 58, 27_000, 0, 0, 0);
        Check("spiral inner", Math.Abs(spiral.RadiusAtArcLength(0) - 24) < 1e-9);
        Check("spiral outer", Math.Abs(spiral.RadiusAtArcLength(27_000) - 58) < 1e-9);
        Check("spiral monotonic", spiral.RadiusAtArcLength(13_500) is > 30 and < 50);

        // Cubic geometry: recover a known quadratic/cubic shape from exact samples.
        var profile = DiscProfile.BluRay(12_219_392);
        double profileLength = profile.TotalSectors * profile.SectorBits * profile.BitMm;
        var truth = SpiralGeometry.Create(24, 58, profileLength, 2e-4, -1e-4, 5e-5);
        var samples = new List<CalibrationPoint>();
        for (int i = 0; i <= 40; i++)
        {
            uint lba = (uint)(12_219_392.0 * i / 40);
            double radius = truth.RadiusAtArcLength(lba / 12_219_392.0 * profileLength);
            samples.Add(new CalibrationPoint(lba, radius, 1));
        }
        var fitted = CubicPitchFit.FitPoints(samples, profile);
        Check("cubic inner recovery", Math.Abs(fitted.InnerMm - 24) < 0.05);
        Check("cubic outer recovery", Math.Abs(fitted.OuterMm - 58) < 0.05);
        Check("cubic c1 recovery", Math.Abs(fitted.Linear - 2e-4) < 1e-4);
        Check("cubic c2 recovery", Math.Abs(fitted.Quadratic + 1e-4) < 1e-4);
        Check("cubic c3 recovery", Math.Abs(fitted.Cubic - 5e-5) < 1e-4);
        Check("cubic residual", fitted.RmsMm < 0.02);

        // Robust linear fit must ignore one gross outlier.
        var robust = new List<CalibrationPoint>();
        double a = 24.0 * 24.0, b = (58.0 * 58.0 - 24.0 * 24.0) / profile.TotalSectors;
        for (int i = 0; i < 20; i++)
        {
            uint lba = (uint)(profile.TotalSectors * (0.03 + 0.9 * i / 19.0));
            double radius = Math.Sqrt(a + b * lba) + (i == 7 ? 0.4 : 0.0);
            robust.Add(new CalibrationPoint(lba, radius, 1));
        }
        var robustResult = SlopeCalibration.FitPoints(robust, profile);
        Check("robust inner", Math.Abs(robustResult.InnerRadiusMm - 24) < 0.01);
        Check("robust outer", Math.Abs(robustResult.OuterRadiusMm - 58) < 0.01);

        // Several moderate outliers must be removed, not retained by an inflated 3-sigma cut.
        var many = new List<CalibrationPoint>();
        for (int i = 0; i < 20; i++)
        {
            uint lba = (uint)(profile.TotalSectors * (0.03 + 0.9 * i / 19.0));
            double radius = Math.Sqrt(a + b * lba) + (i is 4 or 9 or 15 ? 0.4 : 0.0);
            many.Add(new CalibrationPoint(lba, radius, 1));
        }
        var manyResult = SlopeCalibration.FitPoints(many, profile);
        Check("multiple outliers rejected", Math.Abs(manyResult.InnerRadiusMm - 24) < 0.02);


        // Fisher design: the longest spacing below the wrap gate wins, and combining spacings
        // adds information (sum of D^2) rather than replacing it.
        var innerSpacings = FisherDesign.Choose(25.0, profile, 1);
        Check("fisher inner 32", innerSpacings[0] == 32);
        var outerSpacings = FisherDesign.Choose(50.0, profile, 3);
        Check("fisher outer long", outerSpacings[0] >= 64);
        Check("fisher combines", FisherDesign.Candidates(50.0, profile).Sum(p => p.RelativeInformation)
            > Math.Pow(outerSpacings[0], 2));

        // Viterbi integer unwrap: one +1-turn outlier must be absorbed, not propagated.
        var raw = new double[100];
        var expected = new double[100];
        for (int i = 0; i < raw.Length; i++) { expected[i] = 0.4; raw[i] = 0.4; }
        raw[50] = 1.4;
        var unwrapped = ViterbiUnwrap.Unwrap(raw, expected);
        Check("viterbi turns", Math.Abs(unwrapped.Turns - 40.0) < 0.05);

        // Shape-constrained profile: negative local slopes are projected away.
        var monotonePoints = new List<CalibrationPoint>();
        for (int i = 0; i < 30; i++)
        {
            uint lba = (uint)(profile.TotalSectors * (0.03 + 0.9 * i / 29.0));
            double radius = Math.Sqrt(a + b * lba) + (i % 5 == 0 ? -0.02 : 0.02);
            monotonePoints.Add(new CalibrationPoint(lba, radius, 1));
        }
        var monotone = PitchProfile.Run(monotonePoints, profile, monotone: true);
        Check("monotone pitch nonnegative", monotone.Profile.All(p => p.PitchUm >= 0));
        Check("monotone profile finite", monotone.Profile.All(p => double.IsFinite(p.PitchUm)));

        // Bootstrap CI must cover the fit and report a finite interval.
        var ci = BootstrapCI.Run(robust, profile, reps: 60);
        Check("bootstrap covers inner", ci.Inner.Low <= 24.0 && ci.Inner.High >= 24.0);
        Check("bootstrap ordered", ci.Outer.Low <= ci.Outer.High);

        // Joint fit: recover common geometry from sessions with opposite scale/offset.
        var sessionA = new List<CalibrationPoint>();
        var sessionB = new List<CalibrationPoint>();
        for (int i = 0; i < 30; i++)
        {
            uint lba = (uint)(profile.TotalSectors * (0.03 + 0.9 * i / 29.0));
            double radius = Math.Sqrt(a + b * lba);
            sessionA.Add(new CalibrationPoint(lba, radius * 1.001 + 0.01, 1));
            sessionB.Add(new CalibrationPoint(lba, radius * 0.999 - 0.01, 1));
        }
        var joint = JointFit.Run(new[]
        {
            new JointFit.Session("A", sessionA),
            new JointFit.Session("B", sessionB),
        }, profile);
        Check("joint inner", Math.Abs(joint.InnerMm - 24.0) < 0.02);
        Check("joint outer", Math.Abs(joint.OuterMm - 58.0) < 0.02);
        Check("joint offsets", joint.Sessions[0].OffsetUm > 0 && joint.Sessions[1].OffsetUm < 0);

        // Profile likelihood must return an ordered, finite c1 interval.
        var pl = ProfileLikelihood.Run(robust, profile, grid: 5);
        Check("profile c1 finite", double.IsFinite(pl.BestC1));
        Check("profile c1 interval", pl.Low <= pl.High || (double.IsNaN(pl.Low) && double.IsNaN(pl.High)));


        // Switching unwrap: two states, one clean switch, bridged intervals must give the
        // geometric angle for every interval.
        var switchDt = new List<double>();
        var switchTheta = new List<double>();
        for (int i = 0; i < 100; i++)
        {
            double period = i < 50 ? 10e6 : 20e6;
            switchTheta.Add(0.4);
            switchDt.Add(2.4 * period);
        }
        var switched = SwitchingUnwrap.Unwrap(switchDt, switchTheta, new[] { 10e6, 20e6 });
        Check("switching turns", Math.Abs(switched.Turns - 40.0) < 0.1);
        Check("switching switch count", switched.Switches == 1);
        Check("switching repaired", switched.Repaired >= 2);


        // Two-pass discovery: start with only the first state, the long residual run must
        // produce the second state and the switching decode must recover the true winding.
        var discoveryDt = new List<double>();
        var discoveryTheta = new List<double>();
        for (int i = 0; i < 200; i++)
        {
            double theta = 0.3 + 0.1 * (i % 3);
            discoveryTheta.Add(theta);
            discoveryDt.Add((2 + theta) * (i < 100 ? 10e6 : 20e6));
        }
        var discoveredStates = PeriodStateDiscovery.Discover(discoveryDt, discoveryTheta, new[] { 10e6 }, minSegment: 10);
        Check("discovery adds second state", discoveredStates.Count == 2);
        Check("discovery second period", discoveredStates.Any(p => Math.Abs(p / 20e6 - 1) < 0.01));
        var discoveredDecode = SwitchingUnwrap.Unwrap(discoveryDt, discoveryTheta, discoveredStates, minSegment: 10);
        Check("discovery turns", Math.Abs(discoveredDecode.Turns - 80.0) < 0.2);
        Check("discovery switch", discoveredDecode.Switches == 1);

        // A single stable state must not invent a second one.
        var stableDt = Enumerable.Repeat(2.4 * 20e6, 100).ToList();
        var stableTheta = Enumerable.Repeat(0.4, 100).ToList();
        Check("discovery stable", PeriodStateDiscovery.Discover(stableDt, stableTheta, new[] { 20e6 }).Count == 1);


        // Cubic report contract: point estimate, intervals and non-identification flag.
        var cubicReport = CubicReport.Run(robust, profile, bootstrapReps: 30);
        Check("cubic report precision class", cubicReport.PrecisionClass == "~1e-3");
        Check("cubic report diagnostic", cubicReport.DiagnosticOnly);
        Check("cubic report interval ordered", cubicReport.ProfileC1.Low <= cubicReport.ProfileC1.High
            || (double.IsNaN(cubicReport.ProfileC1.Low) && double.IsNaN(cubicReport.ProfileC1.High)));

        // Preset modes: zero must stay zero; fit must carry the fitted coefficients.
        var linearResult = SlopeCalibration.FitPoints(robust, profile);
        var cubicFit = CubicPitchFit.FitPoints(robust, profile);
        var withCubic = linearResult with { Cubic = cubicFit };
        var presetZero = DisPreset.CreatePreset(linearResult, profile);
        Check("preset zero cubic", presetZero["pitchLinear"]!.GetValue<double>() == 0
            && presetZero["pitchCubic"]!.GetValue<double>() == 0);
        var presetFit = DisPreset.CreatePreset(withCubic, profile, cubicMode: CubicMode.Fit);
        Check("preset fit cubic", presetFit["pitchCubic"]!.GetValue<double>() == cubicFit.Cubic);

        // Pipeline planning must be deterministic and stage-filterable.
        var bestSteps = Pipeline.Build(Pipeline.Profile.Best, "E:", "out");
        Check("pipeline best steps", bestSteps.Count == 10);
        Check("pipeline best has two calibrations", bestSteps.Count(s => s.Arguments.StartsWith("calibrate", StringComparison.Ordinal)) == 2);
        var fastSteps = Pipeline.Build(Pipeline.Profile.Fast, "E:", "out", stage: "band");
        Check("pipeline band stage", fastSteps.Count == 1 && fastSteps[0].Arguments.StartsWith("band", StringComparison.Ordinal));


        // Scale consistency: nominal geometry passes; a 1 % pitch/ruler shift fails.
        var scaleOk = ScaleCheck.Run(linearResult, profile);
        Check("scale check nominal", scaleOk.Consistent);
        var shifted = linearResult with
        {
            InnerRadiusMm = linearResult.InnerRadiusMm * 1.01,
            OuterRadiusMm = linearResult.OuterRadiusMm * 1.01,
            PitchUm = linearResult.PitchUm * 1.01,
        };
        var scaleBad = ScaleCheck.Run(shifted, profile);
        Check("scale check 1 percent", !scaleBad.Consistent);
        Check("scale check message", scaleBad.Message.Contains("NOT consistent"));

        Console.WriteLine($"selftest: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

}
