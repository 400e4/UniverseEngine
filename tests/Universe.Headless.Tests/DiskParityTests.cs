using System.Text.Json;
using Universe.Generation;
using Xunit.Abstractions;
using static Universe.Generation.StellarUnits;
using static Universe.Generation.DiskGenerator;

namespace Universe.Headless.Tests;

public sealed class DiskParityTests(ITestOutputHelper output)
{
    private double _worst;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void MatchesArchivedBirthCheckpoint(int index)
    {
        using var diskFile = Open("disk.v1.json");
        using var stellarFile = Open("stellar.v1.json");
        using var fixtureFile = Open("disk-probes.v1.json");
        using var fixture = JsonDocument.Parse(fixtureFile);
        var catalog = DiskCatalog.Load(diskFile);
        var stars = new StellarGenerator(StellarCatalog.Load(stellarFile));
        var disk = new DiskGenerator(catalog);
        var expected = fixture.RootElement.GetProperty("cases")[index];
        var input = expected.GetProperty("input");
        var system = stars.Generate(new(N(input, "seed"), input.GetProperty("population").GetString() == "auto",
            N(input, "mass") * SolarMassKg, N(input, "metal"), N(input, "disk"), N(input, "life") * MyrSeconds));
        bool synthetic = expected.GetProperty("synthetic").GetBoolean();
        DiskFormationState Run() => synthetic
            ? disk.Generate(system.Formation, system.FormationHost.Properties,
                new(input.GetProperty("bounds")[0].GetDouble() * AuMetres,
                    input.GetProperty("bounds")[1].GetDouble() * AuMetres))
            : disk.Generate(system);

        var actual = Run();
        var replay = Run();
        Assert.Equal(actual with { Zones = [] }, replay with { Zones = [] });
        Assert.Equal(actual.Zones.ToArray(), replay.Zones.ToArray());
        var scattered = expected.GetProperty("scattered");
        Near(actual.ScatteredInputs.MassKg / SolarMassKg, N(scattered, "mass"));
        Near(actual.ScatteredInputs.MetallicityDex, N(scattered, "metal"));
        Near(actual.ScatteredInputs.DiskPercent, N(scattered, "disk"));
        Near(actual.ScatteredInputs.DiskLifetimeSeconds / MyrSeconds, N(scattered, "life"));
        Near(actual.Bounds.InnerM / AuMetres, expected.GetProperty("bounds")[0].GetDouble());
        Near(actual.Bounds.OuterM / AuMetres, expected.GetProperty("bounds")[1].GetDouble());
        Near(actual.RawTotalKg / EarthMassKg, N(expected, "total"));
        Near(actual.RawSolidKg / EarthMassKg, N(expected, "rawSolid"));
        Near(actual.RawGasKg / EarthMassKg, N(expected, "rawGas"));
        Near(actual.SolidKg / EarthMassKg, N(expected, "solid"));
        Near(actual.GasKg / EarthMassKg, N(expected, "gas"));
        Near(actual.SnowLineM / AuMetres, N(expected, "snow"));
        Near(actual.LuminosityW / SolarLuminosityW, N(expected, "L"));

        var next = actual.Continuation;
        Assert.Equal(N(expected, "next"), next.NextDouble());
        var countCheck = new LegacyMulberry32V1(LegacyMulberry32V1.CoerceSeed(N(input, "seed")));
        int draws = synthetic ? 8 : 44;
        for (int i = 0; i < draws; i++) countCheck.NextDouble();
        Assert.Equal(N(expected, "next"), countCheck.NextDouble());

        if (synthetic)
        {
            Assert.Empty(actual.Zones);
            Assert.Null(actual.SystemScatter);
            Assert.Equal(0, actual.SolidKg);
            Assert.Equal(0, actual.GasKg);
            Assert.True(actual.RawTotalKg > 0 && actual.Bounds.OuterM <= actual.Bounds.InnerM);
        }
        else
        {
            Near(actual.SystemScatter!.Value, N(expected, "scatter"));
            var zones = expected.GetProperty("zones");
            Assert.Equal(zones.GetArrayLength(), actual.Zones.Length);
            double previousRadius = actual.Bounds.InnerM;
            foreach (var zone in actual.Zones)
            {
                var reference = zones[zone.Ordinal];
                Assert.Equal(reference.GetProperty("i").GetInt32(), zone.Ordinal);
                Assert.Equal(reference.GetProperty("ice").GetBoolean(), zone.Ice);
                Assert.True(zone.RadiusM > previousRadius && zone.RadiusM < actual.Bounds.OuterM);
                Assert.True(double.IsFinite(zone.SolidKg) && zone.SolidKg >= 0);
                Assert.True(double.IsFinite(zone.GasKg) && zone.GasKg >= 0);
                Near(zone.RadiusM / AuMetres, N(reference, "a"));
                Near(zone.Weight, N(reference, "w"));
                Near(zone.SolidKg / EarthMassKg, N(reference, "s"));
                Near(zone.GasKg / EarthMassKg, N(reference, "g"));
                previousRadius = zone.RadiusM;
            }
            Near(actual.Zones.Sum(zone => zone.SolidKg) / EarthMassKg,
                actual.SolidKg / EarthMassKg * catalog.Disk.Efficiency);
            Near(actual.Zones.Sum(zone => zone.GasKg) / EarthMassKg,
                actual.GasKg / EarthMassKg * catalog.Formation.GasEfficiency);
        }
        output.WriteLine($"Worst scaled error for case {index}: {_worst:E}");
    }

    private void Near(double actual, double expected)
    {
        double error = Math.Abs(actual - expected) / Math.Max(1, Math.Abs(expected));
        _worst = Math.Max(_worst, error);
        Assert.True(error <= 1e-12, $"Expected {expected:R}, actual {actual:R}, scaled error {error:E}");
    }

    private static double N(JsonElement value, string name) => value.GetProperty(name).GetDouble();
    private static FileStream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
}
