using System.Collections.Immutable;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

internal static class MinorBodyGenerator
{
    public static MinorBodyPopulation Build(PlanetarySystem system, MinorBodyDefaults catalog)
    {
        var formation = system.Formation;
        double seed = formation.Disk.ScatteredInputs.Seed;
        var random = new LegacyMulberry32V1(LegacyMulberry32V1.CoerceSeed(seed) ^ 0x183ba);
        string host = "A";
        double hostMass = system.Stellar.Primary.Properties.MassKg / SolarMassKg;
        if (system.Stellar.Multiple is { Mode: "P" } multiple)
        {
            host = multiple.Stars.Length == 3 ? "AB" : "root";
            hostMass += multiple.Stars[1].Properties.MassKg / SolarMassKg;
        }

        double invested = system.Planets.Sum(p => p.Precursor.CoreKg / EarthMassKg);
        double budget = Math.Max(0, formation.Disk.SolidKg / EarthMassKg - invested - formation.LostSolidKg / EarthMassKg)
            * catalog.RetainedFraction * EarthMassKg;
        if (system.History?.Stage == "multiple" || system.Stellar.Primary.Stage is "neutron star" or "black hole")
            budget = 0;
        double lo = Math.Max(.08, system.SourceBounds?.InnerM / AuMetres ?? 0);
        double hi = Math.Min(system.SourceBounds?.OuterM / AuMetres ?? double.PositiveInfinity,
            Math.Max(lo * 2, 35 * Math.Sqrt(hostMass)));
        if (!(hi > lo) || budget == 0)
            return new(seed, host, hostMass, 0, []);

        double snow = Math.Clamp(system.SnowLineM / AuMetres, lo, hi);
        var specs = new[]
        {
            new RegionSpec(MinorRegionKind.Belt, lo, snow, .25, 2800, catalog.Slopes.Belt),
            new RegionSpec(MinorRegionKind.Outer, snow, hi, .5, 1200, catalog.Slopes.Outer),
            new RegionSpec(MinorRegionKind.Comet, snow, hi, .25, 1200, catalog.Slopes.Comet),
        };
        double totalWeight = specs.Where(spec => spec.HasWidth).Sum(spec => spec.Weight);
        var regions = ImmutableArray.CreateBuilder<MinorRegion>(3);
        foreach (var spec in specs)
        {
            if (!spec.HasWidth)
                continue;
            var region = BuildRegion(spec, budget * spec.Weight / totalWeight, catalog.DwarfFraction, ref random);
            if (region is not null)
                regions.Add(region);
        }
        return new(seed, host, hostMass, budget, regions.ToImmutable());
    }

    private static MinorRegion? BuildRegion(RegionSpec spec, double mass, double dwarfFraction, ref LegacyMulberry32V1 random)
    {
        double densityFactor = 4 * Math.PI / 3 * spec.Density;
        bool dwarf = spec.Kind == MinorRegionKind.Outer && mass * dwarfFraction > densityFactor * Math.Pow(400000, 3);
        double dwarfMass = dwarf ? Math.Min(mass * dwarfFraction, densityFactor * Math.Pow(1200000, 3)) : 0;
        Span<(double Radius, double UnitMass, double Weight)> weights = stackalloc (double, double, double)[24];
        ReadOnlySpan<double> edges = [100, 1000, 10000, 100000];
        double amplitude = 1, total = 0;
        for (int j = 0; j < 3; j++)
        {
            double lo = edges[j], hi = edges[j + 1], q = spec.Slopes[j];
            for (int k = 0; k < 8; k++)
            {
                double x = lo * Math.Pow(hi / lo, k / 8.0);
                double y = lo * Math.Pow(hi / lo, (k + 1) / 8.0);
                double radius = Math.Sqrt(x * y);
                double unit = densityFactor * Math.Pow(radius, 3);
                double weight = amplitude * (Math.Pow(x / lo, 1 - q) - Math.Pow(y / lo, 1 - q)) / (q - 1) * unit;
                weights[j * 8 + k] = (radius, unit, weight);
                total += weight;
            }
            amplitude *= Math.Pow(hi / lo, 1 - q);
        }

        long count = 0;
        double allocated = dwarfMass;
        var bins = ImmutableArray.CreateBuilder<MinorMassBin>(weights.Length);
        foreach (var (radius, unit, weight) in weights)
        {
            double n = Math.Floor((mass - dwarfMass) * weight / total / unit);
            if (!double.IsFinite(n) || n < 0 || n > MinorBodyPopulation.MaxIndex - count)
                throw new OverflowException("Minor body population exceeds the archive's exact numeric index range.");
            if (n == 0)
                continue;
            long binCount = (long)n;
            bins.Add(new(count, binCount, radius, unit));
            count += binCount;
            allocated += binCount * unit;
        }
        if (count == 0 && !dwarf)
            return null;
        return new(spec.Kind, spec.InnerAu * AuMetres, spec.OuterAu * AuMetres, mass, count, dwarf,
            dwarfMass, bins.ToImmutable(), allocated, Math.Max(0, mass - allocated), spec.Density,
            unchecked((int)random.NextUInt32()));
    }

    private readonly record struct RegionSpec(MinorRegionKind Kind, double InnerAu, double OuterAu,
        double Weight, double Density, ImmutableArray<double> Slopes)
    {
        public bool HasWidth => OuterAu > InnerAu * 1.01;
    }
}
