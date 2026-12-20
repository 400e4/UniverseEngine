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
public sealed record DiagnosticField(string Name, DiagnosticAvailability Availability, double? Value,
    string? Explanation = null, string? TextValue = null);

public sealed record SurfaceInspection(StableId BodyId, Vector3d BodyFixedDirection, GeographicCoordinate Coordinate,
    SurfaceSample? CpuSample, double RadiusM, Vector3d? BodyFixedPositionM, string SelectedPatch,
    IReadOnlyList<DiagnosticField> Fields, SurfaceSample? GpuSample = null, double? GpuAbsoluteElevationErrorM = null,
    IReadOnlyList<DiagnosticField>? GpuAbsoluteErrors = null);

public static class PlanetaryInspector
{
    public static string ResolveVisiblePatch(Vector3d direction, IReadOnlyList<SurfacePatch> patches)
    {
        var geo = GeographicCoordinate.FromDirection(direction);
        Vector3d q = geo.Direction;
        double ax = Math.Abs(q.X), ay = Math.Abs(q.Y), az = Math.Abs(q.Z);
        int face; double u, v, scale;
        if (ax >= ay && ax >= az)
        {
            if (q.X >= 0) { face = 0; scale = ax; u = -q.Z / scale; v = q.Y / scale; }
            else { face = 1; scale = ax; u = q.Z / scale; v = q.Y / scale; }
        }
        else if (ay >= az)
        {
            if (q.Y >= 0) { face = 2; scale = ay; u = q.X / scale; v = -q.Z / scale; }
            else { face = 3; scale = ay; u = q.X / scale; v = q.Z / scale; }
        }
        else
        {
            if (q.Z >= 0) { face = 4; scale = az; u = q.X / scale; v = q.Y / scale; }
            else { face = 5; scale = az; u = -q.X / scale; v = q.Y / scale; }
        }
        foreach (var patch in patches)
        {
            if (patch.Face != face) continue;
            int cells = 1 << patch.Level;
            int x = Math.Clamp((int)Math.Floor((u + 1) * .5 * cells), 0, cells - 1);
            int y = Math.Clamp((int)Math.Floor((v + 1) * .5 * cells), 0, cells - 1);
            if (patch.X == x && patch.Y == y)
                return $"face {face} / L{patch.Level} / ({x},{y})";
        }
        return "not visible: culled or not selected";
    }

