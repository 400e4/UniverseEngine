using System.Collections.Immutable;
using System.Numerics;
using Universe.Core;
using Universe.Generation;
using Universe.Rendering;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.PlanetarySystemGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Desktop;

// Pure composition adapter. The renderer consumes only the resulting overview.
internal static class OverviewScene
{
    public const int LayoutVersion = 1;
    public const double DefaultSeed = 42;

    public static SystemOverview Create(double seed)
    {
        Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "assets", "config", name));
        using var stars = Open("stellar.v1.json");
        using var disks = Open("disk.v1.json");
        using var formation = Open("formation.v1.json");
        using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        var generator = new PlanetarySystemGenerator(StellarCatalog.Load(stars), DiskCatalog.Load(disks),
            FormationCatalog.Load(formation), PlanetCatalog.Load(planets));
        var intrinsic = generator.Generate(new(seed, Automatic: true, MassKg: SolarMassKg,
            MetallicityDex: 0, DiskPercent: 3, DiskLifetimeSeconds: 3 * MyrSeconds));
        var rings = new SecondarySystemGenerator(generator, SecondaryBodyCatalog.Load(secondary))
            .Complete(intrinsic).Planets;
        return Map(intrinsic, rings);
    }

    internal static SystemOverview Map(PlanetarySystem system, ImmutableArray<PlanetSecondaries> satellites)
    {
        double seed = system.Stellar.Formation.Seed;
        var star = system.Stellar.CurrentHost;
        var id = StableId.FromSeed(LegacyMulberry32V1.CoerceSeed(seed), 0x53544152, LayoutVersion, 0); // STAR
        var bodies = ImmutableArray.CreateBuilder<OverviewBody>(system.Planets.Length + 1);
        double starRadius = 3.7 + .55 * Math.Clamp(Math.Log10(star.RadiusM / SolarRadiusM), -2, 2);
        string host = system.Stellar.Multiple is { } multiple ? $"{multiple.Mode}-type host" : "Star";
        var classification = star.Classification;
        var starColor = new Vector3((float)star.Rgb.Red, (float)star.Rgb.Green, (float)star.Rgb.Blue);
        starColor = Vector3.Clamp(starColor * .70f, new(.04f), Vector3.One);
        bodies.Add(new(id, $"{host} · {classification.SpectralClass}{classification.Subtype} {classification.LuminosityClass}".TrimEnd(),
            default, starRadius, 0, starColor, star.MassKg, star.RadiusM, 0, star.TemperatureK, null));

        var byPlanet = satellites.ToDictionary(p => p.Planet.Id, p => p.Satellites.Ring);
        double orbit = 0, previousRadius = starRadius;
        foreach (var planet in system.Planets.OrderBy(p => p.OrbitM).ThenBy(p => p.Ordinal))
        {
            double radius = Math.Clamp(.83 + .47 * Math.Log2(1 + planet.RadiusM / EarthRadiusM), .9, 2.6);
            OverviewRing? ring = null;
            if (byPlanet.GetValueOrDefault(planet.Id) is { } actualRing)
            {
                var color = Vector3.Lerp(new(.66f, .45f, .28f), new(.50f, .76f, .90f), (float)actualRing.IceFraction);
                ring = new(radius * actualRing.InnerRadiusM / planet.RadiusM,
                    radius * actualRing.OuterRadiusM / planet.RadiusM, color);
            }
            double outer = ring?.OuterRadius ?? radius;
            orbit = Math.Max(6 + 4 * Math.Log2(1 + 3 * (planet.OrbitM / AuMetres)),
                orbit + previousRadius + outer + 1.05);
            previousRadius = outer;
            double phase = (bodies.Count * 2.399963229728653 + .6) % Math.Tau;
            var position = new Vector3d(orbit * Math.Cos(phase), 0, orbit * Math.Sin(phase));
            bodies.Add(new(planet.Id, $"{planet.Class} · zone {planet.Ordinal}", position, radius, orbit, Color(planet),
                planet.MassKg, planet.RadiusM, planet.OrbitM, planet.TemperatureK, ring));
        }
        return new(seed, bodies.MoveToImmutable(), Math.Max(8, orbit + previousRadius));
    }

    private static Vector3 Color(PlanetState p)
    {
        var baseColor = p.Class switch
        {
            PlanetClass.Giant => new Vector3(.86f, .48f, .19f),
            PlanetClass.SubNeptune => new Vector3(.22f, .67f, .86f),
            _ => new Vector3(.70f, .32f, .18f),
        };
        return p.Composition == PlanetComposition.VolatileRich
            ? Vector3.Lerp(baseColor, new(.46f, .72f, .94f), .6f) : baseColor;
    }

    internal static string Describe(OverviewBody body) => body.DisplayOrbit == 0
        ? FormattableString.Invariant($"{body.Label} · {body.MassKg / SolarMassKg:F2} M☉ · {body.TemperatureK:F0} K")
        : FormattableString.Invariant($"{body.Label} · {body.MassKg / EarthMassKg:F2} M⊕ · {body.OrbitM / AuMetres:F2} AU · {body.TemperatureK:F0} K");
}
