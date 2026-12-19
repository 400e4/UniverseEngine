namespace Universe.Core;

/// <summary>Double-precision vector. World positions and translations use metres.</summary>
public readonly record struct Vector3d(double X, double Y, double Z)
{
    public static Vector3d operator +(Vector3d left, Vector3d right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    public static Vector3d operator -(Vector3d left, Vector3d right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    public static Vector3d operator *(double scalar, Vector3d vector) =>
        new(scalar * vector.X, scalar * vector.Y, scalar * vector.Z);

    public static Vector3d Cross(Vector3d left, Vector3d right) => new(
        left.Y * right.Z - left.Z * right.Y,
        left.Z * right.X - left.X * right.Z,
        left.X * right.Y - left.Y * right.X);
}
