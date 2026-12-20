using System.Text.Json;
using Universe.Core;
using Universe.Diagnostics;
using Universe.Rendering;
using Universe.Terrain;

namespace Universe.Headless.Tests;

public sealed class MorphologyReviewRegressionTests
{
    private static SurfaceDescriptor Descriptor(int version) => SurfaceDescriptor.FromBody(new(
        new StableId(35), 42, false, 1, 0, .02, 6_000_000, 288, 24, .4, false)) with { FieldVersion = version };

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.NaN)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(0, double.NegativeInfinity)]
    public void ParityRejectsNonFiniteFields(double cpu, double gpu) =>
        Assert.Throws<InvalidOperationException>(() => new SurfaceParityStatistics().Add(2, "height", cpu, gpu, 2e-5, new { seed = 42 }));

    [Fact]
    public void ParityReportsIndependentVersionCountsAndWorstReproduction()
    {
        var audit = new SurfaceParityStatistics();
        audit.Add(1, "height", 1, 1, 2e-5, new { seed = 14 });
        audit.Add(2, "height", 1, 1.00001, 2e-5, new { seed = 42 });
        audit.Add(2, "height", 1, 1.00002, 2e-5, new { seed = 31 });
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(audit.Report()));
        Assert.Equal(1, json.RootElement.GetProperty("v1").GetProperty("height").GetProperty("count").GetInt32());
        var v2 = json.RootElement.GetProperty("v2").GetProperty("height");
        Assert.Equal(2, v2.GetProperty("count").GetInt32());
        Assert.Equal(31, v2.GetProperty("worstReproduction").GetProperty("seed").GetInt32());
        Assert.True(v2.GetProperty("mean").GetDouble() > 0);
    }

    [Fact]
    public void InspectionInvalidatesCpuGpuAndExportFieldsOnEveryEffectiveContextChange()
    {
        var state = new SurfaceInspectionState();
        var config = new OverviewConfiguration(42, 1, 0, 3, 3, OverviewPopulationMode.Procedural);
        var v1 = Descriptor(1);
        Assert.True(state.UpdateContext(config, v1.BodyId, v1));
        var sample = PlanetaryInspector.Inspect(v1, new(0, 0, 1));
        state.Sample = PlanetaryInspector.WithGpuComparison(sample, sample.CpuSample!.Value, 120);
        state.Fields = state.Sample.Fields;
        Assert.False(state.UpdateContext(config, v1.BodyId, v1));
        Assert.NotNull(state.Sample.GpuSample);
        Assert.True(state.UpdateContext(config, v1.BodyId, v1 with { FieldVersion = 2 }));
        Assert.Null(state.Sample); Assert.Empty(state.Fields); Assert.Equal(2, state.Descriptor!.FieldVersion);
        state.Sample = sample;
        Assert.True(state.UpdateContext(config with { DiskPercent = 4 }, v1.BodyId, state.Descriptor));
        Assert.Null(state.Sample);
        state.Sample = sample;
        Assert.True(state.UpdateContext(config, new StableId(36), state.Descriptor));
        Assert.Null(state.Sample);
    }

    [Fact]
    public void AddedVersionTwoReliefItselfIsSpatiallyAndSeedDiverse()
    {
        var signatures = new HashSet<string>();
        foreach (int seed in new[] { -1, 0, 14, 31, 42, 99999 })
        {
            var v2 = Descriptor(2) with { Seed = seed };
            var v1 = v2 with { FieldVersion = 1 };
            var deltas = Enumerable.Range(0, 128).Select(i =>
            {
                var q = SurfaceCoordinates.FromLatitudeLongitude(-89 + 178d * i / 127, i * 137.507764);
                return PlanetarySurface.Query(v2, q).ElevationM - PlanetarySurface.Query(v1, q).ElevationM;
            }).ToArray();
            Assert.True(deltas.Max() - deltas.Min() > 100, $"Seed {seed}: V2 addition alone must vary by more than 100 m.");
            signatures.Add(string.Join(",", deltas.Take(8).Select(x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        }
        Assert.Equal(6, signatures.Count);
    }
}
