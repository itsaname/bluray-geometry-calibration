namespace BluRayGeometryCalibration;

/// <summary>
/// Fisher-information design for the paired-probe measurement.
///
/// For a spacing D the expected angle is theta = D*SectorBits*bit/r, and the phase noise
/// sigma_theta = 2*pi*sigma_t/T is proportional to 1/r. Hence theta/sigma_theta is
/// independent of radius and proportional to D: a longer spacing is strictly more informative
/// per read, until the 175-degree wrap gate. The design therefore uses the largest spacings
/// whose angle stays below the gate; combining several spacings adds their information
/// (32^2 + 64^2 + 96^2 instead of only 64^2).
/// </summary>
public static class FisherDesign
{
    public readonly record struct Probe(uint Spacing, double ThetaDeg, double RelativeInformation);

    public static IReadOnlyList<Probe> Candidates(double radiusMm, DiscProfile profile,
        double minThetaDeg = 8, double maxThetaDeg = 175)
    {
        var result = new List<Probe>();
        double sectorArc = profile.SectorBits * profile.BitMm;
        foreach (uint d in new uint[] { 32, 64, 96, 128, 160 })
        {
            double theta = d * sectorArc / radiusMm * 180 / Math.PI;
            if (theta < minThetaDeg || theta > maxThetaDeg) continue;
            result.Add(new Probe(d, theta, d * d));
        }
        return result.OrderByDescending(p => p.RelativeInformation).ToList();
    }

    /// <summary>Largest usable spacing; kept for the legacy single-spacing path.</summary>
    public static uint BestSpacing(double radiusMm, DiscProfile profile)
        => Candidates(radiusMm, profile).FirstOrDefault().Spacing is var s && s != 0 ? s : 32;

    /// <summary>Top-k spacings, longest first. Total information is the sum of D^2.</summary>
    public static IReadOnlyList<uint> Choose(double radiusMm, DiscProfile profile, int count = 2)
        => Candidates(radiusMm, profile).Take(Math.Max(1, count)).Select(p => p.Spacing).ToArray();
}
