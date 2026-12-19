using System.Text.Json;
using Universe.Core;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using Xunit.Abstractions;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class OrbitalSimulationTests(ITestOutputHelper output)
{
    private static StableId Id(ulong value) => new(value);

    [Fact]
    public void SourceOrbitalStateProbesMatchArchivedHtml()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "orbital-probes.v1.json")));
        double maxPositionError = 0, maxVelocityError = 0, maxResidual = 0;
        foreach (var probe in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var elements = new KeplerianElements(N(probe, "a"), N(probe, "e"), N(probe, "mu"),
                N(probe, "i"), N(probe, "Omega"), N(probe, "omega"), N(probe, "M0"));
            var actual = KeplerianOrbit.Evaluate(elements, N(probe, "time"));
            var expectedPosition = V(probe.GetProperty("r"));
            var expectedVelocity = V(probe.GetProperty("v"));
            double positionError = VectorDistance(expectedPosition, actual.PositionMetres)
                / Math.Max(1, VectorDistance(default, expectedPosition));
            double velocityError = VectorDistance(expectedVelocity, actual.VelocityMetresPerSecond)
                / Math.Max(1, VectorDistance(default, expectedVelocity));
            maxPositionError = Math.Max(maxPositionError, positionError);
            maxVelocityError = Math.Max(maxVelocityError, velocityError);
            maxResidual = Math.Max(maxResidual, Math.Abs(actual.KeplerResidualRadians));
            Assert.True(positionError <= 2e-12,
                $"{probe.GetProperty("name").GetString()} position expected {expectedPosition}, actual {actual.PositionMetres}");
            Assert.InRange(velocityError, 0, 2e-12);
        }
        output.WriteLine($"archived state parity: position={maxPositionError:R}, velocity={maxVelocityError:R}, residual={maxResidual:R}");
    }

    [Fact]
    public void CircularAndEllipticStatesSatisfyKeplerAndCloseAtPeriod()
    {
        var circle = new KeplerianElements(2.3e7, 0, 3.986004418e14, 0, 0, 0, 0);
        var state = KeplerianOrbit.Evaluate(circle, 0);
        Assert.InRange(Math.Abs(state.PositionMetres.X - circle.SemiMajorAxisMetres), 0, 1e-8);
        Assert.Equal(0, state.PositionMetres.Y);
        Assert.InRange(Math.Abs(state.VelocityMetresPerSecond.Y
            - Math.Sqrt(circle.GravitationalParameterM3PerS2 / circle.SemiMajorAxisMetres)), 0, 1e-12);
        Assert.InRange(Math.Abs(state.KeplerResidualRadians), 0, 2e-15);

        var ellipse = circle with { Eccentricity = .73, InclinationRadians = .4,
            AscendingNodeRadians = 2.1, ArgumentOfPeriapsisRadians = .8, MeanAnomalyAtEpochRadians = 1.3 };
        var first = KeplerianOrbit.Evaluate(ellipse, -123456.75);
        var closed = KeplerianOrbit.Evaluate(ellipse, -123456.75 + first.PeriodSeconds);
        Assert.InRange(VectorDistance(first.PositionMetres, closed.PositionMetres) / ellipse.SemiMajorAxisMetres, 0, 2e-12);
        Assert.InRange(VectorDistance(first.VelocityMetresPerSecond, closed.VelocityMetresPerSecond), 0, 1e-8);
        Assert.InRange(Math.Abs(first.KeplerResidualRadians), 0, 2e-15);
        output.WriteLine($"period closure: relative-position={VectorDistance(first.PositionMetres, closed.PositionMetres) / ellipse.SemiMajorAxisMetres:R}, velocity={VectorDistance(first.VelocityMetresPerSecond, closed.VelocityMetresPerSecond):R}");
    }

    [Fact]
    public void HighEccentricityNegativeAndRepeatedQueriesAreFiniteAndDeterministic()
    {
        var elements = new KeplerianElements(1.1e11, .999999, 1.32712440018e20,
            .2, 1.1, .7, 1e-7, 500);
        var a = KeplerianOrbit.Evaluate(elements, -1e8);
        var b = KeplerianOrbit.Evaluate(elements, -1e8);
        Assert.Equal(a, b);
        Assert.True(double.IsFinite(a.PositionMetres.X + a.PositionMetres.Y + a.PositionMetres.Z));
        Assert.True(double.IsFinite(a.VelocityMetresPerSecond.X + a.VelocityMetresPerSecond.Y + a.VelocityMetresPerSecond.Z));
        Assert.InRange(Math.Abs(a.KeplerResidualRadians), 0, 2e-15);
        output.WriteLine($"near-parabolic Kepler residual={Math.Abs(a.KeplerResidualRadians):R}");
    }

    [Fact]
    public void NearParabolicSolveReportsAndCorrectsArchivedNewtonResidual()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "orbital-probes.v1.json")));
        var probe = fixture.RootElement.GetProperty("knownSourceLimit");
        var elements = new KeplerianElements(N(probe, "a"), N(probe, "e"), N(probe, "mu"),
            N(probe, "i"), N(probe, "Omega"), N(probe, "omega"), N(probe, "M0"));
        var actual = KeplerianOrbit.Evaluate(elements, N(probe, "time"));
        var archived = V(probe.GetProperty("r"));
        double archivedPositionError = VectorDistance(actual.PositionMetres, archived)
            / VectorDistance(default, archived);
        Assert.InRange(Math.Abs(actual.KeplerResidualRadians), 0, 2e-15);
        Assert.True(Math.Abs(N(probe, "sourceKeplerResidual")) > 1);
        Assert.True(archivedPositionError > .1);
        output.WriteLine($"near-parabolic source residual={N(probe, "sourceKeplerResidual"):R}; safeguarded residual={actual.KeplerResidualRadians:R}; position difference={archivedPositionError:R}");
    }

    [Fact]
    public void BinaryComponentsPreserveTheBarycentreAtArbitraryTimes()
    {
        const double g = 6.6743e-11, m1 = 2.2e30, m2 = 1.7e30;
        double total = m1 + m2;
        var root = Id(1); var a = Id(2); var b = Id(3);
        var relative = new KeplerianElements(8e9, .31, g * total, .1, .4, .7, 2.2);
        var hierarchy = new OrbitHierarchy([
            new(root, "barycentre", null, total),
            new(a, "star-a", root, m1, relative, -m2 / total),
            new(b, "star-b", root, m2, relative, m1 / total),
        ]);
        foreach (double t in new[] { -1e8, 0, 987654321.25 })
        {
            var snapshot = OrbitEvaluator.Evaluate(hierarchy, t);
            var sa = snapshot.Bodies[a]; var sb = snapshot.Bodies[b];
            var baryPosition = m1 * sa.PositionInParentMetres + m2 * sb.PositionInParentMetres;
            var baryVelocity = m1 * sa.VelocityInParentMetresPerSecond + m2 * sb.VelocityInParentMetresPerSecond;
            Assert.InRange(Math.Sqrt(baryPosition.X * baryPosition.X + baryPosition.Y * baryPosition.Y + baryPosition.Z * baryPosition.Z) / (total * relative.SemiMajorAxisMetres), 0, 2e-16);
            Assert.InRange(Math.Sqrt(baryVelocity.X * baryVelocity.X + baryVelocity.Y * baryVelocity.Y + baryVelocity.Z * baryVelocity.Z) / (total * Math.Sqrt(relative.GravitationalParameterM3PerS2 / relative.SemiMajorAxisMetres)), 0, 2e-16);
        }
        output.WriteLine("synthetic binary barycentre: maximum normalized position and velocity residuals < 2e-16");
    }

    [Fact]
    public void TidalLockKeepsTheDocumentedFacingAxisOppositeTheParentToChildRadius()
    {
        var root = Id(5); var planet = Id(6);
        var orbit = new KeplerianElements(3.2e8, 0, 3.986004418e14, .3, .9, .4, .7);
        var plane = Rotation3d.FromAxisAngle(new(0, 0, 1), orbit.AscendingNodeRadians)
            .Compose(Rotation3d.FromAxisAngle(new(1, 0, 0), orbit.InclinationRadians));
        double n = Math.Sqrt(orbit.GravitationalParameterM3PerS2 / Math.Pow(orbit.SemiMajorAxisMetres, 3));
        var spin = new SpinModel(plane.Compose(Rotation3d.FromAxisAngle(new(0, 0, 1), orbit.ArgumentOfPeriapsisRadians)),
            new(0, 0, 1), n, orbit.MeanAnomalyAtEpochRadians + Math.PI);
        var model = new OrbitHierarchy([
            new(root, "barycentre", null, 5.972e24),
            new(planet, "planet", root, 5.972e24, orbit, Spin: spin),
        ]);
        foreach (double time in new[] { -1234567.5, 0, 4567890.25 })
        {
            var snapshot = OrbitEvaluator.Evaluate(model, time);
            var radial = snapshot.Bodies[planet].PositionInParentMetres;
            double length = VectorDistance(radial, default);
            var expected = (-1 / length) * radial;
            var facing = snapshot.Frames.TransformDirection(snapshot.Bodies[planet].BodyFixedFrameId!.Value,
                root, new(1, 0, 0));
            AssertVectorNear(expected, facing, 2e-10);
        }
    }

    [Fact]
    public void KinematicFramesRoundTripPositionVelocityAndRotation()
    {
        var root = Id(10); var inertial = Id(11); var fixedFrame = Id(12);
        var tree = new KinematicFrameTree([
            new(root, null, default, default, Rotation3d.Identity, default),
            new(inertial, root, new(4e8, -2e8, 0), new(120, 70, 2), Rotation3d.Identity, default),
            new(fixedFrame, inertial, default, default,
                Rotation3d.FromAxisAngle(new(0, 0, 1), .7), new(0, 0, .03)),
        ]);
        var local = new KinematicState(new(2, -3, 5), new(.4, .1, -.2));
        var inRoot = tree.Transform(fixedFrame, root, local);
        var roundTrip = tree.Transform(root, fixedFrame, inRoot);
        AssertVectorNear(local.PositionMetres, roundTrip.PositionMetres, 2e-7);
        AssertVectorNear(local.VelocityMetresPerSecond, roundTrip.VelocityMetresPerSecond, 2e-8);
        output.WriteLine($"frame round trip: position={VectorDistance(local.PositionMetres, roundTrip.PositionMetres):R} m, velocity={VectorDistance(local.VelocityMetresPerSecond, roundTrip.VelocityMetresPerSecond):R} m/s");
        var east = tree.TransformDirection(fixedFrame, inertial, new(1, 0, 0));
        AssertVectorNear(new(Math.Cos(.7), Math.Sin(.7), 0), east, 1e-14);
    }

    [Fact]
    public void PropagatedPositionDerivativeMatchesReportedInertialVelocity()
    {
        var root = Id(13); var planet = Id(14);
        var orbit = new KeplerianElements(3.2e8, .0, 3.986004418e14, .1, .2, .4, .3);
        var spin = new SpinModel(Rotation3d.FromAxisAngle(new(0, 1, 0), .2), new(0, 0, 1), .03, .7);
        var hierarchy = new OrbitHierarchy([
            new(root, "barycentre", null, 5.972e24),
            new(planet, "planet", root, 5.972e24, orbit, Spin: spin),
        ]);
        const double t = 12345.75, dt = .001;
        var first = OrbitEvaluator.Evaluate(hierarchy, t);
        var second = OrbitEvaluator.Evaluate(hierarchy, t + dt);
        var fixedId = first.Bodies[planet].BodyFixedFrameId!.Value;
        var localPoint = new KinematicState(new(100, -3, 1), default);
        var p0 = first.Frames.Transform(fixedId, root, localPoint);
        var p1 = second.Frames.Transform(fixedId, root, localPoint);
        var finiteDifference = (1 / dt) * (p1.PositionMetres - p0.PositionMetres);
        AssertVectorNear(p0.VelocityMetresPerSecond, finiteDifference, 1e-4);
    }

    [Fact]
    public void CameraRelativeCastHappensAfterStableDoublePrecisionBranchSubtraction()
    {
        var root = Id(20); var pointParent = Id(21); var point = Id(23); var camera = Id(22);
        var frames = new KinematicFrameTree([
            new(root, null, default, default, Rotation3d.Identity, default),
            new(pointParent, root, new(1e20, 0, 0), default, Rotation3d.Identity, default),
            new(point, pointParent, new(.125, 0, 0), default, Rotation3d.Identity, default),
            new(camera, root, new(1e20, 0, 0), default, Rotation3d.Identity, default),
        ]);
        Assert.Equal(new System.Numerics.Vector3(.125f, 0, 0),
            CameraRelative.Position(frames, point, default, camera, default));
    }

    [Fact]
    public void SeekPauseAndReverseTimeDoNotDependOnFrameIntegration()
    {
        var time = new SimulationTime(10);
        time.TimeScale = -2;
        Assert.Equal(4, time.Advance(TimeSpan.FromSeconds(3)));
        time.IsPaused = true;
        Assert.Equal(4, time.Advance(TimeSpan.FromHours(1)));
        Assert.Equal(-987.25, time.Seek(-987.25));
        time.IsPaused = false;
        Assert.Equal(-989.25, time.Advance(TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => time.Seek(double.NaN));
    }

    [Fact]
    public void NativeGeneratedHierarchyIsStableAndBinaryBarycentresRemainBalanced()
    {
        Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
        using var stars = Open("stellar.v1.json"); using var disk = Open("disk.v1.json");
        using var formation = Open("formation.v1.json"); using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        var generator = new PlanetarySystemGenerator(StellarCatalog.Load(stars), DiskCatalog.Load(disk),
            FormationCatalog.Load(formation), PlanetCatalog.Load(planets));
        var secondaries = new SecondarySystemGenerator(generator, SecondaryBodyCatalog.Load(secondary));
        var system = Enumerable.Range(0, 100).Select(seed => secondaries.Generate(new(seed)))
            .First(x => x.Intrinsic.Stellar.Multiple is not null);
        var hierarchy = OrbitalPropagationModel.Build(system);
        var t1 = OrbitEvaluator.Evaluate(hierarchy, -3456789.125);
        var t2 = OrbitEvaluator.Evaluate(hierarchy, -3456789.125);
        Assert.Equal(t1.Bodies, t2.Bodies);
        Assert.Equal(hierarchy.Bodies.Length, t1.Bodies.Count);
        var starsInPair = hierarchy.Bodies.Where(x => x.Key is "A" or "B").ToArray();
        Assert.Equal(2, starsInPair.Length);
        var barycenter = starsInPair.Aggregate(default(Vector3d), (sum, body) =>
            sum + body.MassKg * t1.Bodies[body.Id].PositionInParentMetres);
        double total = starsInPair.Sum(x => x.MassKg);
        Assert.InRange(Math.Sqrt(barycenter.X * barycenter.X + barycenter.Y * barycenter.Y + barycenter.Z * barycenter.Z)
            / total / system.Intrinsic.Stellar.Multiple!.SeparationM, 0, 2e-15);
        Assert.All(hierarchy.Bodies.Select(x => x.Id), id => Assert.Single(hierarchy.Bodies.Where(x => x.Id == id)));
    }

    [Fact]
    public void InvalidEllipsesAndNonFiniteTimesAreRejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => new OrbitHierarchy([
            new(Id(30), "root", null, 1),
            new(Id(31), "escape", Id(30), 1, new(1, 1, 1, 0, 0, 0, 0)),
        ]));
        Assert.Throws<ArgumentOutOfRangeException>(() => KeplerianOrbit.Evaluate(
            new(1, 0, 1, 0, 0, 0, 0), double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrbitHierarchy([
            new(Id(40), "root", null, 1), new(Id(41), "child", Id(40), 1,
                new(1, 0, 0, 0, 0, 0, 0))]));
        Assert.ThrowsAny<ArgumentException>(() => new KinematicFrameTree([
            new(Id(50), null, default, default, Rotation3d.Identity, default),
            new(Id(51), Id(50), new(double.NaN, 0, 0), default, Rotation3d.Identity, default)]));
    }

    private static double VectorDistance(Vector3d a, Vector3d b)
    {
        var d = a - b;
        return Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
    }

    private static void AssertVectorNear(Vector3d expected, Vector3d actual, double tolerance)
    {
        Assert.InRange(VectorDistance(expected, actual), 0, tolerance);
    }

    private static double N(JsonElement element, string name) => element.GetProperty(name).GetDouble();

    private static Vector3d V(JsonElement element) => new(element[0].GetDouble(), element[1].GetDouble(), element[2].GetDouble());
}
