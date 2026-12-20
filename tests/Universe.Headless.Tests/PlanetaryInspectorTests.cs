using System.Text.Json;
using Universe.Core;
using Universe.Diagnostics;
using Universe.Rendering;
using Universe.Terrain;

namespace Universe.Headless.Tests;

public sealed class PlanetaryInspectorTests
{
    [Theory]
    [InlineData("90", "-179", "90", "-179")]
    [InlineData("-90", "-180", "-90", "180")]
    [InlineData("0", "180", "0", "180")]
    public void CoordinatesParseAndNormalizeLongitude(string lat, string lon, string expectedLat, string expectedLon)
    {
        Assert.True(GeographicCoordinate.TryParse(lat, lon, out var coordinate));
        Assert.Equal(double.Parse(expectedLat) * Math.PI / 180, coordinate.LatitudeRadians, 12);
        Assert.Equal(double.Parse(expectedLon) * Math.PI / 180, coordinate.LongitudeRadians, 12);
    }

    [Theory]
    [InlineData("91", "0")]
    [InlineData("0", "181")]
    [InlineData("NaN", "0")]
    [InlineData("0", "Infinity")]
    public void InvalidCoordinatesAreRejected(string lat, string lon) =>
        Assert.False(GeographicCoordinate.TryParse(lat, lon, out _));

    [Fact]
    public void DirectionRoundTripsAndPoleLongitudeIsCanonical()
    {
        Assert.True(GeographicCoordinate.TryParse("42.5", "-73.25", out var source));
        var result = GeographicCoordinate.FromDirection(source.Direction);
        Assert.Equal(source.LatitudeRadians, result.LatitudeRadians, 12);
        Assert.Equal(source.LongitudeRadians, result.LongitudeRadians, 12);
        var pole = GeographicCoordinate.FromDirection(new(0, 5, 0));
        Assert.Equal(0, pole.LongitudeRadians);
        Assert.Throws<ArgumentOutOfRangeException>(() => GeographicCoordinate.FromDirection(default));
    }

    [Fact]
    public void SurfaceInspectionReportsCanonicalSampleAndExplicitUnavailableFields()
    {
        var descriptor = Descriptor(false);
        var inspection = PlanetaryInspector.Inspect(descriptor, new(1, 0, 0), "0/2/1/1");
        Assert.Equal(PlanetarySurface.Query(descriptor, new(1, 0, 0)), inspection.CpuSample);
        Assert.Contains(inspection.Fields, f => f.Name == "province" && f.Availability == DiagnosticAvailability.Available);
        Assert.Contains(inspection.Fields, f => f.Name == "atmosphere" && f.Availability == DiagnosticAvailability.Unavailable);
        Assert.Equal("0/2/1/1", inspection.SelectedPatch);
        Assert.Equal(descriptor.RadiusM + inspection.CpuSample!.Value.ElevationM, inspection.BodyFixedPositionM!.Value.X, 5);
    }

    [Fact]
    public void GasInspectionDoesNotClaimUnavailableSolidSurfaceSample()
    {
        var inspection = PlanetaryInspector.Inspect(Descriptor(true), new(1, 0, 0));
        Assert.Null(inspection.CpuSample);
        Assert.Contains(inspection.Fields, f => f.Name == "solidTerrain" && f.Availability == DiagnosticAvailability.Unavailable);
        Assert.Null(inspection.BodyFixedPositionM);
    }

    [Fact]
    public void ExportIsDeterministicAndIncludesReproductionInputs()
    {
        var config = new OverviewConfiguration(42, 1, 0, 3, 3, OverviewPopulationMode.Procedural);
        var export = new DiagnosticExport(1, "abc123", config, new(17), "P1", false, 6e6,
            25, -73, PlanetarySurface.Query(Descriptor(false), new(0, 0, 1)), null, null,
            new(default, 10, .2, .7), 1, 5, 27, 928, 16.67, "GTX 1050", "driver recorded separately",
            SurfaceDescriptor: Descriptor(false));
        string json = DiagnosticJson.Serialize(export);
        Assert.Equal(json, DiagnosticJson.Serialize(export));
        using var document = JsonDocument.Parse(json);
        Assert.Equal(42, document.RootElement.GetProperty("configuration").GetProperty("seed").GetInt64());
        Assert.Equal("abc123", document.RootElement.GetProperty("commit").GetString());
        Assert.Equal("P1", document.RootElement.GetProperty("bodyKey").GetString());
        Assert.True(document.RootElement.TryGetProperty("surfaceDescriptor", out _));
    }

    [Fact]
    public void TemporaryOverridesAreIsolatedAndResettable()
    {
        var baseConfig = new OverviewConfiguration(42, 1, 0, 3, 3, OverviewPopulationMode.Procedural);
        var explorer = new SeedExplorerConfiguration(baseConfig, 99, StellarMassSolar: 2, DiskPercent: 5);
        Assert.Equal(42, baseConfig.Seed);
        Assert.Equal(99, explorer.Effective.Seed);
        Assert.Equal(2, explorer.Effective.StellarMassSolar);
        Assert.Equal(5, explorer.Effective.DiskPercent);
        Assert.Equal(baseConfig, explorer.Reset().Effective);
        Assert.Equal(100, explorer.Step(1).Effective.Seed);
    }

    [Fact]
    public void DiagnosticHistoryRemainsBoundedAndOrdered()
    {
        var history = new BoundedDiagnosticHistory<int>(3);
        for (int i = 0; i < 10_000; i++) history.Add(i);
        Assert.Equal(3, history.Count);
        Assert.Equal(new[] { 9997, 9998, 9999 }, history.Snapshot());
    }

    [Fact]
    public void GpuComparisonRequiresAuditedTolerance()
    {
        var inspection = PlanetaryInspector.Inspect(Descriptor(false), new(1, 0, 0));
        Assert.Equal(0, PlanetaryInspector.WithGpuComparison(inspection, inspection.CpuSample!.Value, 0).GpuAbsoluteElevationErrorM);
        Assert.Throws<InvalidOperationException>(() => PlanetaryInspector.WithGpuComparison(inspection,
            inspection.CpuSample!.Value with { ElevationM = inspection.CpuSample.Value.ElevationM + 2 }, 1));
    }

    [Fact]
    public void VisiblePatchLookupReportsTheCubeFaceTileOrAnExplicitMiss()
    {
        var patch = new SurfacePatch(0, 0, 0, 0, new(1, 0, 0), 0);
        Assert.Equal("face 0 / L0 / (0,0)", PlanetaryInspector.ResolveVisiblePatch(new(1, 0, 0), [patch]));
        Assert.Equal("not visible: culled or not selected", PlanetaryInspector.ResolveVisiblePatch(new(0, 0, 1), [patch]));
        Assert.Equal("face 5 / L0 / (0,0)", PlanetaryInspector.ResolveVisiblePatch(new(0, 0, -1),
            [new SurfacePatch(5, 0, 0, 0, new(-1, 0, 0), 0)]));
    }

    private static SurfaceDescriptor Descriptor(bool gas) => SurfaceDescriptor.Create(new StableId(17), 42,
        gas, 6e6, 288, .2, .2, .2, .2, .2, .2, .2, 65, 42, 6.5, .7, 100, .4, false);
}
