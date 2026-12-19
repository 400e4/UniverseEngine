using System.Collections.Immutable;
using System.Text.Json;
using Universe.Generation;
using Xunit.Abstractions;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.PlanetarySystemGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class PlanetarySystemParityTests(ITestOutputHelper output)
{
    private double _worst;
    private string _worstField = "";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void CanonicalSystemsPreserveEarlierCheckpointsAndMatchArchivedPlanets(int index)
    {
        var catalogs = LoadCatalogs();
        using var canonical = Read("generation-fixtures.v1.json");
        using var probes = Read("planet-probes.v1.json");
        using var earlier = Read("formation-probes.v1.json");
        var reference = canonical.RootElement.GetProperty("cases")[index];
        var checkpoint = probes.RootElement.GetProperty("canonicalBirth")[index];
        var input = Input(reference.GetProperty("input"));
        Assert.Equal(input, Input(checkpoint.GetProperty("input")));

        var generator = catalogs.CreateGenerator();
        var actual = generator.Generate(input);
        // StellarParityTests compares the full standalone result against the same canonical cases.
        var stellar = new StellarGenerator(catalogs.Stellar).Generate(input);
        Assert.Equal(stellar with { Multiple = null }, actual.Stellar with { Multiple = null });
        Assert.Equal(stellar.Multiple?.Stars.ToArray(), actual.Stellar.Multiple?.Stars.ToArray());
        if (stellar.Multiple is { } multiple)
            Assert.Equal(multiple with { Stars = [] }, actual.Stellar.Multiple! with { Stars = [] });

        var formation = new PlanetaryFormationGenerator(catalogs.Disk, catalogs.Formation).Generate(stellar);
        CompareFormation(formation, actual.Formation);
        var continuation = actual.Formation.Continuation;
        Assert.Equal(N(earlier.RootElement.GetProperty("cases")[index].GetProperty("final"), "next"),
            continuation.NextDouble());

        CompareSystem(actual, checkpoint.GetProperty("birth"), reference.GetProperty("planets"),
            reference.GetProperty("history"), N(reference.GetProperty("formation"), "snow"), checkpoint);
        var budget = reference.GetProperty("formation");
        Near(actual.Formation.Disk.SolidKg / EarthMassKg, N(budget, "solid"), "disk.solid");
        Near(actual.Formation.Disk.GasKg / EarthMassKg, N(budget, "gas"), "disk.gas");
        Near(actual.Formation.LostSolidKg / EarthMassKg, N(budget, "lostSolid"), "formation.lostSolid");
        Near(actual.Formation.LostGasKg / EarthMassKg, N(budget, "lostGas"), "formation.lostGas");
        Assert.Equal(budget.GetProperty("initial").GetInt32(), actual.Formation.InitialCount);
        Assert.Equal(budget.GetProperty("merged").GetInt32(), actual.Formation.Merged);
        Assert.Equal(budget.GetProperty("ejected").GetInt32(), actual.Formation.Ejected);

        var replay = generator.Generate(input);
        CompareFormation(actual.Formation, replay.Formation);
        Assert.Equal(actual.BirthPlanets.AsEnumerable(), replay.BirthPlanets.AsEnumerable());
        Assert.Equal(actual.Planets.AsEnumerable(), replay.Planets.AsEnumerable());
        Assert.Equal(actual.History?.Lost.ToArray(), replay.History?.Lost.ToArray());
        Report($"canonical case {index}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void AdditionalSystemsMatchArchivedEvolution(int index)
    {
        using var probes = Read("planet-probes.v1.json");
        var expected = probes.RootElement.GetProperty("additional")[index];
        var source = expected.GetProperty("input");
        var input = Input(source);
        var catalogs = LoadCatalogs();
        DiskBounds? bounds = source.TryGetProperty("bounds", out var limits)
            ? new(limits[0].GetDouble() * AuMetres, limits[1].GetDouble() * AuMetres)
            : null;
        if (expected.TryGetProperty("evolution", out var evolution))
        {
            var defaults = catalogs.Stellar.Evolution;
            catalogs = catalogs with { Stellar = catalogs.Stellar with { Evolution = defaults with
            {
                EngulfFactor = Optional(evolution, "engulfFactor") ?? defaults.EngulfFactor,
                SupernovaSurvival = evolution.TryGetProperty("supernovaSurvival", out var survival)
                    ? survival.GetBoolean() : defaults.SupernovaSurvival,
            }}};
        }
        if (expected.TryGetProperty("thermal", out var thermal))
        {
            var defaults = catalogs.Disk.Thermal;
            catalogs = catalogs with { Disk = catalogs.Disk with { Thermal = defaults with
            {
                EarthTemperature = Optional(thermal, "earthTemperature") ?? defaults.EarthTemperature,
                LuminosityExponent = Optional(thermal, "luminosityExponent") ?? defaults.LuminosityExponent,
            }}};
        }

        var actual = catalogs.CreateGenerator().Generate(input, bounds);
        CompareSystem(actual, expected.GetProperty("birth"), expected.GetProperty("planets"),
            expected.GetProperty("history"), N(expected, "snow"), expected);
        Assert.Equal(expected.GetProperty("zones").GetInt32(), actual.Formation.Zones.Length);
        var star = expected.GetProperty("stellar");
        Assert.Equal(Text(star, "stage"), actual.Stellar.Primary.Stage);
        Near(actual.Stellar.CurrentHost.TemperatureK, N(star, "temperature"), "stellar.temperature");
        Near(actual.Stellar.CurrentHost.MassKg / SolarMassKg, N(star, "mass"), "stellar.mass");
        Near(actual.Stellar.CurrentHost.LuminosityW / SolarLuminosityW, N(star, "luminosity"), "stellar.luminosity");
        NearOptional(actual.Stellar.Primary.Birth.LifetimeSeconds / GyrSeconds, star, "lifetime");
        if (actual.Formation.Disk.Zones.IsEmpty)
            Assert.Equal(actual.Formation.Disk.Continuation, actual.Formation.Continuation);
        Report(Text(expected, "name")!);
    }

    [Fact]
    public void SourceClassificationThresholdsAreInclusiveWhereSpecified()
    {
        using var probes = Read("planet-probes.v1.json");
        var catalogs = LoadCatalogs();
        foreach (var item in probes.RootElement.GetProperty("projectionBoundaries").EnumerateArray())
        {
            var e = item.GetProperty("embryo");
            var precursor = new PlanetaryPrecursor(default, e.GetProperty("i").GetInt32(),
                N(e, "a") * AuMetres, N(e, "formationAU") * AuMetres,
                N(e, "core") * EarthMassKg, N(e, "iceMass") * EarthMassKg, N(e, "env") * EarthMassKg,
                N(e, "birth") * MyrSeconds, N(e, "isolation") * EarthMassKg, null, N(e, "target") * EarthMassKg);
            var overridden = catalogs with { Disk = catalogs.Disk with
            {
                Thermal = catalogs.Disk.Thermal with { EarthTemperature = N(item, "kelvin") },
            }};
            var projected = overridden.CreateGenerator().ProjectBirthPlanet(precursor, SolarLuminosityW);
            ComparePlanet(projected, item.GetProperty("planet"));
        }
        Report("synthetic classification thresholds");
    }

    private void CompareSystem(PlanetarySystem actual, JsonElement birth, JsonElement current,
        JsonElement history, double snow, JsonElement checkpoint)
    {
        Near(actual.HostLuminosityW / SolarLuminosityW, N(checkpoint, "L"), "system.L");
        Near(actual.SnowLineM / AuMetres, snow, "system.snow");
        NearOptional(actual.FormationSnowLineM / AuMetres, checkpoint, "formationSnow");
        Assert.Equal(actual.Formation.Precursors.AsEnumerable(), actual.BirthPlanets.Select(p => p.Precursor));
        ComparePlanets(actual.BirthPlanets, birth);
        ComparePlanets(actual.Planets, current);
        var byOrdinal = actual.BirthPlanets.ToDictionary(p => p.Ordinal);
        Assert.Equal(byOrdinal.Count, actual.BirthPlanets.Select(p => p.Id).Distinct().Count());
        foreach (var p in actual.Planets)
            Assert.Equal(byOrdinal[p.Ordinal].Precursor, p.Precursor);

        if (history.ValueKind == JsonValueKind.Null)
        {
            Assert.Null(actual.History);
            Assert.Equal(actual.BirthPlanets, actual.Planets);
            return;
        }
        var nativeHistory = Assert.IsType<PlanetEvolutionHistory>(actual.History);
        Assert.Equal(Text(history, "stage"), nativeHistory.Stage);
        var losses = history.GetProperty("lost");
        Assert.Equal(losses.GetArrayLength(), nativeHistory.Lost.Length);
        for (int i = 0; i < nativeHistory.Lost.Length; i++)
        {
            var lost = nativeHistory.Lost[i];
            Assert.Equal(losses[i].GetProperty("i").GetInt32(), lost.Ordinal);
            Assert.Equal(Text(losses[i], "reason"), lost.Reason switch
            {
                PlanetLossReason.Engulfed => "engulfed",
                PlanetLossReason.Supernova => "supernova",
                PlanetLossReason.MultipleEvolutionUnresolved => "multiple evolution unresolved",
                _ => throw new ArgumentOutOfRangeException(),
            });
            Assert.Equal(byOrdinal[lost.Ordinal].Id, lost.Id);
        }
        Assert.Equal(byOrdinal.Keys.Order(), actual.Planets.Select(p => p.Ordinal)
            .Concat(nativeHistory.Lost.Select(p => p.Ordinal)).Order());
    }

    private void ComparePlanets(ImmutableArray<PlanetState> actual, JsonElement expected)
    {
        Assert.Equal(expected.GetArrayLength(), actual.Length);
        for (int i = 0; i < actual.Length; i++)
            ComparePlanet(actual[i], expected[i]);
    }

    private void ComparePlanet(PlanetState p, JsonElement expected)
    {
        Assert.Equal(expected.GetProperty("i").GetInt32(), p.Ordinal);
        var e = p.Precursor;
        Near(p.OrbitM / AuMetres, N(expected, "a"), "a");
        Near(e.FormationOrbitM / AuMetres, N(expected, "formationAU"), "formationAU");
        Near(e.CoreKg / EarthMassKg, N(expected, "core"), "core");
        Near(e.EnvelopeKg / EarthMassKg, N(expected, "env"), "env");
        Near(e.IceKg / EarthMassKg, N(expected, "iceMass"), "iceMass");
        Near(e.BirthSeconds / MyrSeconds, N(expected, "birth"), "birth");
        Near(e.IsolationKg / EarthMassKg, N(expected, "isolation"), "isolation");
        Near(e.EnvelopeTargetKg / EarthMassKg, N(expected, "target"), "target");
        NearOptional(e.CriticalTimeSeconds / MyrSeconds, expected, "criticalTime");
        Assert.Equal(e.CriticalTimeSeconds.HasValue, expected.TryGetProperty("runaway", out var runaway) && runaway.GetBoolean());
        Near(p.MassKg / EarthMassKg, N(expected, "m"), "m");
        Near(p.RadiusM / EarthRadiusM, N(expected, "radius"), "radius");
        Near(p.GasFraction, N(expected, "g"), "g");
        Near(p.IceFraction, N(expected, "ice"), "ice");
        Near(p.TemperatureK, N(expected, "temp"), "temp");
        NearOptional(p.BirthOrbitM / AuMetres, expected, "birthOrbit");
        NearOptional(p.BirthTemperatureK, expected, "birthTemp");
        Assert.Equal(Text(expected, "type"), p.Class switch
        {
            PlanetClass.Rocky => "rocky",
            PlanetClass.SubNeptune => "subNeptune",
            PlanetClass.Giant => "giant",
            _ => throw new ArgumentOutOfRangeException(),
        });
        Assert.Equal(Text(expected, "composition"), p.Composition switch
        {
            PlanetComposition.RockDominated => "rock-dominated",
            PlanetComposition.VolatileRich => "volatile-rich",
            _ => throw new ArgumentOutOfRangeException(),
        });
        Assert.Equal(Text(expected, "thermalRegime"), p.ThermalRegime.ToString().ToLowerInvariant());
        Assert.True(p.MassKg > 0 && p.RadiusM > 0 && p.OrbitM > 0 && p.TemperatureK >= 0);
        Assert.InRange(p.GasFraction, 0, 1);
        Assert.InRange(p.IceFraction, 0, 1);
    }

    private static void CompareFormation(FormationSimulationResult expected, FormationSimulationResult actual)
    {
        Assert.Equal(expected with { Disk = actual.Disk, Precursors = [], Zones = [], CriticalEvents = [], Encounters = [], Escapes = [] },
            actual with { Precursors = [], Zones = [], CriticalEvents = [], Encounters = [], Escapes = [] });
        Assert.Equal(expected.Disk with { Zones = [] }, actual.Disk with { Zones = [] });
        Assert.Equal(expected.Disk.Zones.AsEnumerable(), actual.Disk.Zones.AsEnumerable());
        Assert.Equal(expected.Precursors.AsEnumerable(), actual.Precursors.AsEnumerable());
        Assert.Equal(expected.Zones.AsEnumerable(), actual.Zones.AsEnumerable());
        Assert.Equal(expected.CriticalEvents.AsEnumerable(), actual.CriticalEvents.AsEnumerable());
        Assert.Equal(expected.Encounters.AsEnumerable(), actual.Encounters.AsEnumerable());
        Assert.Equal(expected.Escapes.AsEnumerable(), actual.Escapes.AsEnumerable());
    }

    private void NearOptional(double? actual, JsonElement expected, string key)
    {
        if (Optional(expected, key) is { } value)
            Near(Assert.IsType<double>(actual), value, key);
        else
            Assert.Null(actual);
    }

    private void Near(double actual, double expected, string field)
    {
        double scaled = Math.Abs(actual - expected) / Math.Max(1, Math.Abs(expected));
        if (scaled > _worst)
            (_worst, _worstField) = (scaled, field);
        Assert.True(scaled <= 1e-12, $"{field}: expected {expected:R}, actual {actual:R}, scaled error {scaled:E}");
    }

    private void Report(string name) => output.WriteLine($"{name}: worst scaled error {_worst:E} at {_worstField}");
    private static double N(JsonElement value, string key) => value.GetProperty(key).GetDouble();
    private static double? Optional(JsonElement value, string key) =>
        value.TryGetProperty(key, out var number) ? number.GetDouble() : null;
    private static string? Text(JsonElement value, string key) =>
        value.TryGetProperty(key, out var text) ? text.GetString() : null;
    private static StellarGenerationInput Input(JsonElement p) => new(N(p, "seed"), Text(p, "population") == "auto",
        N(p, "mass") * SolarMassKg, N(p, "metal"), N(p, "disk"), N(p, "life") * MyrSeconds);
    private static Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
    private static JsonDocument Read(string name)
    {
        using var stream = Open(name);
        return JsonDocument.Parse(stream);
    }

    private static Catalogs LoadCatalogs()
    {
        using var stellar = Open("stellar.v1.json");
        using var disk = Open("disk.v1.json");
        using var formation = Open("formation.v1.json");
        using var planet = Open("planet.v1.json");
        return new(StellarCatalog.Load(stellar), DiskCatalog.Load(disk), FormationCatalog.Load(formation), PlanetCatalog.Load(planet));
    }

    private sealed record Catalogs(StellarCatalog Stellar, DiskCatalog Disk, FormationCatalog Formation, PlanetCatalog Planet)
    {
        public PlanetarySystemGenerator CreateGenerator() => new(Stellar, Disk, Formation, Planet);
    }
}
