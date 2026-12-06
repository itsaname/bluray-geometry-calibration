namespace BluRayGeometryCalibration;

/// <summary>
/// Spiral with a cubic radial-pitch distribution:
///   dr/dtheta = b * (1 + c1*x + c2*x^2 + c3*x^3),  x = (r - ri) / (ro - ri)
/// b is solved from the physical track length. A precomputed arc-length table gives
/// radius-at-arc in O(log n); this is the model fitted by <see cref="CubicPitchFit"/>.
/// </summary>
public sealed class SpiralGeometry
{
    private const int Nodes = 4096;
    private readonly double[] _radii = new double[Nodes + 1];
    private readonly double[] _arc = new double[Nodes + 1];

    public double InnerRadiusMm { get; }
    public double OuterRadiusMm { get; }
    public double TrackLengthMm { get; }
    public double Linear { get; }
    public double Quadratic { get; }
    public double Cubic { get; }
    public double Growth { get; }

    private SpiralGeometry(double inner, double outer, double trackLength,
        double linear, double quadratic, double cubic, double growth)
    {
        InnerRadiusMm = inner;
        OuterRadiusMm = outer;
        TrackLengthMm = trackLength;
        Linear = linear;
        Quadratic = quadratic;
        Cubic = cubic;
        Growth = growth;
        BuildTable();
    }

    public static SpiralGeometry Create(double innerRadiusMm, double outerRadiusMm,
        double trackLengthMm, double linear = 0, double quadratic = 0, double cubic = 0)
    {
        if (!double.IsFinite(innerRadiusMm) || innerRadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(innerRadiusMm));
        if (!double.IsFinite(outerRadiusMm) || outerRadiusMm <= innerRadiusMm)
            throw new ArgumentOutOfRangeException(nameof(outerRadiusMm));
        if (!double.IsFinite(trackLengthMm) || trackLengthMm <= outerRadiusMm - innerRadiusMm)
            throw new ArgumentOutOfRangeException(nameof(trackLengthMm));
        if (!double.IsFinite(linear) || !double.IsFinite(quadratic) || !double.IsFinite(cubic))
            throw new ArgumentOutOfRangeException(nameof(linear));
        double growth = SolveGrowth(innerRadiusMm, outerRadiusMm, trackLengthMm, linear, quadratic, cubic);
        return new SpiralGeometry(innerRadiusMm, outerRadiusMm, trackLengthMm,
            linear, quadratic, cubic, growth);
    }

    public double ShapeAt(double radius)
    {
        double x = (radius - InnerRadiusMm) / (OuterRadiusMm - InnerRadiusMm);
        return 1 + x * (Linear + x * (Quadratic + x * Cubic));
    }

    public double RadiusAtArcLength(double arcLengthMm)
    {
        if (arcLengthMm <= 0) return InnerRadiusMm;
        if (arcLengthMm >= TrackLengthMm) return OuterRadiusMm;
        int low = 0, high = Nodes;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (_arc[middle] <= arcLengthMm) low = middle; else high = middle;
        }
        double span = _arc[high] - _arc[low];
        double t = span > 0 ? (arcLengthMm - _arc[low]) / span : 0;
        return _radii[low] + (_radii[high] - _radii[low]) * t;
    }

    private void BuildTable()
    {
        double step = (OuterRadiusMm - InnerRadiusMm) / Nodes;
        for (int i = 0; i <= Nodes; i++) _radii[i] = InnerRadiusMm + step * i;
        _arc[0] = 0;
        double previous = Integrand(_radii[0]);
        for (int i = 1; i <= Nodes; i++)
        {
            double current = Integrand(_radii[i]);
            _arc[i] = _arc[i - 1] + 0.5 * (previous + current) * step;
            previous = current;
        }
        // Normalise the last node exactly onto the requested track length.
        double scale = TrackLengthMm / _arc[Nodes];
        for (int i = 1; i <= Nodes; i++) _arc[i] *= scale;
    }

    private double Integrand(double radius)
    {
        double shape = ShapeAt(radius);
        double radial = Growth * shape;
        return Math.Sqrt(radius * radius + radial * radial) / radial;
    }

    private static double SolveGrowth(double inner, double outer, double trackLength,
        double linear, double quadratic, double cubic)
    {
        double low = 1e-12, high = 1e-3;
        double Arc(double b) => TotalArc(inner, outer, linear, quadratic, cubic, b);
        if (Arc(low) < trackLength) throw new ArgumentOutOfRangeException(nameof(trackLength), "Track length too long.");
        while (Arc(high) > trackLength) high *= 2;
        for (int i = 0; i < 90; i++)
        {
            double middle = 0.5 * (low + high);
            if (Arc(middle) > trackLength) low = middle; else high = middle;
        }
        return 0.5 * (low + high);
    }

    private static double TotalArc(double inner, double outer,
        double linear, double quadratic, double cubic, double growth)
    {
        double step = (outer - inner) / Nodes;
        double sum = 0;
        double previous = 0;
        for (int i = 0; i <= Nodes; i++)
        {
            double radius = inner + step * i;
            double x = i == Nodes ? 1 : (radius - inner) / (outer - inner);
            double shape = 1 + x * (linear + x * (quadratic + x * cubic));
            double radial = growth * shape;
            double value = Math.Sqrt(radius * radius + radial * radial) / radial;
            if (i > 0) sum += 0.5 * (previous + value) * step;
            previous = value;
        }
        return sum;
    }
}
