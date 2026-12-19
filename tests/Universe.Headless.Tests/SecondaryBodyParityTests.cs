using System.Globalization;
using System.Collections.Immutable;
using System.Text.Json;
using Universe.Generation;
using Xunit.Abstractions;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.PlanetarySystemGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class SecondaryBodyParityTests(ITestOutputHelper output)
{
    private double _worst;
    private string _worstField = "";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void CanonicalSecondariesMatchArchive(int index)
    {
        var (planetary, catalog) = LoadGenerators();
        using var fixtures = Read("generation-fixtures.v1.json");
        using var probes = Read("secondary-probes.v1.json");
        var expected = fixtures.RootElement.GetProperty("cases")[index];
        var input = ParseInput(expected.GetProperty("input"));
        var intrinsic = planetary.Generate(input);
        var continuation = intrinsic.Formation.Continuation;
        var generator = new SecondarySystemGenerator(planetary, catalog);
        var actual = generator.Complete(intrinsic);
        Assert.Same(intrinsic, actual.Intrinsic);
        Assert.Equal(continuation, actual.Intrinsic.Formation.Continuation);
        Assert.Equal(intrinsic.BirthPlanets.AsEnumerable(), actual.BirthPlanets.Select(p => p.Planet));
        Assert.Equal(intrinsic.Planets.AsEnumerable(), actual.Planets.Select(p => p.Planet));
        var birthByOrdinal = actual.BirthPlanets.ToDictionary(p => p.Planet.Ordinal);
        var planets = expected.GetProperty("planets");
        Assert.Equal(planets.GetArrayLength(), actual.Planets.Length);
        for (int i = 0; i < actual.Planets.Length; i++)
        {
            var p = actual.Planets[i];
            ComparePlanet(p, planets[i]);
            var birth = birthByOrdinal[p.Planet.Ordinal];
            Assert.Equal(birth.LegacyRotationSeed, p.LegacyRotationSeed);
            if (intrinsic.Stellar.Primary.Stage is null or "main sequence")
                Assert.Same(birth.Satellites, p.Satellites);
            for (int j = 0; j < Math.Min(p.Satellites.Moons.Length, birth.Satellites.Moons.Length); j++)
                Assert.Equal(birth.Satellites.Moons[j].Id, p.Satellites.Moons[j].Id);
        }
        ComparePopulation(actual.MinorBodies, expected.GetProperty("minorBodies"),
            probes.RootElement.GetProperty("canonicalBins")[index]);
        Report($"canonical case {index}");
    }

    [Fact]
    public void OrbitalStabilityDiagnosticsMatchArchivedCanonicalAndSparseSystems()
    {
        var (planetary, catalog) = LoadGenerators();
        using var probes = Read("stability-probes.v1.json");
        using var fixtures = Read("generation-fixtures.v1.json");
        var fixtureCases=fixtures.RootElement.GetProperty("cases");
        int caseIndex=0;
        foreach (var item in probes.RootElement.GetProperty("cases").EnumerateArray())
        {
            var intrinsic = planetary.Generate(ParseInput(item.GetProperty("input")));
            var secondaries = new SecondarySystemGenerator(planetary, catalog).Complete(intrinsic);
            CompareOrbitalNodes(OrbitalStability.BuildNodes(secondaries),fixtureCases[caseIndex++].GetProperty("orbits"));
            var report = OrbitalStability.Audit(secondaries);
            CompareStability(report, item.GetProperty("report"));

            var emptyIntrinsic = intrinsic with { Planets = [] };
            var empty = new SecondarySystemGenerator(planetary, catalog).Complete(emptyIntrinsic);
            CompareStability(OrbitalStability.Audit(empty), item.GetProperty("empty"));

            if (!intrinsic.Planets.IsEmpty)
            {
                var only = intrinsic with { Planets = [intrinsic.Planets[0]] };
                var single = new SecondarySystemGenerator(planetary, catalog).Complete(only);
                CompareStability(OrbitalStability.Audit(single), item.GetProperty("single"));
            }
        }
        Assert.True(OrbitalStability.ValidateBoundaries());
        Report("five canonical orbital architectures and stability reports");
    }

    [Fact]
    public void StabilityFindingsCoverSourceRejectAndWarningBranchesWithoutMutatingSystems()
    {
        var (planetary,catalog)=LoadGenerators();
        var secondaries=new SecondarySystemGenerator(planetary,catalog).Generate(new(42,Automatic:false));
        Assert.True(secondaries.Planets.Length>1);
        var planets=secondaries.Intrinsic.Planets.ToArray();
        planets[1]=planets[1] with { OrbitM=planets[0].OrbitM*1.000001 };
        var overlap=ReplacePlanets(secondaries,planets);
        var before=secondaries.Intrinsic.Formation;
        var overlapCodes=OrbitalStability.Audit(overlap).Issues.Select(x=>x.Code).ToHashSet();
        Assert.Contains("mutual-hill",overlapCodes);
        planets[1]=planets[1] with { OrbitM=planets[0].OrbitM };
        Assert.Contains(OrbitalStability.Audit(ReplacePlanets(secondaries,planets)).Issues,x=>x.Code=="radial-overlap");
        Assert.Same(before,secondaries.Intrinsic.Formation);

        var invalidPlanets=secondaries.Intrinsic.Planets.ToArray();
        invalidPlanets[0]=invalidPlanets[0] with { OrbitM=0 };
        Assert.Contains(OrbitalStability.Audit(ReplacePlanets(secondaries,invalidPlanets)).Issues,x=>x.Code=="invalid-orbit");

        int moonIndex=Array.FindIndex(secondaries.Planets.ToArray(),x=>!x.Satellites.Moons.IsEmpty);
        Assert.True(moonIndex>=0);
        var target=secondaries.Planets[moonIndex];
        var planet=target.Planet;
        var ring=new PlanetRing(default,.9*planet.RadiusM,1e9*planet.RadiusM,.2,.5,0,0);
        var moons=target.Satellites.Moons.ToArray();
        moons[0]=moons[0] with { OrbitM=1.01*planet.RadiusM };
        var satellites=target.Satellites with { Ring=ring,Moons=moons.ToImmutableArray() };
        var current=secondaries.Planets.ToArray();
        current[moonIndex]=target with { Satellites=satellites };
        var moonCodes=OrbitalStability.Audit(secondaries with { Planets=current.ToImmutableArray() }).Issues.Select(x=>x.Code).ToHashSet();
        Assert.Contains("moon-roche",moonCodes);
        Assert.Contains("moon-ring-overlap",moonCodes);
        Assert.Contains("ring-geometry",moonCodes);
        Assert.Contains("ring-roche-proxy",moonCodes);
        Assert.Contains("ring-hill",moonCodes);

        moons[0]=moons[0] with { OrbitM=1e16 };
        current[moonIndex]=target with { Satellites=target.Satellites with { Ring=null,Moons=moons.ToImmutableArray() } };
        Assert.Contains(OrbitalStability.Audit(secondaries with { Planets=current.ToImmutableArray() }).Issues,x=>x.Code=="moon-hill");

        var secondaryGenerator=new SecondarySystemGenerator(planetary,catalog);
        var multipleCase=Enumerable.Range(0,100).Select(seed=>secondaryGenerator.Generate(new(seed)))
            .First(x=>x.Intrinsic.Stellar.Multiple is not null&&!x.Intrinsic.Planets.IsEmpty);
        Assert.NotNull(multipleCase.Intrinsic.Stellar.Multiple);
        var multiple=multipleCase.Intrinsic.Stellar.Multiple! with { InnerBoundM=1e20,OuterBoundM=double.PositiveInfinity };
        var stellar=multipleCase.Intrinsic.Stellar with { Multiple=multiple };
        var bounded=multipleCase with { Intrinsic=multipleCase.Intrinsic with { Stellar=stellar } };
        Assert.Contains(OrbitalStability.Audit(bounded).Issues,x=>x.Code=="binary-bound");
    }

    private static SecondarySystem ReplacePlanets(SecondarySystem system,PlanetState[] planets)
    {
        var immutable=planets.ToImmutableArray();
        var byOrdinal=immutable.ToDictionary(x=>x.Ordinal);
        var current=system.Planets.Select(x=>x with { Planet=byOrdinal[x.Planet.Ordinal] }).ToImmutableArray();
        return system with { Intrinsic=system.Intrinsic with { Planets=immutable },Planets=current };
    }

    private void CompareOrbitalNodes(ImmutableArray<OrbitalNode> actual, JsonElement expected)
    {
        Assert.Equal(expected.GetArrayLength(),actual.Length);
        for(int i=0;i<actual.Length;i++)
        {
            var a=actual[i];var e=expected[i];
            Assert.Equal(Text(e,"id"),a.Id);
            Assert.Equal(e.GetProperty("parent").ValueKind==JsonValueKind.Null?null:Text(e,"parent"),a.ParentId);
            Near(a.MassSolar,N(e,"m"),$"{a.Id} mass");
            var o=e.GetProperty("o");
            if(o.ValueKind==JsonValueKind.Null){Assert.Null(a.Orbit);continue;}
            Assert.NotNull(a.Orbit); Near(a.Orbit.SemiMajorAxisM,N(o,"a"),$"{a.Id} semimajor axis");
            Near(a.Orbit.Eccentricity,N(o,"e"),$"{a.Id} eccentricity");
            Near(a.Orbit.GravitationalParameter,N(o,"mu"),$"{a.Id} gravitational parameter");
            Near(a.Orbit.InclinationRadians,N(o,"i"),$"{a.Id} inclination");
            Near(a.Orbit.AscendingNodeRadians,N(o,"Omega"),$"{a.Id} ascending node");
            Near(a.Orbit.PeriapsisRadians,N(o,"omega"),$"{a.Id} periapsis");
            Near(a.Orbit.MeanAnomalyRadians,N(o,"M0"),$"{a.Id} anomaly");
            Near(a.Factor,N(e,"factor"),$"{a.Id} factor");
        }
    }

    private void CompareStability(StabilityReport actual, JsonElement expected)
    {
        Assert.Equal(N(expected, "seed"), actual.Seed);
        Assert.Equal(expected.GetProperty("planets").GetInt32(), actual.Planets);
        Assert.Equal(expected.GetProperty("moons").GetInt32(), actual.Moons);
        NearNullable(actual.MinPlanet, expected.GetProperty("minPlanet"), "minimum planet Hill spacing");
        NearNullable(actual.MinMoon, expected.GetProperty("minMoon"), "minimum moon Hill spacing");
        Assert.Equal(expected.GetProperty("pass").GetBoolean(), actual.Pass);
        var issues = expected.GetProperty("issues");
        Assert.Equal(issues.GetArrayLength(), actual.Issues.Length);
        for (int i=0;i<actual.Issues.Length;i++)
        {
            var a=actual.Issues[i]; var e=issues[i];
            Assert.Equal(Text(e,"code"),a.Code);
            Assert.Equal(e.GetProperty("ids").EnumerateArray().Select(x=>x.GetString()),a.Ids);
            Assert.Equal(Text(e,"severity"),a.Severity==StabilitySeverity.Reject?"reject":"warning");
            NearNullable(a.Value,e.GetProperty("value"),a.Code+" value");
            NearNullable(a.Limit,e.GetProperty("limit"),a.Code+" limit");
        }
        var resonances=expected.GetProperty("resonances");
        Assert.Equal(resonances.GetArrayLength(),actual.Resonances.Length);
        for(int i=0;i<actual.Resonances.Length;i++)
        {
            var a=actual.Resonances[i];var e=resonances[i];
            Assert.Equal(Text(e,"target"),a.Target);
            Assert.Equal(e.GetProperty("ids").EnumerateArray().Select(x=>x.GetString()),a.Ids);
            Near(a.Ratio,N(e,"ratio"),"resonance ratio");
        }
    }

    private void NearNullable(double? actual, JsonElement expected, string field)
    {
        if(expected.ValueKind==JsonValueKind.Null) Assert.Null(actual);
        else Near(Assert.IsType<double>(actual),expected.GetDouble(),field);
    }

    [Fact]
    public void AdditionalRotationAndSatelliteBranchesMatchArchive()
    {
        var (planetary, catalog) = LoadGenerators();
        var generator = new SecondarySystemGenerator(planetary, catalog);
        using var probes = Read("secondary-probes.v1.json");
        foreach (var probe in probes.RootElement.GetProperty("planetProbes").EnumerateArray())
        {
            var input = ParseInput(probe.GetProperty("input"));
            var system = generator.Generate(input);
            var current = probe.GetProperty("current");
            int ordinal = current.GetProperty("i").GetInt32();
            var planet = system.Planets.Single(p => p.Planet.Ordinal == ordinal);
            ComparePlanet(planet, current);
            ComparePlanet(system.BirthPlanets.Single(p => p.Planet.Ordinal == ordinal), probe.GetProperty("birth"));
            uint sourceSeed = LegacyMulberry32V1.CoerceSeed(input.Seed * 1664525 + ordinal * 1013904223.0);
            Assert.Equal(unchecked((int)sourceSeed), planet.LegacyRotationSeed);
        }
        Report("additional rotation and satellite cases");
    }

    [Fact]
    public void EmptyPopulationsMatchArchivedHostsAndExclusions()
    {
        var (planetary, catalog) = LoadGenerators();
        var generator = new SecondarySystemGenerator(planetary, catalog);
        using var probes = Read("secondary-probes.v1.json");
        foreach (var probe in probes.RootElement.GetProperty("emptyPopulations").EnumerateArray())
        {
            var source = probe.GetProperty("input");
            DiskBounds? bounds = source.TryGetProperty("bounds", out var limits)
                ? new(limits[0].GetDouble() * AuMetres, limits[1].GetDouble() * AuMetres) : null;
            var pop = generator.Generate(ParseInput(source), bounds).MinorBodies;
            var expected = probe.GetProperty("population");
            Assert.Empty(pop.Regions);
            Assert.Empty(expected.GetProperty("regions").EnumerateArray());
            Assert.Equal(N(expected, "seed"), pop.Seed);
            Assert.Equal(Text(expected, "host"), pop.Host);
            Assert.Equal(N(expected, "budget"), pop.BudgetKg);
            Near(pop.HostMassKg / SolarMassKg, N(expected, "m"), "empty host mass");
            Assert.Throws<ArgumentOutOfRangeException>(() => pop.Materialize(MinorRegionKind.Belt, 0));
        }
        Report("empty populations");
    }

    [Fact]
    public void IndexedBodiesMatchArchiveThroughTheLastSafeIndex()
    {
        var (planetary, catalog) = LoadGenerators();
        var population = new SecondarySystemGenerator(planetary, catalog).Generate(new(42, Automatic: false)).MinorBodies;
        using var probes = Read("secondary-probes.v1.json");
        foreach (var sample in probes.RootElement.GetProperty("selected").EnumerateArray().Reverse())
        {
            var region = Region(Text(sample, "region"));
            long index = sample.GetProperty("index").GetInt64();
            var actual = population.Materialize(region, index);
            CompareBody(actual, sample.GetProperty("body"));
            Assert.Equal(actual, population.Materialize(region, index));
        }
        Assert.NotEqual(population.Materialize(MinorRegionKind.Belt, 7).Orbit,
            population.Materialize(MinorRegionKind.Belt, (1L << 32) + 7).Orbit);

        var synthetic = probes.RootElement.GetProperty("synthetic");
        var source = synthetic.GetProperty("regions")[0];
        long count = source.GetProperty("count").GetInt64();
        var bin = source.GetProperty("bins")[0];
        var g = new MinorRegion(MinorRegionKind.Outer, N(source, "a") * AuMetres, N(source, "b") * AuMetres,
            0, count, true, N(source, "dm"), [new(0, count, N(bin, "radius"), N(bin, "unit"))],
            0, 0, N(source, "density"), source.GetProperty("seed").GetInt32());
        var high = new MinorBodyPopulation(N(synthetic, "seed"), Text(synthetic, "host"), N(synthetic, "m"), 0, [g]);
        var ids = new HashSet<ulong>();
        foreach (var sample in probes.RootElement.GetProperty("highIndices").EnumerateArray())
        {
            long index = sample.GetProperty("index").GetInt64();
            var actual = high.Materialize(g.Kind, index);
            CompareBody(actual, sample.GetProperty("body"));
            Assert.True(ids.Add(actual.Id.Value));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => high.Materialize(g.Kind, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => high.Materialize(g.Kind, MinorBodyPopulation.MaxIndex + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => high.Materialize(MinorRegionKind.Comet, 0));
        foreach (var region in population.Regions)
            Assert.Throws<ArgumentOutOfRangeException>(() => population.Materialize(region.Kind, region.TotalCount));
        Report("indexed bodies");
    }

    [Fact]
    public void PopulationUsesBoundedBinsAndRejectsOverflow()
    {
        var (planetary, catalog) = LoadGenerators();
        var generator = new SecondarySystemGenerator(planetary, catalog);
        var intrinsic = planetary.Generate(new(42, Automatic: false));
        var pop = generator.Complete(intrinsic).MinorBodies;
        // Warm each path before measuring allocations on this thread.
        generator.Complete(intrinsic);
        _ = pop.Materialize(MinorRegionKind.Belt, 0);
        long previous = GC.GetAllocatedBytesForCurrentThread();
        var repeated = generator.Complete(intrinsic).MinorBodies;
        long builtBytes = GC.GetAllocatedBytesForCurrentThread() - previous;
        previous = GC.GetAllocatedBytesForCurrentThread();
        double checksum = 0;
        for (int i = 0; i < 256; i++)
            checksum += pop.Materialize(MinorRegionKind.Belt, (1L << 32) + i).MassKg;
        long indexingBytes = GC.GetAllocatedBytesForCurrentThread() - previous;
        Assert.True(checksum > 0);
        Assert.InRange(builtBytes, 0, 64 * 1024);
        Assert.Equal(0L, indexingBytes);
        Assert.Equal(pop.BudgetKg, repeated.BudgetKg);
        foreach (var (a, b) in pop.Regions.Zip(repeated.Regions))
        {
            Assert.Equal(a with { Bins = [] }, b with { Bins = [] });
            Assert.Equal(a.Bins.AsEnumerable(), b.Bins.AsEnumerable());
            Assert.InRange(a.Bins.Length, 1, 24);
            Assert.True(a.Count > uint.MaxValue);
        }
        var overflow = new SecondarySystemGenerator(planetary,
            catalog with { MinorBodies = catalog.MinorBodies with { RetainedFraction = 1e8 } });
        Assert.Throws<OverflowException>(() => overflow.Complete(intrinsic));
        output.WriteLine($"Allocated {builtBytes} bytes to build, {indexingBytes} bytes for 256 indexed bodies.");
    }

    [Fact]
    public void RotationAndSatelliteDrawChangesDoNotShiftOtherStreams()
    {
        var (planetary, catalog) = LoadGenerators();
        var intrinsic = planetary.Generate(new(31));
        var baseline = new SecondarySystemGenerator(planetary, catalog).Complete(intrinsic);
        var spins = new SecondarySystemGenerator(planetary, catalog with
        {
            Rotation = catalog.Rotation with { ExtremeTiltChance = 1, LockingEfficiency = 0 },
        }).Complete(intrinsic);
        var satellites = new SecondarySystemGenerator(planetary, catalog with
        {
            Satellites = catalog.Satellites with
            {
                MoonChanceRock = 0, MoonChanceGas = 0, RingChanceRock = 0, RingChanceGas = 0,
            },
        }).Complete(intrinsic);

        Assert.Contains(baseline.Planets, p => p.Satellites.Moons.Length != 0 && p.Satellites.Ring is not null);
        Assert.Contains(baseline.Planets.Zip(spins.Planets), pair => pair.First.Rotation != pair.Second.Rotation);
        foreach (var (a, b) in baseline.Planets.Zip(spins.Planets))
        {
            Assert.Equal(a.Satellites with { Moons = [] }, b.Satellites with { Moons = [] });
            Assert.Equal(a.Satellites.Moons.Select(m => m with { Rotation = default }),
                b.Satellites.Moons.Select(m => m with { Rotation = default }));
        }
        Assert.All(satellites.Planets, p =>
        {
            Assert.Empty(p.Satellites.Moons);
            Assert.Null(p.Satellites.Ring);
        });
        Assert.Equal(baseline.Planets.Select(p => p.Rotation), satellites.Planets.Select(p => p.Rotation));
        foreach (var alternative in new[] { spins, satellites })
        {
            Assert.Same(baseline.Intrinsic, alternative.Intrinsic);
            Assert.Equal(baseline.MinorBodies.BudgetKg, alternative.MinorBodies.BudgetKg);
            foreach (var (a, b) in baseline.MinorBodies.Regions.Zip(alternative.MinorBodies.Regions))
            {
                Assert.Equal(a with { Bins = [] }, b with { Bins = [] });
                Assert.Equal(a.Bins.AsEnumerable(), b.Bins.AsEnumerable());
                Assert.Equal(baseline.MinorBodies.Materialize(a.Kind, a.TotalCount - 1),
                    alternative.MinorBodies.Materialize(b.Kind, b.TotalCount - 1));
            }
        }
    }

    private void ComparePlanet(PlanetSecondaries value, JsonElement expected)
    {
        Assert.Equal(expected.GetProperty("i").GetInt32(), value.Planet.Ordinal);
        CompareRotation(value.Rotation, expected.GetProperty("rotation"));
        var s = expected.GetProperty("satellites");
        var native = value.Satellites;
        double radius = value.Planet.RadiusM;
        Near(native.HillRadiusM / radius, N(s, "hill"), "hill");
        Near(native.RocheLimitM / radius, N(s, "roche"), "roche");
        Near(native.OuterLimitM / radius, N(s, "outer"), "outer");
        Near(native.ResidualMoonBudgetKg / EarthMassKg, N(s, "residual"), "moon residual");
        var ring = s.GetProperty("ring");
        if (ring.ValueKind == JsonValueKind.Null)
            Assert.Null(native.Ring);
        else
        {
            var r = Assert.IsType<PlanetRing>(native.Ring);
            Near(r.InnerRadiusM / radius, N(ring, "inner"), "ring.inner");
            Near(r.OuterRadiusM / radius, N(ring, "outer"), "ring.outer");
            Near(r.IceFraction, N(ring, "ice"), "ring.ice");
            Near(r.Opacity, N(ring, "opacity"), "ring.opacity");
            Assert.Equal(N(ring, "seed"), r.LegacySeed);
            Near(r.MassKg / EarthMassKg, N(ring, "mass"), "ring.mass");
        }
        var stats = s.GetProperty("stats");
        Assert.Equal(stats.GetProperty("preserved").GetInt32(), native.Placement.Preserved);
        Assert.Equal(stats.GetProperty("moved").GetInt32(), native.Placement.Moved);
        Assert.Equal(stats.GetProperty("rejected").GetInt32(), native.Placement.Rejected);
        Near(native.Placement.RejectedMassKg / EarthMassKg, N(stats, "rejectedMass"), "rejected mass");
        var moons = s.GetProperty("moons");
        Assert.Equal(moons.GetArrayLength(), native.Moons.Length);
        Assert.Equal(native.Moons.Length, native.Moons.Select(moon => moon.Id).Distinct().Count());
        for (int i = 0; i < native.Moons.Length; i++)
        {
            var m = native.Moons[i];
            var expectedMoon = moons[i];
            Assert.Equal(expectedMoon.GetProperty("i").GetInt32(), m.Ordinal);
            Assert.Equal(expectedMoon.GetProperty("seed").GetInt32(), m.LegacySeed);
            Assert.Equal("lua", Text(expectedMoon, "type"));
            Assert.Equal(Text(expectedMoon, "composition"), m.Composition == PlanetComposition.VolatileRich
                ? "volatile-rich" : "rock-dominated");
            Near(m.MassKg / EarthMassKg, N(expectedMoon, "m"), "moon.mass");
            Near(m.RadiusM / EarthRadiusM, N(expectedMoon, "radius"), "moon.radius");
            Near(m.GasFraction, N(expectedMoon, "g"), "moon.gas");
            Near(m.IceFraction, N(expectedMoon, "ice"), "moon.ice");
            Near(m.HostOrbitM / AuMetres, N(expectedMoon, "a"), "moon.host orbit");
            Near(m.FormationOrbitM / AuMetres, N(expectedMoon, "formationAU"), "moon.formation orbit");
            Near(m.TemperatureK, N(expectedMoon, "temp"), "moon temperature");
            Near(m.OrbitM / radius, N(expectedMoon, "orbitR"), "moon.orbit");
            Near(m.OrbitPeriodSeconds / 3600, N(expectedMoon, "orbitHours"), "moon.orbitHours");
            CompareRotation(m.Rotation, expectedMoon.GetProperty("rotation"));
            Assert.InRange(m.OrbitM, native.RocheLimitM, native.OuterLimitM);
            if (i > 0)
                Assert.True(m.OrbitM > native.Moons[i - 1].OrbitM);
        }
    }

    private void CompareRotation(BodyRotation value, JsonElement expected)
    {
        Near(value.PeriodSeconds / 3600, N(expected, "hours"), "rotation.hours");
        Near(value.StellarOrbitPeriodSeconds / 3600, N(expected, "orb"), "rotation.orb");
        Near(value.AxialTiltRadians * (180 / Math.PI), N(expected, "tilt"), "rotation.tilt");
        Assert.Equal(N(expected, "tilt") > 90, value.Retrograde);
        Near(value.RotationParameter, N(expected, "q"), "rotation.q");
        Near(value.Flattening, N(expected, "flattening"), "rotation.flattening");
        Assert.Equal(expected.GetProperty("locked").GetBoolean(), value.Locked);
        Near(value.LockTimeSeconds / GyrSeconds, N(expected, "lockGyr"), "rotation.lockGyr");
        Assert.Equal(N(expected, "phase"), value.PhaseRadians);
        Near(value.AngularVelocityRadiansPerSecond, N(expected, "omega"), "rotation.omega");
        Near(value.AngularMomentumKgM2PerSecond, N(expected, "angularMomentum"), "rotation.angularMomentum");
    }

    private void ComparePopulation(MinorBodyPopulation pop, JsonElement expected, JsonElement bins)
    {
        Assert.Equal(Text(expected, "host"), pop.Host);
        Near(pop.BudgetKg, N(expected, "budget"), "minor budget");
        var regions = expected.GetProperty("regions");
        Assert.Equal(regions.GetArrayLength(), pop.Regions.Length);
        Assert.True(pop.Regions.Sum(g => g.BudgetKg) <= pop.BudgetKg * (1 + 1e-12));
        for (int i = 0; i < pop.Regions.Length; i++)
        {
            var region = pop.Regions[i];
            var source = regions[i];
            Assert.Equal(Region(Text(source, "id")), region.Kind);
            Assert.Equal(Text(source, "id"), Text(source, "kind"));
            Assert.Equal(source.GetProperty("count").GetInt64(), region.Count);
            Assert.Equal(source.GetProperty("dwarf").GetInt32() != 0, region.HasDwarf);
            Assert.Equal(source.GetProperty("seed").GetInt32(), region.LegacySeed);
            Near(region.InnerM / AuMetres, N(source, "a"), "region inner");
            Near(region.OuterM / AuMetres, N(source, "b"), "region outer");
            Near(region.DensityKgPerM3, N(source, "density"), "region density");
            Near(region.BudgetKg, N(source, "mass"), "region mass");
            Near(region.DwarfMassKg, N(source, "dm"), "region dwarf mass");
            Near(region.AllocatedKg, N(source, "allocated"), "region allocated");
            Near(region.ResidualKg, N(source, "residual"), "region residual", N(source, "mass"));
            Near(region.AllocatedKg + region.ResidualKg, region.BudgetKg, "region closure");
            Assert.Equal(Text(source, "id"), Text(bins[i], "id"));
            var expectedBins = bins[i].GetProperty("bins");
            Assert.Equal(expectedBins.GetArrayLength(), region.Bins.Length);
            long count = 0;
            double allocated = region.DwarfMassKg;
            for (int j = 0; j < region.Bins.Length; j++)
            {
                var bin = region.Bins[j];
                Assert.Equal(expectedBins[j].GetProperty("start").GetInt64(), bin.Start);
                Assert.Equal(expectedBins[j].GetProperty("count").GetInt64(), bin.Count);
                Near(bin.RadiusM, N(expectedBins[j], "radius"), "bin radius");
                Near(bin.UnitMassKg, N(expectedBins[j], "unit"), "bin unit mass");
                Assert.Equal(count, bin.Start);
                Assert.Equal(bin.UnitMassKg, pop.Materialize(region.Kind, bin.Start).MassKg);
                count += bin.Count;
                allocated += bin.Count * bin.UnitMassKg;
            }
            Assert.Equal(region.Count, count);
            Near(allocated, region.AllocatedKg, "sum of bin masses");
            var ids = new HashSet<ulong>();
            foreach (var sample in source.GetProperty("samples").EnumerateArray())
            {
                var body = pop.Materialize(region.Kind, ParseIndex(sample));
                CompareBody(body, sample);
                Assert.True(ids.Add(body.Id.Value));
                Assert.True(body.Orbit.SemimajorAxisM * (1 - body.Orbit.Eccentricity) >= region.InnerM * (1 - 1e-12));
                Assert.True(body.Orbit.SemimajorAxisM * (1 + body.Orbit.Eccentricity) <= region.OuterM * (1 + 1e-12));
            }
        }
    }

    private void CompareBody(MinorBody actual, JsonElement expected)
    {
        var parts = Text(expected, "id").Split(':');
        Assert.Equal(double.Parse(parts[0], CultureInfo.InvariantCulture), actual.Identity.SystemSeed);
        Assert.Equal(Region(parts[1]), actual.Identity.Region);
        Assert.Equal(ParseIndex(expected), actual.Identity.Index);
        Assert.Equal(Text(expected, "parent"), actual.Parent);
        Assert.Equal(Text(expected, "kind"), actual.Kind switch
        {
            MinorBodyKind.Asteroid => "asteroid",
            MinorBodyKind.Comet => "comet",
            MinorBodyKind.DwarfCandidate => "dwarf candidate",
            _ => throw new ArgumentOutOfRangeException(),
        });
        Near(actual.MassKg, N(expected, "massKg"), "minor mass");
        Near(actual.RadiusM, N(expected, "radiusM"), "minor radius");
        Near(actual.IceFraction, N(expected, "ice"), "minor ice");
        Near(actual.RotationPeriodSeconds / 3600, N(expected, "rotationHours"), "minor rotation");
        var shape = expected.GetProperty("shape");
        Near(actual.Shape.X, shape[0].GetDouble(), "minor shape X");
        Near(actual.Shape.Y, shape[1].GetDouble(), "minor shape Y");
        Near(actual.Shape.Z, shape[2].GetDouble(), "minor shape Z");
        var orbit = expected.GetProperty("o");
        Near(actual.Orbit.SemimajorAxisM, N(orbit, "a"), "minor orbit");
        Near(actual.Orbit.Eccentricity, N(orbit, "e"), "minor eccentricity");
        Near(actual.Orbit.GravitationalParameterM3PerS2, N(orbit, "mu"), "minor orbital mu");
        Near(actual.Orbit.InclinationRadians, N(orbit, "i"), "minor inclination");
        Near(actual.Orbit.AscendingNodeRadians, N(orbit, "Omega"), "minor node");
        Near(actual.Orbit.ArgumentOfPeriapsisRadians, N(orbit, "omega"), "minor periapsis");
        Near(actual.Orbit.MeanAnomalyRadians, N(orbit, "M0"), "minor anomaly");
    }

    private void Near(double actual, double expected, string field, double scale = 0)
    {
        double error = Math.Abs(actual - expected) / Math.Max(1, Math.Max(scale, Math.Abs(expected)));
        if (error > _worst)
            (_worst, _worstField) = (error, field);
        Assert.True(error <= 1e-12, $"{field}: expected {expected:R}, actual {actual:R}, scaled error {error:E}");
    }

    private void Report(string label) => output.WriteLine($"{label}: worst scaled error {_worst:E} at {_worstField}");
    private static long ParseIndex(JsonElement item) => long.Parse(Text(item, "id").Split(':')[2], CultureInfo.InvariantCulture);
    private static MinorRegionKind Region(string value) => Enum.Parse<MinorRegionKind>(value, ignoreCase: true);
    private static double N(JsonElement value, string key) => value.GetProperty(key).GetDouble();
    private static string Text(JsonElement value, string key) => value.GetProperty(key).GetString()!;
    private static StellarGenerationInput ParseInput(JsonElement input) => new(N(input, "seed"),
        Text(input, "population") == "auto", N(input, "mass") * SolarMassKg, N(input, "metal"),
        N(input, "disk"), N(input, "life") * MyrSeconds);
    private static Stream Open(string file) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, file));

    private static JsonDocument Read(string file)
    {
        using var stream = Open(file);
        return JsonDocument.Parse(stream);
    }

    private static (PlanetarySystemGenerator Planetary, SecondaryBodyCatalog Catalog) LoadGenerators()
    {
        using var stellar = Open("stellar.v1.json");
        using var disk = Open("disk.v1.json");
        using var formation = Open("formation.v1.json");
        using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        return (new(StellarCatalog.Load(stellar), DiskCatalog.Load(disk), FormationCatalog.Load(formation),
            PlanetCatalog.Load(planets)), SecondaryBodyCatalog.Load(secondary));
    }
}
