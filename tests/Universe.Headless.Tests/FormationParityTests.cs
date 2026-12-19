using System.Collections.Immutable;
using System.Text.Json;
using Universe.Core;
using Universe.Generation;
using Xunit.Abstractions;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Headless.Tests;

public sealed class FormationParityTests(ITestOutputHelper output)
{
    private double _worst;
    private string _location = "";
    private string _worstLocation = "";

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
    public void MatchesArchivedFormation(int index)
    {
        using var diskFile = Open("disk.v1.json");
        using var stellarFile = Open("stellar.v1.json");
        using var formationFile = Open("formation.v1.json");
        using var fixtureFile = Open("formation-probes.v1.json");
        using var fixture = JsonDocument.Parse(fixtureFile);
        var expected = fixture.RootElement.GetProperty("cases")[index];
        var input = expected.GetProperty("input");
        var system = new StellarGenerator(StellarCatalog.Load(stellarFile)).Generate(new(
            N(input, "seed"), input.GetProperty("population").GetString() == "auto", N(input, "mass") * SolarMassKg,
            N(input, "metal"), N(input, "disk"), N(input, "life") * MyrSeconds));
        var catalog = DiskCatalog.Load(diskFile);
        var diskGenerator = new DiskGenerator(catalog);
        var disk = input.TryGetProperty("bounds", out var bounds)
            ? diskGenerator.Generate(system.Formation, system.FormationHost.Properties,
                new(bounds[0].GetDouble() * AuMetres, bounds[1].GetDouble() * AuMetres))
            : diskGenerator.Generate(system);
        var formation = FormationCatalog.Load(formationFile);
        var generator = new PlanetaryFormationGenerator(catalog, formation);

        var checkpoints = expected.GetProperty("checkpoints");
        int checkpointIndex = 0;
        var identities = new Dictionary<int, StableId>();
        int survivorsBeforeEncounters = 0;
        var actual = generator.Generate(disk, system.FormationHost, checkpoint =>
        {
            if (checkpoint.Phase == FormationPhase.Growth &&
                checkpoint.CompletedSteps != 1 && checkpoint.CompletedSteps != 32 &&
                checkpoint.CompletedSteps != formation.Formation.Steps)
                return;

            _location = $"{checkpoint.Phase} step {checkpoint.CompletedSteps}";
            var reference = checkpoints[checkpointIndex++];
            Assert.Equal(reference.GetProperty("phase").GetString(), checkpoint.Phase.ToString());
            Assert.Equal(reference.GetProperty("steps").GetInt32(), checkpoint.CompletedSteps);
            if (checkpoint.Phase == FormationPhase.Nucleation)
                foreach (var e in checkpoint.Precursors)
                    identities.Add(e.Ordinal, e.Id);
            if (checkpoint.Phase == FormationPhase.Migration)
                survivorsBeforeEncounters = checkpoint.Precursors.Length;
            AssertState(reference, checkpoint.Precursors, checkpoint.Zones,
                checkpoint.CriticalEvents, checkpoint.Continuation);
        });
        Assert.Equal(checkpoints.GetArrayLength(), checkpointIndex);

        _location = "final";
        var final = expected.GetProperty("final");
        AssertState(final, actual.Precursors, actual.Zones, actual.CriticalEvents, actual.Continuation);
        Assert.Equal(final.GetProperty("initial").GetInt32(), actual.InitialCount);
        Assert.Equal(final.GetProperty("merged").GetInt32(), actual.Merged);
        Assert.Equal(final.GetProperty("ejected").GetInt32(), actual.Ejected);
        Assert.Equal(survivorsBeforeEncounters, actual.Precursors.Length + actual.Rejected);
        Assert.Equal(identities.Count, identities.Values.Distinct().Count());
        foreach (var e in actual.Precursors)
            Assert.Equal(identities[e.Ordinal], e.Id);
        Near(actual.LostSolidKg / EarthMassKg, N(final, "lostSolid"), "lostSolid");
        Near(actual.LostGasKg / EarthMassKg, N(final, "lostGas"), "lostGas");
        AssertHistory(final, actual);
        AssertBudget(actual.SolidBudget, disk.RawSolidKg, N(final, "initialSolid"), N(final, "filteredSolid"), 0,
            actual.Precursors.Sum(e => e.CoreKg), actual.LostSolidKg);
        AssertBudget(actual.GasBudget, disk.RawGasKg, N(final, "initialGas"), N(final, "filteredGas"), N(final, "decayedGas"),
            actual.Precursors.Sum(e => e.EnvelopeKg), actual.LostGasKg);

        var repeat = input.TryGetProperty("bounds", out _)
            ? generator.Generate(disk, system.FormationHost)
            : generator.Generate(system);
        Assert.Equal(actual with { Disk = repeat.Disk, Precursors = [], Zones = [], CriticalEvents = [], Encounters = [], Escapes = [] },
            repeat with { Precursors = [], Zones = [], CriticalEvents = [], Encounters = [], Escapes = [] });
        Assert.Equal(actual.Disk with { Zones = [] }, repeat.Disk with { Zones = [] });
        Assert.Equal(actual.Disk.Zones.AsEnumerable(), repeat.Disk.Zones.AsEnumerable());
        Assert.Equal(actual.Precursors.AsEnumerable(), repeat.Precursors.AsEnumerable());
        Assert.Equal(actual.Zones.AsEnumerable(), repeat.Zones.AsEnumerable());
        Assert.Equal(actual.CriticalEvents.AsEnumerable(), repeat.CriticalEvents.AsEnumerable());
        Assert.Equal(actual.Encounters.AsEnumerable(), repeat.Encounters.AsEnumerable());
        Assert.Equal(actual.Escapes.AsEnumerable(), repeat.Escapes.AsEnumerable());
        output.WriteLine($"Worst scaled error for case {index}: {_worst:E} at {_worstLocation}");
    }

