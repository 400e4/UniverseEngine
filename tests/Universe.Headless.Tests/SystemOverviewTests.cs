using System.Numerics;
using Universe.Core;
using Universe.Desktop;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class SystemOverviewTests
{
    [Fact]
    public void PhysicalTerrainFrameUsesPatchesIndependentlyOfOverlay()
    {
        var scene = Create(42);
        var system = scene.Evaluate(0, OverviewScaleMode.Physical);
        var body = system.Bodies.First(b => b.Surface is { IsGasBody: false });
        var camera = OverviewCamera.Home(system).Focus(body, system.ScaleMode);
        var frame = new OverviewFrame(system, camera, body.Id, false, true, 1,
            TerrainPatches: [new SurfacePatch(0, 0, 0, 0, new(1, 0, 0), 0)]);
        Assert.True(frame.DrawSelectedTerrain);
        Assert.True((frame with { TerrainDiagnostic = true }).DrawSelectedTerrain);
        Assert.False((frame with { TerrainPatches = [] }).DrawSelectedTerrain);
        Assert.False((frame with { System = scene.Evaluate(0, OverviewScaleMode.Compressed) }).DrawSelectedTerrain);
    }

    [Theory]
    [InlineData(42)]
    [InlineData(14)]
    [InlineData(31)]
    public void OverviewUsesN2SnapshotPositionsAndStableGeneratedIdentities(long seed)
    {
        var scene = Create(seed);
        var hierarchy = OrbitalPropagationModel.Build(scene.GeneratedSystem);
        var first = scene.Evaluate(0, OverviewScaleMode.Physical);
        var later = scene.Evaluate(86400, OverviewScaleMode.Physical);
        var expected = OrbitEvaluator.Evaluate(hierarchy, 86400);

        Assert.Equal(first.Bodies.Select(x => x.Id), later.Bodies.Select(x => x.Id));
        foreach (var (before, after) in first.Bodies.Zip(later.Bodies))
        {
            if (!before.Key.StartsWith("P", StringComparison.Ordinal) || before.Key.Contains('.', StringComparison.Ordinal)) continue;
            Vector3d delta = after.PhysicalPosition - before.PhysicalPosition;
            Assert.True(Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z) > 1,
                $"Generated planet {before.Key} did not move over one simulation day.");
            Vector3d overviewDelta = after.OverviewPosition - before.OverviewPosition;
            Assert.True(Math.Sqrt(overviewDelta.X * overviewDelta.X + overviewDelta.Y * overviewDelta.Y
                + overviewDelta.Z * overviewDelta.Z) > 1e-8,
                $"Compressed planet {before.Key} did not move over one simulation day.");
        }
        Assert.Equal(scene.GeneratedSystem.Intrinsic.Stellar.Multiple is { } m ? $"{m.Stars.Length}-star {m.Mode}-type multiple" : "single star", later.Multiplicity);
        foreach (var body in later.Bodies)
        {
            Assert.Equal(expected.Bodies[body.Id].BarycentricPositionMetres, body.PhysicalPosition);
            Assert.True(double.IsFinite(body.PhysicalPosition.X));
        }
        foreach (var guide in later.OrbitGuides)
        {
            var parents = later.Bodies.Where(x => x.Id == guide.ParentId).ToArray();
            var definition = hierarchy.Bodies.Single(x => x.Id == guide.BodyId);
            if (parents.Length == 1)
            {
                Assert.Equal(parents[0].PhysicalPosition, guide.PhysicalParentPosition);
                Assert.Equal(parents[0].OverviewPosition, guide.OverviewParentPosition);
            }
            else
            {
                Assert.Equal(default, guide.PhysicalParentPosition);
                Assert.Equal(default, guide.OverviewParentPosition);
            }
            Assert.Contains(later.Bodies, x => x.Id == guide.BodyId);
            Assert.Equal(definition.Orbit!.SemiMajorAxisMetres * Math.Abs(definition.PositionScale),
                guide.Elements.SemiMajorAxisMetres);
            Assert.Equal(definition.Orbit.Eccentricity, guide.Elements.Eccentricity);
            Assert.Equal(definition.Orbit.InclinationRadians, guide.Elements.InclinationRadians);
            Assert.Equal(definition.Orbit.AscendingNodeRadians, guide.Elements.AscendingNodeRadians);
            Assert.Equal(definition.Orbit.ArgumentOfPeriapsisRadians + (definition.PositionScale < 0 ? Math.PI : 0),
                guide.Elements.ArgumentOfPeriapsisRadians);
        }
        Assert.Equal(1, scene.GeneratedSystemCount);
        Assert.Contains(later.Bodies, x => x.IsStar && x.Key == "A");
    }

    [Fact]
    public void BinaryCompanionsMoonsAndRingsArePresentedFromGeneratedBodies()
    {
        var binary = Create(14).Evaluate(0, OverviewScaleMode.Compressed);
        var generatedBinary = Assert.IsType<MultipleStarSystem>(Create(14).GeneratedSystem.Intrinsic.Stellar.Multiple);
        Assert.Equal(generatedBinary.Stars.Length, binary.Bodies.Count(x => x.IsStar));

        var withMoon = Create(31);
        var overview = withMoon.Evaluate(0, OverviewScaleMode.Compressed);
        Assert.Equal(withMoon.GeneratedSystem.Planets.Sum(p => p.Satellites.Moons.Length), overview.Bodies.Count(x => x.Key.Contains(".L", StringComparison.Ordinal)));
        Assert.Equal(withMoon.GeneratedSystem.Planets.Count(p => p.Satellites.Ring is not null), overview.Bodies.Count(x => x.Ring is not null));
    }

    [Fact]
    public void PresentationScaleChangesWithoutChangingPhysicalStateOrSelectionIdentity()
    {
        var scene = Create(31);
        var physical = scene.Evaluate(12345, OverviewScaleMode.Physical);
        var compressed = scene.Evaluate(12345, OverviewScaleMode.Compressed);
        Assert.True(physical.PhysicalExtentM > compressed.OverviewExtent);
        Assert.Equal(physical.Bodies.Select(x => x.Id), compressed.Bodies.Select(x => x.Id));
        Assert.Equal(physical.Bodies.Select(x => x.PhysicalPosition), compressed.Bodies.Select(x => x.PhysicalPosition));
        Assert.Contains(physical.Bodies, x => x.OverviewPosition != x.PhysicalPosition);
        Assert.All(compressed.Bodies.Where(x => x.IsStar), x => Assert.InRange(x.OverviewRadius, .055, .22));
        Assert.All(compressed.Bodies.Where(x => x.Key.StartsWith("P", StringComparison.Ordinal) && !x.Key.Contains('.', StringComparison.Ordinal)),
            x => Assert.InRange(x.OverviewRadius, .026, .11));
        Assert.All(compressed.Bodies.Where(x => x.Key.Contains(".L", StringComparison.Ordinal)),
            x => Assert.InRange(x.OverviewRadius, .009, .035));

        StableId selected = compressed.Bodies[^1].Id;
        Assert.Contains(selected, physical.Bodies.Select(x => x.Id));
        Assert.Equal(selected, physical.Bodies.Single(x => x.Id == selected).Id);
    }

    [Fact]
    public void SimulationClockPauseSeekAndTimeScaleDriveArbitrarySnapshotEvaluation()
    {
        var clock = new SimulationTime { TimeScale = 10 };
        Assert.Equal(100, clock.Advance(TimeSpan.FromSeconds(10)));
        clock.IsPaused = true;
        Assert.Equal(100, clock.Advance(TimeSpan.FromSeconds(10)));
        clock.Seek(-86400);
        Assert.Equal(-86400, clock.Seconds);
        var scene = Create(42);
        Assert.Equal(-86400, scene.Evaluate(clock.Seconds, OverviewScaleMode.Physical).TimeSeconds);
        clock.IsPaused = false;
        Assert.Equal(-86390, clock.Advance(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void PhysicalCameraRelativeMathRemainsFiniteAtExtremePositions()
    {
        var scene = Create(42).Evaluate(0, OverviewScaleMode.Physical);
        var camera = new OverviewCamera(new(1e18, -1e18, 5e17), 0, .3, .7);
        var relative = camera.Relative(new(1e18 + 128, -1e18 + 256, 5e17 - 512));
        Assert.Equal(new Vector3(128, 256, -512), relative);
        var projection = camera.ViewProjection(16.0 / 9, scene);
        Assert.True(float.IsFinite(projection.M11) && float.IsFinite(projection.M22));
        Assert.Equal(scene.Bodies.Length, scene.Bodies.Select(x => x.Id).Distinct().Count());
    }

    private static OverviewSceneModel Create(long seed)
    {
        Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
        using var stars = Open("stellar.v1.json");
        using var disks = Open("disk.v1.json");
        using var formation = Open("formation.v1.json");
        using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        var generator = new PlanetarySystemGenerator(StellarCatalog.Load(stars), DiskCatalog.Load(disks),
            FormationCatalog.Load(formation), PlanetCatalog.Load(planets));
        var input = new StellarGenerationInput(seed, true, SolarMassKg, 0, 3, 3 * MyrSeconds);
        var generated = new SecondarySystemGenerator(generator, SecondaryBodyCatalog.Load(secondary)).Generate(input);
        return new(generated, input);
    }
}