    public static SurfaceInspection Inspect(SurfaceDescriptor descriptor, Vector3d direction, string selectedPatch = "unavailable")
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var coordinate = GeographicCoordinate.FromDirection(direction);
        var normalized = coordinate.Direction;
        if (descriptor.IsGasBody)
            return new(descriptor.BodyId, normalized, coordinate, null, descriptor.RadiusM, null, selectedPatch,
                [Field("latitudeDegrees", coordinate.LatitudeRadians * (180 / Math.PI)),
                 Field("longitudeDegrees", coordinate.LongitudeRadians * (180 / Math.PI)),
                 Field("bodyFixedDirectionX", normalized.X), Field("bodyFixedDirectionY", normalized.Y),
                 Field("bodyFixedDirectionZ", normalized.Z), Field("bodyRadiusM", descriptor.RadiusM),
                 new("selectedPatch", DiagnosticAvailability.Proxy, null, "Gas bodies have no solid terrain patches.", selectedPatch),
                 new("solidTerrain", DiagnosticAvailability.Unavailable, null, "Gas bodies have no solid surface geography."),
                 new("atmosphere", DiagnosticAvailability.Unavailable, null, "Atmosphere work belongs to N4.")]);
        SurfaceSample sample = PlanetarySurface.Query(descriptor, normalized);
        PlanetaryMaterialSample material = PlanetaryMaterial.Query(PlanetaryMaterialDescriptor.FromSurface(descriptor), sample, normalized);
        var fields = new List<DiagnosticField>
        {
            Field("latitudeDegrees", coordinate.LatitudeRadians * (180 / Math.PI)),
            Field("longitudeDegrees", coordinate.LongitudeRadians * (180 / Math.PI)),
            Field("bodyFixedDirectionX", normalized.X), Field("bodyFixedDirectionY", normalized.Y),
            Field("bodyFixedDirectionZ", normalized.Z),
            Field("elevationM", sample.ElevationM), Field("bodyRadiusM", descriptor.RadiusM),
            Field("bodyFixedPositionXM", (descriptor.RadiusM + sample.ElevationM) * normalized.X),
            Field("bodyFixedPositionYM", (descriptor.RadiusM + sample.ElevationM) * normalized.Y),
            Field("bodyFixedPositionZM", (descriptor.RadiusM + sample.ElevationM) * normalized.Z),
            Field("heightFraction", sample.HeightFraction), Field("warpX", sample.WarpX),
            Field("warpY", sample.WarpY), Field("warpZ", sample.WarpZ), Field("edge", sample.Edge),
            Field("land", sample.Land), Field("continental", sample.Continental),
            Field("upland", sample.Upland), Field("mountain", sample.Mountain),
            Field("drainage", sample.Drainage), Field("ridge", sample.Ridge),
            Field("fine", sample.Fine), Field("province", sample.Province),
            Field("coastNoise", sample.CoastNoise), Field("baseHeight", sample.BaseHeight),
            Field("craters", sample.Craters), Field("temperatureK", sample.TemperatureK),
            Field("macroBaseScaleM", descriptor.RadiusM/.72), Field("basinBaseScaleM", descriptor.RadiusM/1.35), Field("chainBaseScaleM", descriptor.RadiusM/5.25),
            Field("macroRelief", sample.MacroRelief), Field("basinRelief", sample.BasinRelief), Field("chainRelief", sample.ChainRelief),
            Field("oceanMask", sample.OceanMask),
            Field("materialVersion", material.Version),
            new("materialComposition", DiagnosticAvailability.Proxy, null, "No mineral assays are generated; iron, basalt, sediment and regolith weights are appearance proxies.",
                $"rock={material.Rock:F3}, ironProxy={material.IronProxy:F3}, basalt={material.Basalt:F3}, sediment={material.Sediment:F3}, regolith={material.Regolith:F3}, ice={material.Ice:F3}"),
            Field("albedoLinearR", material.AlbedoR), Field("albedoLinearG", material.AlbedoG), Field("albedoLinearB", material.AlbedoB),
            Field("roughness", material.Roughness),
            new("selectedPatch", DiagnosticAvailability.Proxy, null, "Only currently selected visible patches are matched.", selectedPatch),
            new("atmosphere", DiagnosticAvailability.Unavailable, null, "Atmosphere work belongs to N4."),
        };
        return new(descriptor.BodyId, normalized, coordinate, sample, descriptor.RadiusM,
            (descriptor.RadiusM + sample.ElevationM) * normalized, selectedPatch, fields);
    }

    public static SurfaceInspection WithElevationDistribution(SurfaceInspection inspection, SurfaceDescriptor descriptor)
    {
        if (descriptor.IsGasBody) return inspection;
        const int count=256, bins=16;
        var heights=new double[count];
        for(int i=0;i<count;i++) { double y=1-2*(i+.5)/count,r=Math.Sqrt(1-y*y),a=i*Math.PI*(3-Math.Sqrt(5)); heights[i]=PlanetarySurface.Query(descriptor,new(r*Math.Cos(a),y,r*Math.Sin(a))).ElevationM; }
        double min=heights.Min(),max=heights.Max(); var histogram=new int[bins];
        foreach(double h in heights) histogram[Math.Clamp((int)((h-min)/Math.Max(max-min,1e-12)*bins),0,bins-1)]++;
        var fields=inspection.Fields.ToList();
        fields.Add(Field("morphologyVersion",descriptor.FieldVersion)); fields.Add(Field("sampledElevationMinM",min)); fields.Add(Field("sampledElevationMaxM",max));
        for(int i=0;i<bins;i++) fields.Add(Field($"elevationHistogram.{i:D2}",histogram[i]));
        fields.Add(new("histogramSampling",DiagnosticAvailability.Proxy,count,"256 Fibonacci directions; sampled range is not a conservative global bound."));
        return inspection with { Fields=fields };
    }

    public static SurfaceInspection WithGpuComparison(SurfaceInspection inspection, SurfaceSample gpu, double auditedToleranceM)
    {
        if (!double.IsFinite(auditedToleranceM) || auditedToleranceM < 0) throw new ArgumentOutOfRangeException(nameof(auditedToleranceM));
        double error = Math.Abs((inspection.CpuSample ?? throw new InvalidOperationException("No solid CPU surface sample is available." )).ElevationM - gpu.ElevationM);
        SurfaceSample cpu = inspection.CpuSample.Value;
        string[] names = ["warpX","warpY","warpZ","edge","land","continental","upland","mountain","drainage","ridge","fine","province","coastNoise","baseHeight","craters","heightFraction","elevationM","temperatureK","oceanMask","macroRelief","basinRelief","chainRelief"];
        double[] c = [cpu.WarpX,cpu.WarpY,cpu.WarpZ,cpu.Edge,cpu.Land,cpu.Continental,cpu.Upland,cpu.Mountain,cpu.Drainage,cpu.Ridge,cpu.Fine,cpu.Province,cpu.CoastNoise,cpu.BaseHeight,cpu.Craters,cpu.HeightFraction,cpu.ElevationM,cpu.TemperatureK,cpu.OceanMask,cpu.MacroRelief,cpu.BasinRelief,cpu.ChainRelief];
        double[] g = [gpu.WarpX,gpu.WarpY,gpu.WarpZ,gpu.Edge,gpu.Land,gpu.Continental,gpu.Upland,gpu.Mountain,gpu.Drainage,gpu.Ridge,gpu.Fine,gpu.Province,gpu.CoastNoise,gpu.BaseHeight,gpu.Craters,gpu.HeightFraction,gpu.ElevationM,gpu.TemperatureK,gpu.OceanMask,gpu.MacroRelief,gpu.BasinRelief,gpu.ChainRelief];
        var errors = new DiagnosticField[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (!double.IsFinite(c[i]) || !double.IsFinite(g[i])) throw new InvalidOperationException($"Non-finite CPU/GPU field {names[i]}.");
            double absolute = Math.Abs(c[i] - g[i]);
            double tolerance = names[i] switch { "warpX" or "warpY" or "warpZ" => 2e-6,
                "temperatureK" => 2e-3, "elevationM" => auditedToleranceM, _ => 2e-5 };
            if (absolute > tolerance) throw new InvalidOperationException($"CPU/GPU {names[i]} error {absolute:G17} exceeds audited tolerance {tolerance:G17}.");
            errors[i] = new($"gpuAbsoluteError.{names[i]}", DiagnosticAvailability.Available, absolute,
                $"audited absolute tolerance {tolerance:G8}");
        }
        if ((cpu.OceanMask > 0) != (gpu.OceanMask > 0)) throw new InvalidOperationException("CPU/GPU ocean presence differs from the audited discrete-field checkpoint.");
        return inspection with { GpuSample = gpu, GpuAbsoluteElevationErrorM = error, GpuAbsoluteErrors = errors };
    }

    private static DiagnosticField Field(string name, double value) => new(name, DiagnosticAvailability.Available, value);
}

public sealed record DiagnosticExport(int SchemaVersion, string? Commit, OverviewConfiguration Configuration,
    StableId BodyId, string BodyKey, bool IsGasBody, double RadiusM, double? LatitudeDegrees,
    double? LongitudeDegrees, SurfaceSample? CpuSample, SurfaceSample? GpuSample,
    double? GpuAbsoluteElevationErrorM, OverviewCamera Camera, int? MinimumLod, int? MaximumLod,
    int? PatchCount, int? TriangleCount, double? FrameMilliseconds, string Device, string? DeviceInfo,
    IReadOnlyList<DiagnosticField>? GpuAbsoluteErrors = null, SurfaceDescriptor? SurfaceDescriptor = null, IReadOnlyList<DiagnosticField>? InspectionFields = null,
    int? MorphologyVersion = null, double? SimulationSeconds = null, bool? DrawSelectedTerrain = null,
    int? TerrainDebugMode = null, int? MaterialVersion = null);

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