    private void AssertState(JsonElement expected, ImmutableArray<PlanetaryPrecursor> precursors,
        ImmutableArray<DiskZone> zones, ImmutableArray<FormationCriticalEvent> criticalEvents,
        LegacyMulberry32V1 random)
    {
        Assert.Equal(N(expected, "next"), random.NextDouble());
        var expectedPrecursors = expected.GetProperty("precursors");
        Assert.Equal(expectedPrecursors.GetArrayLength(), precursors.Length);
        for (int i = 0; i < precursors.Length; i++)
        {
            var row = expectedPrecursors[i];
            var e = precursors[i];
            string path = $"precursors[{i}]";
            Assert.Equal(row[0].GetInt32(), e.Ordinal);
            Near(e.OrbitM / AuMetres, row[1].GetDouble(), path + ".orbit");
            Near(e.FormationOrbitM / AuMetres, row[2].GetDouble(), path + ".formationOrbit");
            Near(e.CoreKg / EarthMassKg, row[3].GetDouble(), path + ".core");
            Near(e.IceKg / EarthMassKg, row[4].GetDouble(), path + ".ice");
            Near(e.EnvelopeKg / EarthMassKg, row[5].GetDouble(), path + ".envelope");
            Near(e.BirthSeconds / MyrSeconds, row[6].GetDouble(), path + ".birth");
            Near(e.IsolationKg / EarthMassKg, row[7].GetDouble(), path + ".isolation");
            if (row[8].ValueKind == JsonValueKind.Null)
                Assert.Null(e.CriticalTimeSeconds);
            else
                Near(e.CriticalTimeSeconds!.Value / MyrSeconds, row[8].GetDouble(), path + ".criticalTime");
            Near(e.EnvelopeTargetKg / EarthMassKg, row[9].GetDouble(), path + ".target");
        }
        var expectedZones = expected.GetProperty("zones");
        Assert.Equal(expectedZones.GetArrayLength(), zones.Length);
        for (int i = 0; i < zones.Length; i++)
        {
            var z = zones[i];
            var row = expectedZones[i];
            string path = $"zones[{i}]";
            Assert.Equal(row[0].GetInt32(), z.Ordinal);
            Assert.Equal(row[3].GetBoolean(), z.Ice);
            Assert.True(double.IsFinite(z.SolidKg) && z.SolidKg >= 0, $"{_location} {path}.solid");
            Assert.True(double.IsFinite(z.GasKg) && z.GasKg >= 0, $"{_location} {path}.gas");
            Near(z.RadiusM / AuMetres, row[1].GetDouble(), path + ".radius");
            Near(z.Weight, row[2].GetDouble(), path + ".weight");
            Near(z.SolidKg / EarthMassKg, row[4].GetDouble(), path + ".solid");
            Near(z.GasKg / EarthMassKg, row[5].GetDouble(), path + ".gas");
        }
        var expectedEvents = expected.GetProperty("criticalEvents");
        Assert.Equal(expectedEvents.GetArrayLength(), criticalEvents.Length);
        for (int i = 0; i < criticalEvents.Length; i++)
        {
            var e = criticalEvents[i];
            Near(e.TimeSeconds / MyrSeconds, N(expectedEvents[i], "time"), $"criticalEvents[{i}].time");
            Near(e.GasRemainingFraction, N(expectedEvents[i], "gasRemaining"), $"criticalEvents[{i}].gasRemaining");
        }
    }

