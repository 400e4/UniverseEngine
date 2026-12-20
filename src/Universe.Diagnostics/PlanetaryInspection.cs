using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Universe.Core;
using Universe.Rendering;
using Universe.Terrain;

namespace Universe.Diagnostics;

public readonly record struct GeographicCoordinate(double LatitudeRadians, double LongitudeRadians)
{
    public Vector3d Direction => new(Math.Cos(LatitudeRadians) * Math.Sin(LongitudeRadians),
        Math.Sin(LatitudeRadians), Math.Cos(LatitudeRadians) * Math.Cos(LongitudeRadians));

    public static bool TryParse(string latitude, string longitude, out GeographicCoordinate coordinate)
    {
        coordinate = default;
        if (!double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
            || !double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)
            || !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180)
            return false;
        coordinate = new(lat * Math.PI / 180, NormalizeLongitude(lon) * Math.PI / 180);
        return true;
    }

    public static GeographicCoordinate FromDirection(Vector3d direction)
    {
        double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (!double.IsFinite(length) || length <= 1e-15) throw new ArgumentOutOfRangeException(nameof(direction));
        double x = direction.X / length, y = direction.Y / length, z = direction.Z / length;
        return new(Math.Asin(Math.Clamp(y, -1, 1)), Math.Abs(Math.Abs(y) - 1) < 1e-14 ? 0 : Math.Atan2(x, z));
    }

    private static double NormalizeLongitude(double longitude) => longitude == -180 ? 180 : longitude;
}

public enum DiagnosticAvailability { Available, Proxy, Unavailable }
public sealed record DiagnosticField(string Name, DiagnosticAvailability Availability, double? Value, string? Explanation = null);

public sealed record SurfaceInspection(StableId BodyId, Vector3d BodyFixedDirection, GeographicCoordinate Coordinate,
    SurfaceSample? CpuSample, double RadiusM, Vector3d? BodyFixedPositionM, string SelectedPatch,
    IReadOnlyList<DiagnosticField> Fields, SurfaceSample? GpuSample = null, double? GpuAbsoluteElevationErrorM = null);

public static class PlanetaryInspector
{
    public static SurfaceInspection Inspect(SurfaceDescriptor descriptor, Vector3d direction, string selectedPatch = "unavailable")
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var coordinate = GeographicCoordinate.FromDirection(direction);
        var normalized = coordinate.Direction;
        if (descriptor.IsGasBody)
            return new(descriptor.BodyId, normalized, coordinate, null, descriptor.RadiusM, null, selectedPatch,
                [new("solidTerrain", DiagnosticAvailability.Unavailable, null, "Gas bodies have no solid surface geography."),
                 new("atmosphere", DiagnosticAvailability.Unavailable, null, "Atmosphere work belongs to N4.")]);
        SurfaceSample sample = PlanetarySurface.Query(descriptor, normalized);
        var fields = new List<DiagnosticField>
        {
            Field("elevationM", sample.ElevationM), Field("heightFraction", sample.HeightFraction),
            Field("province", sample.Province), Field("coastNoise", sample.CoastNoise),
            Field("craters", sample.Craters), Field("oceanMask", sample.OceanMask),
            new("atmosphere", DiagnosticAvailability.Unavailable, null, "Atmosphere work belongs to N4."),
        };
        return new(descriptor.BodyId, normalized, coordinate, sample, descriptor.RadiusM,
            (descriptor.RadiusM + sample.ElevationM) * normalized, selectedPatch, fields);
    }

    public static SurfaceInspection WithGpuComparison(SurfaceInspection inspection, SurfaceSample gpu, double auditedToleranceM)
    {
        if (!double.IsFinite(auditedToleranceM) || auditedToleranceM < 0) throw new ArgumentOutOfRangeException(nameof(auditedToleranceM));
        double error = Math.Abs((inspection.CpuSample ?? throw new InvalidOperationException("No solid CPU surface sample is available." )).ElevationM - gpu.ElevationM);
        if (error > auditedToleranceM) throw new InvalidOperationException($"CPU/GPU elevation error {error:G17} m exceeds audited tolerance {auditedToleranceM:G17} m.");
        return inspection with { GpuSample = gpu, GpuAbsoluteElevationErrorM = error };
    }

    private static DiagnosticField Field(string name, double value) => new(name, DiagnosticAvailability.Available, value);
}

public sealed record DiagnosticExport(int SchemaVersion, string? Commit, OverviewConfiguration Configuration,
    StableId BodyId, string BodyKey, bool IsGasBody, double RadiusM, double? LatitudeDegrees,
    double? LongitudeDegrees, SurfaceSample? CpuSample, SurfaceSample? GpuSample,
    double? GpuAbsoluteElevationErrorM, OverviewCamera Camera, int? MinimumLod, int? MaximumLod,
    int? PatchCount, int? TriangleCount, double? FrameMilliseconds, string Device, string? DeviceInfo);

public static class DiagnosticJson
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static string Serialize(DiagnosticExport export) => JsonSerializer.Serialize(export, Options) + "\n";
}

/// <summary>A fixed-capacity FIFO history. Adding after capacity evicts exactly one oldest sample.</summary>
public sealed class BoundedDiagnosticHistory<T>(int capacity)
{
    private readonly T?[] _items = new T[capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity))];
    private int _head, _count;
    public int Count => _count;
    public int Capacity => _items.Length;
    public void Add(T item)
    {
        int index = (_head + _count) % _items.Length;
        if (_count == _items.Length) { _head = (_head + 1) % _items.Length; index = (_head + _count - 1) % _items.Length; }
        else _count++;
        _items[index] = item;
    }
    public IReadOnlyList<T> Snapshot()
    {
        var result = new T[_count];
        for (int i = 0; i < _count; i++) result[i] = _items[(_head + i) % _items.Length]!;
        return result;
    }
}

/// <summary>Immutable temporary generator inputs; seed changes never mutate the caller's canonical configuration.</summary>
public sealed record SeedExplorerConfiguration(OverviewConfiguration Base, long Seed,
    double? StellarMassSolar = null, double? MetallicityDex = null, double? DiskPercent = null,
    double? DiskLifetimeMyr = null, OverviewPopulationMode? Population = null)
{
    public OverviewConfiguration Effective => new(Seed, StellarMassSolar ?? Base.StellarMassSolar,
        MetallicityDex ?? Base.MetallicityDex, DiskPercent ?? Base.DiskPercent,
        DiskLifetimeMyr ?? Base.DiskLifetimeMyr, Population ?? Base.Population);
    public SeedExplorerConfiguration Reset() => new(Base, Base.Seed);
    public SeedExplorerConfiguration Step(int delta) => this with { Seed = checked(Seed + delta) };
}
