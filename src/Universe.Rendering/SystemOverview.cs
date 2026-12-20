using System.Collections.Immutable;
using System.Numerics;
using Universe.Core;

namespace Universe.Rendering;

public enum OverviewScaleMode { Compressed, Physical }
public enum OverviewPopulationMode { Procedural, Manual }

public sealed record OverviewConfiguration(long Seed, double StellarMassSolar, double MetallicityDex,
    double DiskPercent, double DiskLifetimeMyr, OverviewPopulationMode Population);

public readonly record struct OverviewRing(double InnerRadiusM, double OuterRadiusM,
    double OverviewInnerRadius, double OverviewOuterRadius, Vector3 Color, Vector3d Normal);

/// <summary>A single generated body with untouched physical coordinates and independent presentation coordinates.</summary>
public readonly record struct OverviewBody(StableId Id, string Key, string Label,
    Vector3d PhysicalPosition, Vector3d OverviewPosition, double PhysicalRadiusM, double OverviewRadius,
    Vector3 Color, double MassKg, double RadiusM, double OrbitM, double TemperatureK,
    double RotationPhaseRadians, Vector3d PhysicalLightPosition, Vector3d OverviewLightPosition,
    OverviewRing? Ring)
{
    public SurfaceRenderDescriptor? Surface { get; init; }
    public Rotation3d BodyFixedToWorld { get; init; }
    public bool IsStar => Key is "A" or "B" or "C";
    public Vector3d Position(OverviewScaleMode mode) => mode == OverviewScaleMode.Physical ? PhysicalPosition : OverviewPosition;
    public double DrawRadius(OverviewScaleMode mode) => mode == OverviewScaleMode.Physical ? PhysicalRadiusM : OverviewRadius;
}

/// <summary>Orbit guide elements in the parent's inertial axes, drawn from the supported N2 conic.</summary>
public readonly record struct OverviewOrbitGuide(StableId BodyId, StableId ParentId,
    Vector3d PhysicalParentPosition, Vector3d OverviewParentPosition, KeplerianElements Elements);

/// <summary>Immutable backend-neutral render snapshot at one simulation time.</summary>
public sealed record SystemOverview(OverviewConfiguration Configuration, string Multiplicity,
    ImmutableArray<OverviewBody> Bodies, ImmutableArray<OverviewOrbitGuide> OrbitGuides,
    OverviewScaleMode ScaleMode, double TimeSeconds, double PhysicalExtentM, double OverviewExtent,
    StableId PrimaryStarId)
{
    public double Extent => ScaleMode == OverviewScaleMode.Physical ? PhysicalExtentM : OverviewExtent;
    public bool IsPhysicalScale => ScaleMode == OverviewScaleMode.Physical;
}

public readonly record struct OverviewFrame(SystemOverview System, OverviewCamera Camera, StableId SelectedId,
    bool IsTracking, bool IsPaused, double TimeScale, bool TerrainDiagnostic = false,
    ImmutableArray<SurfacePatch> TerrainPatches = default, int TerrainDebugMode = 0, bool TerrainShaderDiagnostics = false,
    double TerrainCameraClearanceM = double.NaN)
{
    public bool DrawSelectedTerrain => System.IsPhysicalScale && !TerrainPatches.IsDefaultOrEmpty;
}

public readonly record struct SurfacePatch(int Face, int Level, int X, int Y, Vector3d CenterDirection,int StitchEdges);

/// <summary>Backend-neutral resolved N3.1 field values for GPU surface geometry.</summary>
public readonly record struct SurfaceRenderDescriptor(StableId BodyId, int Seed, bool IsGasBody,
    Vector4 SeedRadiusTempWater, Vector4 AirGeoAgeMorph, Vector4 ErosionVolcanicLatitudeSeason,
    Vector4 LapseHeatTidalTilt, Vector4 ReliefCoastMountainValley, int Locked, float IceFraction = 0,
    Vector4 SourceRockColor = default, Vector4 SourceAccentColor = default,
    Vector4 SourceGasColor = default, Vector4 SourceIceTint = default,
    Vector4 SourceLiquidAbsorption = default, Vector4 SourceLiquidScatter = default, float SourceIceCover = 0);

