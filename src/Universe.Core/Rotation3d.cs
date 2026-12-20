namespace Universe.Core;

/// <summary>Right-handed rotation with its axis expressed in the parent basis and angle in radians.</summary>
public readonly struct Rotation3d
{
    private readonly Vector3d _imaginary;
    private readonly double _real;
    private readonly bool _initialized;

    private Rotation3d(Vector3d imaginary, double real) =>
        (_imaginary, _real, _initialized) = (imaginary, real, true);

    private double Real => _initialized ? _real : 1;
    /// <summary>Quaternion components in X, Y, Z, W order for GPU transport.</summary>
    public (double X, double Y, double Z, double W) Components =>
        (_imaginary.X, _imaginary.Y, _imaginary.Z, Real);

    public static Rotation3d Identity => default;

    public static Rotation3d FromAxisAngle(Vector3d axis, double radians)
    {
        double scale = Math.Max(Math.Abs(axis.X), Math.Max(Math.Abs(axis.Y), Math.Abs(axis.Z)));
        if (!double.IsFinite(scale) || scale == 0)
            throw new ArgumentOutOfRangeException(nameof(axis));
        if (!double.IsFinite(radians))
            throw new ArgumentOutOfRangeException(nameof(radians));

        var scaled = new Vector3d(axis.X / scale, axis.Y / scale, axis.Z / scale);
        double length = Math.Sqrt(scaled.X * scaled.X + scaled.Y * scaled.Y + scaled.Z * scaled.Z);
        (double sin, double cos) = Math.SinCos(radians / 2);
        return new((sin / length) * scaled, cos);
    }

    /// <summary>Composes this parent-basis rotation with a local-basis rotation.</summary>
    public Rotation3d Compose(Rotation3d local) => new(
        Real * local._imaginary + local.Real * _imaginary + Vector3d.Cross(_imaginary, local._imaginary),
        Real * local.Real - (_imaginary.X * local._imaginary.X + _imaginary.Y * local._imaginary.Y +
            _imaginary.Z * local._imaginary.Z));

    public Vector3d Apply(Vector3d vector) => Rotate(_imaginary, vector);

    public Vector3d ApplyInverse(Vector3d vector) => Rotate(-1 * _imaginary, vector);

    private Vector3d Rotate(Vector3d imaginary, Vector3d vector)
    {
        Vector3d cross = 2 * Vector3d.Cross(imaginary, vector);
        return vector + Real * cross + Vector3d.Cross(imaginary, cross);
    }
}
