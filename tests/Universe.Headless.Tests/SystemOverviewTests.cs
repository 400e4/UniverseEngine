using System.Collections.Immutable;
using System.Numerics;
using Universe.Desktop;
using Universe.Generation;
using Universe.Rendering;

namespace Universe.Headless.Tests;

public sealed class SystemOverviewTests
{
    [Theory]
    [InlineData(31, 10, 1)] // Canonical white-dwarf system.
    [InlineData(14, 3, 0)]  // Canonical circumbinary system.
    [InlineData(32, 0, 0)]  // Evolved multiple with no surviving planets.
    public void LayoutPreservesGeneratedBodiesAndIsDeterministic(int seed, int planets, int rings)
    {
        var (intrinsic, satellites) = Generate(seed);
        var view = OverviewScene.Map(intrinsic, satellites);
        var (repeat, repeatSatellites) = Generate(seed);
        var replay = OverviewScene.Map(repeat, repeatSatellites);
        Assert.Equal(view.Bodies.AsEnumerable(), replay.Bodies.AsEnumerable());
        Assert.Equal(view.Extent, replay.Extent);
        Assert.Equal((double)seed, view.Seed);
        Assert.Equal(planets + 1, view.Bodies.Length);
        Assert.Equal(rings, view.Bodies.Count(b => b.Ring.HasValue));
        Assert.Equal(view.Bodies.Length, view.Bodies.Select(b => b.Id).Distinct().Count());

        var star = view.Bodies[0];
        Assert.Equal(default, star.Position);
        Assert.Equal(intrinsic.Stellar.CurrentHost.MassKg, star.MassKg);
        Assert.Equal(intrinsic.Stellar.CurrentHost.RadiusM, star.RadiusM);
        Assert.Equal(intrinsic.Stellar.CurrentHost.TemperatureK, star.TemperatureK);
        double previousEdge = star.DisplayRadius;
        int index = 1;
        foreach (var p in intrinsic.Planets.OrderBy(p => p.OrbitM).ThenBy(p => p.Ordinal))
        {
            var drawing = view.Bodies[index++];
            Assert.Equal(p.Id, drawing.Id);
            Assert.Equal(p.MassKg, drawing.MassKg);
            Assert.Equal(p.RadiusM, drawing.RadiusM);
            Assert.Equal(p.OrbitM, drawing.OrbitM);
            Assert.Equal(p.TemperatureK, drawing.TemperatureK);
            Assert.Equal(0, drawing.Position.Y);
            Assert.InRange(double.Hypot(drawing.Position.X, drawing.Position.Z) - drawing.DisplayOrbit, -1e-12, 1e-12);
            Assert.True(drawing.DisplayOrbit - (drawing.Ring?.OuterRadius ?? drawing.DisplayRadius) > previousEdge);
            previousEdge = drawing.DisplayOrbit + (drawing.Ring?.OuterRadius ?? drawing.DisplayRadius);
            if (drawing.Ring is { } ring)
            {
                var source = Assert.IsType<PlanetRing>(satellites.Single(s => s.Planet.Id == drawing.Id).Satellites.Ring);
                Assert.Equal(drawing.DisplayRadius * source.InnerRadiusM / p.RadiusM, ring.InnerRadius);
                Assert.Equal(drawing.DisplayRadius * source.OuterRadiusM / p.RadiusM, ring.OuterRadius);
            }
        }
        Assert.True(view.Extent >= previousEdge);
    }

    [Fact]
    public void CameraKeepsFiniteTransformsAndSubtractsBeforeFloatConversion()
    {
        var (intrinsic, satellites) = Generate(31);
        var scene = OverviewScene.Map(intrinsic, satellites);
        var home = OverviewCamera.Home(scene);
        var camera = home.Rotate(200, 150).Pan(113, 37, 540).Zoom(4, scene.Extent);
        Assert.NotEqual(home, camera);

        foreach (var view in new[] { home, camera, camera.Focus(scene.Bodies[^1]),
            camera.Zoom(1e6, scene.Extent), camera.Zoom(-1e6, scene.Extent) })
        {
            foreach (double aspect in new[] { 16.0 / 9, 9.0 / 16 })
            {
                var projection = view.ViewProjection(aspect, scene.Extent);
                foreach (var body in scene.Bodies)
                {
                    var clip = Vector4.Transform(view.Relative(body.Position), projection);
                    Assert.True(float.IsFinite(clip.X) && float.IsFinite(clip.Y)
                        && float.IsFinite(clip.Z) && float.IsFinite(clip.W));
                }
                var target = Vector4.Transform(view.Relative(view.Target), projection);
                Assert.InRange(target.X / target.W, -1e-5f, 1e-5f);
                Assert.InRange(target.Y / target.W, -1e-5f, 1e-5f);
                Assert.InRange(target.Z / target.W, 0, 1);
            }
        }
        var far = new OverviewCamera(new(1e13, 1e13, 1e13), 1, 0, 0);
        Assert.Equal(new Vector3(.25f, .5f, -1), far.Relative(new(1e13 + .25, 1e13 + .5, 1e13)));
    }

    [Fact]
    public void ProceduralSeed42GeneratesBinaryButOverviewPresentsItsHostAsOneBody()
    {
        var (intrinsic, satellites) = Generate(42);
        var multiple = Assert.IsType<MultipleStarSystem>(intrinsic.Stellar.Multiple);
        Assert.Equal(2, multiple.Stars.Length);
        Assert.Equal("S", multiple.Mode);
        var overview = OverviewScene.Map(intrinsic, satellites);
        var host = Assert.Single(overview.Bodies.Where(x => x.DisplayOrbit == 0));
        Assert.Contains("S-type host", host.Label);
        Assert.Equal(intrinsic.Planets.Length + 1, overview.Bodies.Length);
    }

    private static (PlanetarySystem, ImmutableArray<PlanetSecondaries>) Generate(double seed)
    {
        Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
        using var stars = Open("stellar.v1.json");
        using var disks = Open("disk.v1.json");
        using var formation = Open("formation.v1.json");
        using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        var generator = new PlanetarySystemGenerator(StellarCatalog.Load(stars), DiskCatalog.Load(disks),
            FormationCatalog.Load(formation), PlanetCatalog.Load(planets));
        var intrinsic = generator.Generate(new(seed));
        return (intrinsic, new SecondarySystemGenerator(generator, SecondaryBodyCatalog.Load(secondary)).Complete(intrinsic).Planets);
    }
}