    private void AssertHistory(JsonElement final, FormationSimulationResult actual)
    {
        var encounters = final.GetProperty("encounters");
        Assert.Equal(encounters.GetArrayLength(), actual.Encounters.Length);
        for (int i = 0; i < actual.Encounters.Length; i++)
        {
            var e = actual.Encounters[i];
            var row = encounters[i];
            Assert.Equal(row[0].GetString(), e.Kind.ToString());
            Assert.Equal(row[1].GetInt32(), e.IncomingOrdinal);
            Assert.Equal(row[2].GetInt32(), e.NeighborOrdinal);
            Assert.Equal(row[3].GetInt32(), e.SurvivorOrdinal);
            Near(e.LostSolidKg / EarthMassKg, row[4].GetDouble(), $"encounters[{i}].lostSolid");
            Near(e.LostGasKg / EarthMassKg, row[5].GetDouble(), $"encounters[{i}].lostGas");
        }
        var escapes = final.GetProperty("escapes");
        Assert.Equal(escapes.GetArrayLength(), actual.Escapes.Length);
        double expectedEscaped = 0;
        for (int i = 0; i < actual.Escapes.Length; i++)
        {
            var row = escapes[i];
            Assert.Equal(row[0].GetInt32(), actual.Escapes[i].Ordinal);
            double gas = row[1].GetDouble();
            expectedEscaped += gas;
            Near(actual.Escapes[i].LostGasKg / EarthMassKg, gas, $"escapes[{i}].gas");
        }
        Near(actual.EscapedGasKg / EarthMassKg, expectedEscaped, "escapedGas");
    }

    private void AssertBudget(FormationMassBudget budget, double rawKg, double initial, double filtered,
        double decay, double retainedKg, double lostKg)
    {
        Near(budget.InitialPoolKg / EarthMassKg, initial, "budget.initial");
        Near(budget.BelowMinimumKg / EarthMassKg, filtered, "budget.filtered");
        Near(budget.PoolDecayKg / EarthMassKg, decay, "budget.decay");
        Near(budget.DynamicalLossKg / EarthMassKg, lostKg / EarthMassKg, "budget.loss");
        Near((budget.InitialPoolKg + budget.UnallocatedKg) / EarthMassKg, rawKg / EarthMassKg, "budget.raw");
        Near((budget.RemainingPoolKg + budget.AccretedKg + budget.PoolDecayKg) / EarthMassKg, initial, "budget.pools");
        Near(budget.AccretedKg / EarthMassKg, retainedKg / EarthMassKg + lostKg / EarthMassKg + filtered, "budget.accretion");
    }

    private void Near(double actual, double expected, string field)
    {
        double error = Math.Abs(actual - expected) / Math.Max(1, Math.Abs(expected));
        if (error > _worst)
        {
            _worst = error;
            _worstLocation = $"{_location} {field}";
        }
        Assert.True(error <= 1e-12, $"{_location} {field}: expected {expected:R}, actual {actual:R}, scaled error {error:E}");
    }

    private static double N(JsonElement value, string name) => value.GetProperty(name).GetDouble();
    private static FileStream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
}
