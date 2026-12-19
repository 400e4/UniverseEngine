using System.Collections.Immutable;
using System.Numerics;
using Universe.Core;

namespace Universe.Rendering;

public readonly record struct OverviewRing(double InnerRadius, double OuterRadius, Vector3 Color);

public readonly record struct OverviewBody(StableId Id, string Label, Vector3d Position, double DisplayRadius,
    double DisplayOrbit, Vector3 Color, double MassKg, double RadiusM, double OrbitM, double TemperatureK,
    OverviewRing? Ring);

public sealed record SystemOverview(double Seed, ImmutableArray<OverviewBody> Bodies, double Extent);

public readonly record struct OverviewFrame(SystemOverview System, OverviewCamera Camera, StableId SelectedId);

/// <summary>A camera in illustrative overview units. Relative positions are subtracted in double precision.</summary>
public readonly record struct OverviewCamera(Vector3d Target, double Distance, double Yaw, double Pitch)
{
    private const double VerticalFov = Math.PI / 4;

    public static OverviewCamera Home(SystemOverview scene) => new(default, scene.Extent * 1.85, .18, .72);

    private Vector3d Back => new(Math.Sin(Yaw) * Math.Cos(Pitch), Math.Sin(Pitch), Math.Cos(Yaw) * Math.Cos(Pitch));
    private Vector3d Right => new(Math.Cos(Yaw), 0, -Math.Sin(Yaw));
    public Vector3d Position => Target + Distance * Back;

    public OverviewCamera Rotate(double x, double y) =>
        this with { Yaw = Math.IEEERemainder(Yaw - x * .007, Math.Tau), Pitch = Math.Clamp(Pitch + y * .007, -1.5, 1.5) };

    public OverviewCamera Pan(double x, double y, double viewportHeight)
    {
        double units = 2 * Distance * Math.Tan(VerticalFov / 2) / Math.Max(1, viewportHeight);
        Vector3d up = Vector3d.Cross(Back, Right);
        return this with { Target = Target - (x * units) * Right + (y * units) * up };
    }

    public OverviewCamera Zoom(double steps, double extent) =>
        this with { Distance = Math.Clamp(Distance * Math.Exp(-steps * .14), .25, extent * 15) };

    public OverviewCamera Focus(OverviewBody body) =>
        this with { Target = body.Position, Distance = Math.Max(1, (body.Ring?.OuterRadius ?? body.DisplayRadius) * 6) };

    public Vector3 Relative(Vector3d position)
    {
        var offset = position - Position;
        return new((float)offset.X, (float)offset.Y, (float)offset.Z);
    }

    public Matrix4x4 ViewProjection(double aspect, double extent)
    {
        Vector3d back = Back;
        var view = Matrix4x4.CreateLookAt(Vector3.Zero, new(-(float)back.X, -(float)back.Y, -(float)back.Z),
            Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView((float)VerticalFov, (float)aspect, .02f,
            (float)(Distance + extent * 24));
        projection.M22 = -projection.M22; // A positive Vulkan viewport has +Y down.
        return view * projection;
    }
}
