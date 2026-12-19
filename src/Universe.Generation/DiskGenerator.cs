using System.Collections.Immutable;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public readonly record struct DiskBounds(double InnerM, double OuterM);
public readonly record struct DiskZone(int Ordinal, double RadiusM, double Weight, bool Ice,
    double SolidKg, double GasKg);

public sealed record DiskFormationState(FormationInputs ScatteredInputs, DiskBounds Bounds,
    double RawTotalKg, double RawSolidKg, double RawGasKg, double SolidKg, double GasKg,
    double LuminosityW, double SnowLineM, double? SystemScatter, ImmutableArray<DiskZone> Zones,
    LegacyMulberry32V1 Continuation);

public sealed class DiskGenerator(DiskCatalog catalog)
{
    // The archive uses this conversion for Earth masses elsewhere. The disk
    // formula itself uses the independent legacy solar-to-Earth ratio.
    public const double EarthMassKg = 5.9722e24;

    public DiskFormationState Generate(StellarSystem system) =>
        Generate(system.Formation, system.FormationHost.Properties, system.Multiple is { } multiple
            ? new DiskBounds(multiple.InnerBoundM, multiple.OuterBoundM)
            : null);

    /// <summary>Uses the nominal formation inputs. A stellar age marks the automatic path.</summary>
    public DiskFormationState Generate(FormationInputs inputs, StellarProperties formationHost, DiskBounds? bounds = null)
    {
        var random = new LegacyMulberry32V1(LegacyMulberry32V1.CoerceSeed(inputs.Seed));
        var disk = catalog.Disk;
        var formation = catalog.Formation;
        var thermal = catalog.Thermal;
        double mass = inputs.MassKg / SolarMassKg;
        bool automatic = inputs.StellarAgeSeconds.HasValue;
        double inner = disk.InnerAU;
        double outer = disk.OuterAU;
        double luminosity = automatic ? formationHost.LuminosityW / SolarLuminosityW
            : Math.Pow(mass, thermal.LuminosityExponent);
        if (automatic)
        {
            double radius = formationHost.RadiusM / SolarRadiusM;
            inner = Math.Max(inner, Math.Max(radius * .00465047 * 3, .04 * Math.Sqrt(luminosity)));
            outer = Math.Max(inner * 2, outer * Math.Sqrt(mass));
        }

        double diskPercent = inputs.DiskPercent * Scatter(disk.MassScatter, ref random);
        double lifetimeMyr = inputs.DiskLifetimeSeconds / MyrSeconds * Scatter(disk.LifeScatter, ref random);
        var scattered = inputs with { DiskPercent = diskPercent, DiskLifetimeSeconds = lifetimeMyr * MyrSeconds };
        double total = mass * disk.SolarToEarth * diskPercent / 100;
        double solid = total * Math.Min(.5, disk.SolidFraction * Math.Pow(10, inputs.MetallicityDex * disk.MetallicityExponent));
        double gas = total - solid;
        double snow = Math.Pow(thermal.EarthTemperature / formation.SnowTemperature, 2) * Math.Sqrt(luminosity);
        if (bounds is { } limits)
        {
            inner = Math.Max(inner, limits.InnerM / AuMetres);
            outer = Math.Min(outer, limits.OuterM / AuMetres);
        }

        var clipped = new DiskBounds(inner * AuMetres, outer * AuMetres);
        var state = new DiskFormationState(scattered, clipped, total * EarthMassKg, solid * EarthMassKg,
            gas * EarthMassKg, 0, 0, luminosity * SolarLuminosityW, snow * AuMetres, null, [], random);
        if (outer <= inner)
            return state;

        double systemScatter = Scatter(formation.SystemScatter, ref random);
        var zones = ImmutableArray.CreateBuilder<DiskZone>(formation.Zones);
        double solidWeight = 0;
        double gasWeight = 0;
        for (int i = 0; i < formation.Zones; i++)
        {
            double radius = inner * Math.Pow(outer / inner, (i + .5) / formation.Zones);
            double weight = Math.Pow(radius, disk.RadialExponent)
                * Math.Exp(formation.RegionalScatter * (2 * random.NextDouble() - 1));
            bool ice = radius > snow;
            solidWeight += weight * (ice ? formation.IceBoost : 1);
            gasWeight += weight;
            zones.Add(new(i, radius * AuMetres, weight, ice, 0, 0));
        }

        for (int i = 0; i < zones.Count; i++)
        {
            var zone = zones[i];
            zones[i] = zone with
            {
                SolidKg = solid * disk.Efficiency * zone.Weight * (zone.Ice ? formation.IceBoost : 1) / solidWeight * EarthMassKg,
                GasKg = gas * formation.GasEfficiency * zone.Weight / gasWeight * EarthMassKg,
            };
        }

        return state with
        {
            SolidKg = state.RawSolidKg,
            GasKg = state.RawGasKg,
            SystemScatter = systemScatter,
            Zones = zones.MoveToImmutable(),
            Continuation = random,
        };
    }

    private static double Scatter(double size, ref LegacyMulberry32V1 random) =>
        Math.Exp(size * (random.NextDouble() + random.NextDouble() + random.NextDouble() + random.NextDouble() - 2));
}
