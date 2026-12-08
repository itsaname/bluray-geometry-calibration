namespace BluRayGeometryCalibration;

/// <summary>
/// Format-consistency check for the absolute scale. The timing ruler is
/// SectorBits*74.5 nm; a common-mode error scales every radius and the pitch together and is
/// invisible to timing alone. Comparing the measured geometry with the format's nominal values
/// (24/58 mm, 0.32 um pitch, full capacity) can only flag a large inconsistency: it cannot
/// distinguish a wrong ruler from a non-standard disc, so the result is reported as a warning
/// unless `--strict-scale` is used.
/// </summary>
public static class ScaleCheck
{
    public readonly record struct Result(
        double ExpectedInnerMm, double ExpectedOuterMm, double ExpectedPitchUm,
        double ImpliedInnerScale, double ImpliedOuterScale, double ImpliedPitchScale,
        double ImpliedCapacityScale, double Tolerance, bool Consistent, string Message);

    public static Result Run(CalibrationResult result, DiscProfile profile,
        double expectedInnerMm = 24.0, double expectedOuterMm = 58.0,
        double expectedPitchUm = 0.3200, double tolerance = 0.005)
    {
        double inner = result.InnerRadiusMm / expectedInnerMm - 1;
        double outer = result.OuterRadiusMm / expectedOuterMm - 1;
        double pitch = result.PitchUm / expectedPitchUm - 1;
        double capacity = profile.TotalSectors / 12_219_392.0 - 1;
        // Capacity is the declared profile, not a timing measurement, so it is reported but
        // not part of the timing-scale consistency decision.
        bool consistent = Math.Abs(inner) <= tolerance
            && Math.Abs(outer) <= tolerance
            && Math.Abs(pitch) <= tolerance;
        string message = FormattableString.Invariant(
            $"scale: inner {inner * 100:+0.000;-0.000}%, outer {outer * 100:+0.000;-0.000}%, pitch {pitch * 100:+0.000;-0.000}%, declared capacity {capacity * 100:+0.000;-0.000}% (profile, not measured) (tolerance {tolerance * 100:F2}%) -> {(consistent ? "consistent" : "NOT consistent")}; timing-only scale cannot distinguish a wrong ruler from a non-standard disc");
        return new Result(expectedInnerMm, expectedOuterMm, expectedPitchUm,
            inner, outer, pitch, capacity, tolerance, consistent, message);
    }
}
