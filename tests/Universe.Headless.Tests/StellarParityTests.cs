using System.Text.Json;
using Universe.Generation;
using Xunit.Abstractions;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class StellarParityTests(ITestOutputHelper output)
{
    private double _worstScaledError;

    [Fact]
    public void LegacyRngMatchesArchivedJs()
    {
        using var probes = Read("stellar-probes.v1.json");
        foreach (var probe in probes.RootElement.GetProperty("rng").EnumerateArray())
        {
            uint seed = LegacyMulberry32V1.CoerceSeed(Number(probe, "seed"));
            var integer = new LegacyMulberry32V1(seed);
            var fraction = new LegacyMulberry32V1(seed);
            foreach (var value in probe.GetProperty("values").EnumerateArray())
            {
                Assert.Equal(value.GetUInt32(), integer.NextUInt32());
                Assert.Equal(value.GetUInt32() / 4294967296.0, fraction.NextDouble());
            }
        }
        Assert.Equal(uint.MaxValue, LegacyMulberry32V1.CoerceSeed(-1.9));
        Assert.Equal(0u, LegacyMulberry32V1.CoerceSeed(double.PositiveInfinity));
    }

    [Fact]
    public void CanonicalSystemsMatchArchivedFixtures()
    {
        var generator = new StellarGenerator(LoadCatalog());
        using var fixture = Read("generation-fixtures.v1.json");
        foreach (var item in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var source = item.GetProperty("input");
            var input = new StellarGenerationInput(Number(source, "seed"), Text(source, "population") == "auto",
                Number(source, "mass") * SolarMassKg, Number(source, "metal"), Number(source, "disk"),
                Number(source, "life") * MyrSeconds);
            var system = generator.Generate(input);
            CheckSystem(system, item, null);
            var replay = generator.Generate(input);
            Assert.Equal(system.CurrentHost, replay.CurrentHost);
            Assert.Equal(system.Formation, replay.Formation);
            Assert.Equal(system.Primary, replay.Primary);
            Assert.Equal(system.Multiple?.Stars.ToArray(), replay.Multiple?.Stars.ToArray());
            if (!input.Automatic)
            {
                Assert.Null(system.Primary.Stage);
                Assert.Null(system.Primary.Birth.LifetimeSeconds);
                Assert.Equal(input.DiskPercent, system.Formation.DiskPercent);
                Assert.Equal(input.DiskLifetimeSeconds, system.Formation.DiskLifetimeSeconds);
            }
        }
        Report();
    }

    [Fact]
    public void TripleAndSyntheticEvolutionMatchArchivedJs()
    {
        var generator = new StellarGenerator(LoadCatalog());
        using var fixture = Read("stellar-probes.v1.json");
        var triple = fixture.RootElement.GetProperty("triple");
        var system = generator.Generate(new(Number(triple, "seed")));
        CheckSystem(system, triple, Number(triple, "L"));
        Assert.Equal(3, system.Multiple!.Stars.Length);
        foreach (var probe in fixture.RootElement.GetProperty("syntheticEvolution").EnumerateArray())
        {
            var source = probe.GetProperty("birth");
            var birth = new StellarBirth(new(Number(source, "mass") * SolarMassKg,
                Number(source, "radiusSolar") * SolarRadiusM, Number(source, "luminosity") * SolarLuminosityW,
                Number(source, "temperature"), default, new(Text(source, "spectralClass"),
                    source.GetProperty("subtype").GetInt32(), Text(source, "luminosityClass"))),
                Number(source, "age") * GyrSeconds, Number(source, "metal"), Number(source, "lifetime") * GyrSeconds,
                Number(source, "activity"), Number(source, "disk"), Number(source, "diskLife") * MyrSeconds);
            var evolved = generator.Evolve(birth);
            CheckStar(evolved, evolved.Properties, probe.GetProperty("evolved"));
        }
        Report();
    }

    [Fact]
    public void CatalogLoadsVersionedDefaultsAndRejectsUnsupportedVersions()
    {
        var catalog = LoadCatalog();
        Assert.Equal(1, catalog.Version);
        Assert.Equal(5772, catalog.Stellar.SolarKelvin);
        Assert.Equal(.08, catalog.Population.MinMass);
        Assert.Equal(60, catalog.Population.MaxMass);
        Assert.Equal(.12, catalog.Evolution.GiantFraction);
        Assert.Equal(.32, catalog.Multiple.BinaryChance);
        Assert.Equal(3.5, catalog.ManualLuminosityExponent);
        using var unsupported = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(catalog with { Version = 2 },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Assert.Throws<InvalidDataException>(() => StellarCatalog.Load(unsupported));
    }

    private void CheckSystem(StellarSystem system, JsonElement expected, double? totalLuminosity)
    {
        var stellar = expected.GetProperty("stellar");
        CheckStar(system.Primary, system.CurrentHost, stellar);
        Assert.Equal(system.FormationHost.Properties.MassKg, system.Formation.MassKg);
        var multiple = expected.GetProperty("multiple");
        double total = Number(stellar, "luminosity");
        if (multiple.ValueKind == JsonValueKind.Null)
        {
            Assert.Null(system.Multiple);
        }
        else
        {
            var actual = Assert.IsType<MultipleStarSystem>(system.Multiple);
            var stars = multiple.GetProperty("stars").EnumerateArray().ToArray();
            Assert.Equal(Text(multiple, "mode"), actual.Mode);
            Assert.Equal(stars.Length, actual.Stars.Length);
            for (int i = 0; i < stars.Length; i++) CheckStar(actual.Stars[i], actual.Stars[i].Properties, stars[i]);
            Near(actual.SeparationM / AuMetres, Number(multiple, "a"));
            Near(actual.Eccentricity, Number(multiple, "e"));
            var outer = multiple.GetProperty("outer");
            if (outer.ValueKind == JsonValueKind.Null) Assert.Null(actual.OuterSeparationM);
            else Near(actual.OuterSeparationM!.Value / AuMetres, outer.GetDouble());
            var bounds = multiple.GetProperty("bounds");
            Near(actual.InnerBoundM / AuMetres, bounds[0].GetDouble());
            if (bounds[1].ValueKind == JsonValueKind.String)
            {
                Assert.Equal("Infinity", bounds[1].GetString());
                Assert.True(double.IsPositiveInfinity(actual.OuterBoundM));
            }
            else Near(actual.OuterBoundM / AuMetres, bounds[1].GetDouble());
            Assert.Equal(stars.Any(star => Text(star, "stage") != "main sequence"), actual.AnyComponentEvolved);
            int hostCount = actual.Mode == "P" ? 2 : 1;
            total = stars.Take(hostCount).Sum(star => Number(star, "luminosity"));
            Near(system.FormationHost.Properties.MassKg / SolarMassKg,
                stars.Take(hostCount).Sum(star => Number(star, "initialMass")));
            Near(system.FormationHost.Properties.LuminosityW / SolarLuminosityW,
                stars.Take(hostCount).Sum(star => Number(star, "formationLuminosity")));
        }
        Near(system.TotalHostLuminosityW / SolarLuminosityW, totalLuminosity ?? total);
    }

    private void CheckStar(StellarState state, StellarProperties actual, JsonElement expected)
    {
        Near(actual.MassKg / SolarMassKg, Number(expected, "mass"));
        Near(actual.RadiusM / SolarRadiusM, Number(expected, "radiusSolar"));
        Near(actual.LuminosityW / SolarLuminosityW, Number(expected, "luminosity"));
        Near(actual.TemperatureK, Number(expected, "temperature"));
        Assert.True(actual.MassKg > 0 && actual.RadiusM > 0 && actual.LuminosityW >= 0 && actual.TemperatureK >= 0);
        var rgb = expected.GetProperty("rgb");
        Near(actual.Rgb.Red, rgb[0].GetDouble());
        Near(actual.Rgb.Green, rgb[1].GetDouble());
        Near(actual.Rgb.Blue, rgb[2].GetDouble());
        Assert.Equal(Text(expected, "spectralClass"), actual.Classification.SpectralClass);
        Assert.Equal(expected.GetProperty("subtype").GetInt32(), actual.Classification.Subtype);
        Assert.Equal(Text(expected, "luminosityClass"), actual.Classification.LuminosityClass);
        Assert.Equal(expected.TryGetProperty("stage", out var stage) ? stage.GetString() : null, state.Stage);
        Near(state.Birth.AgeSeconds / GyrSeconds, Number(expected, "age"));
        Near(state.Birth.MetallicityDex, Number(expected, "metal"));
        if (expected.TryGetProperty("initialMass", out var initialMass))
        {
            Near(state.Birth.Properties.MassKg / SolarMassKg, initialMass.GetDouble());
            Near(state.Birth.Properties.RadiusM / SolarRadiusM, Number(expected, "formationRadius"));
            Near(state.Birth.Properties.LuminosityW / SolarLuminosityW, Number(expected, "formationLuminosity"));
            Near(state.Birth.LifetimeSeconds!.Value / GyrSeconds, Number(expected, "lifetime"));
            Near(state.Birth.DiskPercent, Number(expected, "disk"));
            Near(state.Birth.DiskLifetimeSeconds / MyrSeconds, Number(expected, "diskLife"));
            Near(state.Birth.Activity!.Value, Number(expected, "activity"));
            Near(state.PeakRadiusM!.Value / SolarRadiusM, Number(expected, "peakR"));
            Near(state.PeakLuminosityW!.Value / SolarLuminosityW, Number(expected, "peakL"));
        }
        if (state.Stage == "black hole")
        {
            Assert.Equal(0, actual.LuminosityW);
            Assert.Equal(0, actual.TemperatureK);
            Assert.Equal(default, actual.Rgb);
        }
    }

    private void Near(double actual, double expected)
    {
        double error = Math.Abs(actual - expected) / Math.Max(1, Math.Abs(expected));
        _worstScaledError = Math.Max(_worstScaledError, error);
        Assert.True(error <= 1e-12, $"Expected {expected:R}, actual {actual:R}, scaled error {error:E}");
    }

    private void Report() => output.WriteLine($"Worst scaled numeric error: {_worstScaledError:E}");
    private static double Number(JsonElement value, string key) => value.GetProperty(key).GetDouble();
    private static string Text(JsonElement value, string key) => value.GetProperty(key).GetString()!;
    private static JsonDocument Read(string name) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name)));

    private static StellarCatalog LoadCatalog()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "stellar.v1.json"));
        return StellarCatalog.Load(stream);
    }
}
