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
            aliasTimes, aliasDiffs, expectedTheta);
        Check("period alias resolved", Math.Abs(resolved - 10_000_000) / 10_000_000 < 0.02);

        // Same alias at a fast-drive period (5.1 ms, samples every 10.2 ms).
        var fastTimes = Enumerable.Range(0, 12).Select(k => 500_000_000.0 + k * 10_200_000).ToList();
        var fastDiffs = Enumerable.Range(0, 12)
            .Select(k => (expectedTheta / (2 * Math.PI) + k) * 5_100_000).ToList();
        var fastAlias = PhaseMath.EstimatePeriod(fastTimes, 2e6, 120e6);
        double fastResolved = SlopeCalibration.ChoosePeriod(fastAlias.PeriodNs, fastAlias.Coherence,
            fastTimes, fastDiffs, expectedTheta);
        Check("fast period alias resolved", Math.Abs(fastResolved - 5_100_000) / 5_100_000 < 0.02);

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

        Console.WriteLine($"selftest: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

}
