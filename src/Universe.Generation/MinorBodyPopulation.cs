using System.Collections.Immutable;
using Universe.Core;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public enum MinorRegionKind { Belt, Outer, Comet }
public enum MinorBodyKind { Asteroid, Comet, DwarfCandidate }

public readonly record struct MinorBodyIdentity(double SystemSeed, MinorRegionKind Region, long Index)
{
    public StableId StableId => StableId.FromSeed(
        unchecked((ulong)BitConverter.DoubleToInt64Bits(SystemSeed == 0 ? 0 : SystemSeed)),
        0x4D494E00U + (uint)Region, SecondarySystemGenerator.AlgorithmVersion, (ulong)Index);
}

public readonly record struct MinorMassBin(long Start, long Count, double RadiusM, double UnitMassKg);

public sealed record MinorRegion(MinorRegionKind Kind, double InnerM, double OuterM, double BudgetKg,
    long Count, bool HasDwarf, double DwarfMassKg, ImmutableArray<MinorMassBin> Bins, double AllocatedKg,
    double ResidualKg, double DensityKgPerM3, int LegacySeed)
{
    public long TotalCount => Count + (HasDwarf ? 1 : 0);
}

/// <summary>Initial elements drawn by minor body materialization.</summary>
public readonly record struct MinorBodyOrbit(double SemimajorAxisM, double Eccentricity,
    double GravitationalParameterM3PerS2, double InclinationRadians, double AscendingNodeRadians,
    double ArgumentOfPeriapsisRadians, double MeanAnomalyRadians);

public readonly record struct MinorBody(MinorBodyIdentity Identity, string Parent, MinorBodyKind Kind,
    double MassKg, double RadiusM, double IceFraction, Vector3d Shape, double RotationPeriodSeconds, MinorBodyOrbit Orbit)
{
    public StableId Id => Identity.StableId;
}

public sealed class MinorBodyPopulation
{
    public const long MaxIndex = 9007199254740991; // The legacy safe-integer limit.

    internal MinorBodyPopulation(double seed, string host, double hostSolarMass, double budgetKg,
        ImmutableArray<MinorRegion> regions)
    {
        Seed = seed;
        Host = host;
        HostSolarMass = hostSolarMass;
        BudgetKg = budgetKg;
        Regions = regions;
    }

    public double Seed { get; }
    public string Host { get; }
    public double HostMassKg => HostSolarMass * SolarMassKg;
    public double BudgetKg { get; }
    public ImmutableArray<MinorRegion> Regions { get; }
    private double HostSolarMass { get; }

    public MinorBody Materialize(MinorRegionKind region, long index)
    {
        foreach (var entry in Regions)
        {
            if (entry.Kind != region)
                continue;
            if (index < 0 || index > MaxIndex || index >= entry.TotalCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return Materialize(entry, index);
        }
        throw new ArgumentOutOfRangeException(nameof(region));
    }

    private MinorBody Materialize(MinorRegion region, long index)
    {
        bool dwarf = index == region.Count;
        var random = DeterministicRandom.ForIndex(unchecked((uint)region.LegacySeed), (ulong)index);
        double u = dwarf ? random.NextUnitDouble() : (index % 64 + random.NextUnitDouble()) / 64;
        double inner = region.InnerM / AuMetres;
        double outer = region.OuterM / AuMetres;
        bool belt = region.Kind == MinorRegionKind.Belt;
        bool comet = region.Kind == MinorRegionKind.Comet;
        double a = inner + (outer - inner) * (belt ? Math.Sqrt(u) : comet ? u : Math.Pow(u, 1.5));
        double e = Math.Min(comet ? .85 : .12, Math.Min(1 - inner / a, outer / a - 1)) * random.NextUnitDouble();
        double mass = dwarf ? region.DwarfMassKg : FindBin(region.Bins, index).UnitMassKg;
        double radius = Math.Cbrt(3 * mass / (4 * Math.PI * region.DensityKgPerM3));
        var orbit = new MinorBodyOrbit(a * AuMetres, e, 1.32712440018e20 * HostSolarMass,
            random.NextUnitDouble() * (comet ? .8 : .12), random.NextUnitDouble() * Math.Tau,
            random.NextUnitDouble() * Math.Tau, random.NextUnitDouble() * Math.Tau);
        double ice = belt ? .02 + .12 * (a - inner) / (outer - inner) + .04 * random.NextUnitDouble()
            : .35 + .4 * (a - inner) / (outer - inner) + .15 * random.NextUnitDouble();
        var shape = dwarf ? new Vector3d(1, 1, 1)
            : new Vector3d(1, .55 + .45 * random.NextUnitDouble(), .4 + .6 * random.NextUnitDouble());
        var kind = dwarf ? MinorBodyKind.DwarfCandidate : comet ? MinorBodyKind.Comet : MinorBodyKind.Asteroid;
        return new(new(Seed, region.Kind, index), Host, kind, mass, radius, ice, shape,
            (2 + 30 * random.NextUnitDouble()) * 3600, orbit);
    }

    private static MinorMassBin FindBin(ImmutableArray<MinorMassBin> bins, long index)
    {
        foreach (var bin in bins)
            if (index >= bin.Start && index - bin.Start < bin.Count)
                return bin;
        throw new InvalidOperationException("The indexed catalog is missing a mass bin.");
    }
}
