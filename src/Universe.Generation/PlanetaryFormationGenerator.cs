using System.Collections.Immutable;
using Universe.Core;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public sealed class PlanetaryFormationGenerator(DiskCatalog diskCatalog, FormationCatalog catalog)
{
    public const int AlgorithmVersion = 1;
    public const uint IdentityDomain = 0x504C4E54; // PLNT

    private readonly DiskGenerator _diskGenerator = new(diskCatalog);
    private readonly AccretionDefaults _formation = catalog.Formation;

    public FormationSimulationResult Generate(StellarSystem system) =>
        Generate(_diskGenerator.Generate(system), system.FormationHost);

    /// <summary>Continues a disk checkpoint using the corresponding birth host.</summary>
    public FormationSimulationResult Generate(DiskFormationState disk, StellarBirth formationHost) =>
        Generate(disk, formationHost, null);

    internal FormationSimulationResult Generate(DiskFormationState disk, StellarBirth formationHost,
        Action<FormationCheckpoint>? observe)
    {
        var random = disk.Continuation;
        if (disk.Zones.IsEmpty)
            return new(disk, formationHost, [], [], 0, [], [], [], 0, 0, 0, 0, 0,
                new(disk.RawSolidKg, 0, 0, 0, 0, 0, 0), new(disk.RawGasKg, 0, 0, 0, 0, 0, 0), random);

        var f = _formation;
        var inputs = disk.ScatteredInputs;
        double life = inputs.DiskLifetimeSeconds / MyrSeconds;
        uint identitySeed = LegacyMulberry32V1.CoerceSeed(inputs.Seed);
        var zones = disk.Zones.Select(zone => new Zone(zone)).ToArray();
        double initialSolid = zones.Sum(z => z.Solid);
        double initialGas = zones.Sum(z => z.Gas);
        var embryos = Nucleate(zones, disk.SystemScatter!.Value, life, ref random);
        int initial = embryos.Count;
        var criticalEvents = ImmutableArray.CreateBuilder<FormationCriticalEvent>();

        void Observe(FormationPhase phase, int steps = 0)
        {
            observe?.Invoke(new(phase, steps, Snapshot(embryos, identitySeed), Snapshot(zones),
                criticalEvents.ToImmutable(), random));
        }

        Observe(FormationPhase.Nucleation);
        for (int i = 0; i < embryos.Count; i++)
        {
            var e = embryos[i];
            e.Isolation = Math.Max(e.Core, f.IsolationScale * Math.Pow(zones[e.ZoneIndex].Solid / 3, 1.5)
                * Math.Exp(f.IsolationScatter * (2 * random.NextDouble() - 1)));
        }
        Observe(FormationPhase.Isolation);

        double dt = life / f.Steps;
        double gasNormalization = disk.GasKg / EarthMassKg * diskCatalog.Formation.GasEfficiency;
        var claims = CreateClaims(zones.Length, embryos);
        double decayedGas = 0;
        for (int step = 0; step < f.Steps; step++)
        {
            double time = (step + .5) * dt;
            GrowCores(zones, claims, time, dt);
            SetEnvelopeTargets(embryos, zones, criticalEvents, time, dt, gasNormalization);
            GrowEnvelopes(zones, claims, dt, life, ref decayedGas);
            Observe(FormationPhase.Growth, step + 1);
        }

        double belowMinimumSolid = 0;
        double belowMinimumGas = 0;
        embryos.RemoveAll(e =>
        {
            if (e.Core >= f.MinCore)
                return false;
            belowMinimumSolid += e.Core;
            belowMinimumGas += e.Envelope;
            return true;
        });

        double inner = disk.Bounds.InnerM / AuMetres;
        foreach (var e in embryos)
        {
            if (random.NextDouble() < f.MigrationChance)
                e.Orbit *= f.MigrationMin + (1 - f.MigrationMin) * random.NextDouble();
            e.Orbit = Math.Max(inner, e.Orbit);
        }
        Observe(FormationPhase.Migration);

        double hostMass = inputs.MassKg / SolarMassKg;
        var stable = ResolveEncounters(embryos, hostMass, ref random, out var encounters,
            out int merged, out int ejected, out double lostSolid, out double lostGas);
        double activity = inputs.StellarAgeSeconds.HasValue ? formationHost.Activity!.Value : 1;
        double luminosity = disk.LuminosityW / SolarLuminosityW;
        double escapedGas = 0;
        var escapes = ImmutableArray.CreateBuilder<FormationEscape>(stable.Count);
        foreach (var e in stable)
        {
            double loss = e.Envelope * (1 - Math.Exp(-f.EscapeStrength * luminosity * activity
                / Math.Max(.01, e.Orbit * e.Orbit) / Math.Pow(Math.Max(.01, e.Core), f.EscapeExponent)));
            e.Envelope -= loss;
            lostGas += loss;
            escapedGas += loss;
            escapes.Add(new(e.Ordinal, loss * EarthMassKg));
        }

        return new(disk, formationHost, Snapshot(stable, identitySeed), Snapshot(zones), initial, criticalEvents.ToImmutable(),
            encounters, escapes.MoveToImmutable(), merged, ejected, lostSolid * EarthMassKg,
            lostGas * EarthMassKg, escapedGas * EarthMassKg,
            Budget(disk.RawSolidKg, initialSolid, zones.Sum(z => z.Solid), stable.Sum(e => e.Core),
                belowMinimumSolid, lostSolid, 0),
            Budget(disk.RawGasKg, initialGas, zones.Sum(z => z.Gas), stable.Sum(e => e.Envelope),
                belowMinimumGas, lostGas, decayedGas), random);
    }

    private List<Embryo> Nucleate(Zone[] zones, double scatter, double life, ref LegacyMulberry32V1 random)
    {
        var f = _formation;
        var embryos = new List<Embryo>();
        for (int i = 0; i < zones.Length; i++)
        {
            var z = zones[i];
            if (random.NextDouble() < 1 - Math.Exp(-f.NucleationRate * scatter * z.Solid / f.NucleationMass))
            {
                double core = z.Solid * f.SeedCoreFraction * random.NextDouble();
                z.Solid -= core;
                embryos.Add(new(i, z.Source.Ordinal, z.Radius, core, core * (z.Source.Ice ? f.IceCoreFraction : 0),
                    random.NextDouble() * life * .65));
            }
        }
        return embryos;
    }

    private Claim[][] CreateClaims(int zoneCount, List<Embryo> embryos)
    {
        var claims = new Claim[zoneCount][];
        for (int i = 0; i < claims.Length; i++)
        {
            int zoneIndex = i;
            claims[i] = embryos.Where(e => Math.Abs(e.ZoneIndex - zoneIndex) <= _formation.FeedingZones)
                .Select(e => new Claim(e, 1.0 / (1 + Math.Abs(e.ZoneIndex - zoneIndex)))).ToArray();
        }
        return claims;
    }

    private void GrowCores(Zone[] zones, Claim[][] claims, double time, double dt)
    {
        var f = _formation;
        for (int i = 0; i < zones.Length; i++)
        {
            var z = zones[i];
            var cs = claims[i];
            double sum = 0;
            foreach (var q in cs)
            {
                q.Rate = q.Embryo.Birth <= time ? q.Weight * (1 - Math.Exp(-dt
                    / (f.GrowthTime * Math.Pow(Math.Max(.2, q.Embryo.Orbit), f.OrbitalGrowthExponent)))) : 0;
                sum += q.Rate;
            }

            double pool = z.Solid;
            double used = 0;
            foreach (var q in cs)
            {
                var e = q.Embryo;
                double amount = Math.Min(Math.Max(0, e.Isolation - e.Core), pool * q.Rate / Math.Max(1, sum));
                e.Core += amount;
                e.Ice += amount * (z.Source.Ice ? f.IceCoreFraction : 0);
                used += amount;
            }
            z.Solid = Math.Max(0, pool - used);
        }
    }

    private void SetEnvelopeTargets(List<Embryo> embryos, Zone[] zones,
        ImmutableArray<FormationCriticalEvent>.Builder criticalEvents, double time, double dt, double gasNormalization)
    {
        var f = _formation;
        foreach (var e in embryos)
        {
            if (e.Birth > time)
            {
                e.Target = 0;
                continue;
            }
            if (e.Core >= f.CoreThreshold && e.CriticalTime is null)
            {
                e.CriticalTime = time;
                double gasRemaining = 0;
                foreach (var zone in zones)
                    gasRemaining += zone.Gas;
                criticalEvents.Add(new(time * MyrSeconds, gasRemaining / (gasNormalization == 0 ? 1 : gasNormalization)));
            }
            double ratio = e.Core / f.CoreThreshold;
            double tau = f.CoolingTime / Math.Max(.00001, Math.Pow(ratio, f.CoolingExponent));
            double k = 1 / tau;
            e.Target = (e.Envelope + e.Core * f.EnvelopeRate) * double.ExpM1(Math.Min(10, k * dt));
        }
    }

    private void GrowEnvelopes(Zone[] zones, Claim[][] claims, double dt, double life, ref double decayedGas)
    {
        var f = _formation;
        for (int i = 0; i < zones.Length; i++)
        {
            var z = zones[i];
            var cs = claims[i];
            double sum = 0;
            foreach (var q in cs)
            {
                q.Request = q.Embryo.Target * q.Weight / (1 + 2.0 * f.FeedingZones);
                sum += q.Request;
            }
            double scale = sum > 0 ? Math.Min(1, z.Gas / sum) : 0;
            foreach (var q in cs)
            {
                double amount = q.Request * scale;
                q.Embryo.Envelope += amount;
                z.Gas = Math.Max(0, z.Gas - amount);
            }
            double beforeDecay = z.Gas;
            z.Gas *= Math.Exp(-f.GasDecay * dt / life);
            decayedGas += beforeDecay - z.Gas;
        }
    }

    private List<Embryo> ResolveEncounters(List<Embryo> embryos, double hostMass, ref LegacyMulberry32V1 random,
        out ImmutableArray<FormationEncounter> encounters, out int merged, out int ejected,
        out double lostSolid, out double lostGas)
    {
        var f = _formation;
        var stable = new List<Embryo>();
        var history = ImmutableArray.CreateBuilder<FormationEncounter>();
        merged = ejected = 0;
        lostSolid = lostGas = 0;
        // OrderBy is stable. Equal orbits retain the original nucleation order.
        foreach (var incoming in embryos.OrderBy(e => e.Orbit))
        {
            var e = incoming;
            while (stable.Count > 0)
            {
                var y = stable[^1];
                double hill = Math.Pow((e.Core + e.Envelope + y.Core + y.Envelope)
                    / (3 * hostMass * diskCatalog.Disk.SolarToEarth), 1.0 / 3) * (e.Orbit + y.Orbit) / 2;
                if (e.Orbit - y.Orbit >= f.HillSpacing * hill)
                    break;
                stable.RemoveAt(stable.Count - 1);
                if (random.NextDouble() < f.MergeChance)
                {
                    double m = e.Core + e.Envelope;
                    double ym = y.Core + y.Envelope;
                    e.Orbit = (e.Orbit * m + y.Orbit * ym) / (m + ym);
                    e.FormationOrbit = (e.FormationOrbit * m + y.FormationOrbit * ym) / (m + ym);
                    e.Core += y.Core;
                    e.Envelope += y.Envelope;
                    e.Ice += y.Ice;
                    merged++;
                    history.Add(new(FormationEncounterKind.Merge, e.Ordinal, y.Ordinal, e.Ordinal, 0, 0));
                }
                else
                {
                    var loser = e.Core + e.Envelope < y.Core + y.Envelope ? e : y;
                    var survivor = loser == e ? y : e;
                    lostSolid += loser.Core;
                    lostGas += loser.Envelope;
                    history.Add(new(FormationEncounterKind.Ejection, e.Ordinal, y.Ordinal, survivor.Ordinal,
                        loser.Core * EarthMassKg, loser.Envelope * EarthMassKg));
                    e = survivor;
                    ejected++;
                }
            }
            stable.Add(e);
        }
        encounters = history.ToImmutable();
        return stable;
    }

    private static FormationMassBudget Budget(double rawKg, double initialPool, double remainingPool,
        double retained, double belowMinimum, double lost, double poolDecay) =>
        new(rawKg - initialPool * EarthMassKg, initialPool * EarthMassKg, remainingPool * EarthMassKg,
            (retained + belowMinimum + lost) * EarthMassKg, belowMinimum * EarthMassKg, lost * EarthMassKg,
            poolDecay * EarthMassKg);

    private static ImmutableArray<PlanetaryPrecursor> Snapshot(List<Embryo> embryos, uint seed) =>
        embryos.Select(e => new PlanetaryPrecursor(StableId.FromSeed(seed, IdentityDomain, AlgorithmVersion, (ulong)e.Ordinal),
            e.Ordinal, e.Orbit * AuMetres, e.FormationOrbit * AuMetres, e.Core * EarthMassKg, e.Ice * EarthMassKg,
            e.Envelope * EarthMassKg, e.Birth * MyrSeconds, e.Isolation * EarthMassKg, e.CriticalTime * MyrSeconds,
            e.Target * EarthMassKg)).ToImmutableArray();

    private static ImmutableArray<DiskZone> Snapshot(Zone[] zones) =>
        zones.Select(z => z.Source with { SolidKg = z.Solid * EarthMassKg, GasKg = z.Gas * EarthMassKg }).ToImmutableArray();

    private sealed class Zone(DiskZone source)
    {
        public DiskZone Source { get; } = source;
        public double Radius { get; } = source.RadiusM / AuMetres;
        public double Solid = source.SolidKg / EarthMassKg;
        public double Gas = source.GasKg / EarthMassKg;
    }

    private sealed class Embryo(int zoneIndex, int ordinal, double orbit, double core, double ice, double birth)
    {
        public int ZoneIndex { get; } = zoneIndex;
        public int Ordinal { get; } = ordinal;
        public double Orbit = orbit;
        public double FormationOrbit = orbit;
        public double Core = core;
        public double Ice = ice;
        public double Birth { get; } = birth;
        public double Envelope;
        public double Isolation;
        public double? CriticalTime;
        public double Target;
    }

    private sealed class Claim(Embryo embryo, double weight)
    {
        public Embryo Embryo { get; } = embryo;
        public double Weight { get; } = weight;
        public double Rate;
        public double Request;
    }
}