/// <summary>Camera values use the active view units; camera-relative subtraction remains double precision.</summary>
public readonly record struct OverviewCamera(Vector3d Target, double Distance, double Yaw, double Pitch)
{
    private const double VerticalFov = Math.PI / 4;

    public static OverviewCamera Home(SystemOverview scene) => new(default, scene.Extent * 1.85, .18, .72);

    private Vector3d Back => new(Math.Sin(Yaw) * Math.Cos(Pitch), Math.Sin(Pitch), Math.Cos(Yaw) * Math.Cos(Pitch));
    private Vector3d Right => new(Math.Cos(Yaw), 0, -Math.Sin(Yaw));
    public Vector3d Position => Target + Distance * Back;

    /// <summary>World-space distance represented by one vertical framebuffer pixel at the target plane.</summary>
    public double WorldUnitsPerPixel(double viewportHeight) =>
        2 * Distance * Math.Tan(VerticalFov / 2) / Math.Max(1, viewportHeight);

    public OverviewCamera Rotate(double x, double y) =>
        this with { Yaw = Math.IEEERemainder(Yaw - x * .007, Math.Tau), Pitch = Math.Clamp(Pitch + y * .007, -1.5, 1.5) };

    public OverviewCamera Pan(double x, double y, double viewportHeight)
    {
        double units = 2 * Distance * Math.Tan(VerticalFov / 2) / Math.Max(1, viewportHeight);
        Vector3d up = Vector3d.Cross(Back, Right);
        return this with { Target = Target - (x * units) * Right + (y * units) * up };
    }

    public OverviewCamera Zoom(double steps, SystemOverview scene)
    {
        double min = scene.IsPhysicalScale ? Math.Max(.01, scene.Extent * 1e-8) : .25;
        return this with { Distance = Math.Clamp(Distance * Math.Exp(-steps * .14), min, scene.Extent * 15) };
    }

    public OverviewCamera Focus(OverviewBody body, OverviewScaleMode mode) =>
        this with { Target = body.Position(mode), Distance = Math.Max(mode == OverviewScaleMode.Physical ? .01 : 1,
            body.DrawRadius(mode) * 6) };

    public Vector3 Relative(Vector3d position)
    {
        var offset = position - Position;
        return new((float)offset.X, (float)offset.Y, (float)offset.Z);
    }

    public Matrix4x4 ViewProjection(double aspect, SystemOverview scene, double nearestSurfaceClearanceM = double.PositiveInfinity,
        double minimumFarPlaneM = 0)
    {
        Vector3d back = Back;
        var view = Matrix4x4.CreateLookAt(Vector3.Zero, new(-(float)back.X, -(float)back.Y, -(float)back.Z),
            Vector3.UnitY);
        double near = scene.IsPhysicalScale ? Math.Max(.01, Distance * 1e-4) : .02;
        if (scene.IsPhysicalScale && double.IsFinite(nearestSurfaceClearanceM) && nearestSurfaceClearanceM > 0)
            near = Math.Min(near, Math.Max(.01, nearestSurfaceClearanceM * .1));
        double far = scene.IsPhysicalScale ? Distance * 1000 : Distance + scene.Extent * 24;
        if (scene.IsPhysicalScale && double.IsFinite(minimumFarPlaneM) && minimumFarPlaneM > 0)
            far = Math.Max(far, minimumFarPlaneM);
        far = Math.Max(far, near * 1.01);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView((float)VerticalFov, (float)aspect, (float)near, (float)far);
        projection.M22 = -projection.M22; // A positive Vulkan viewport has +Y down.
        return view * projection;
    }
}
