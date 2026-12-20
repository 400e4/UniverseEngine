using System.Collections.Immutable;
using System.Numerics;
using Universe.Core;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using Universe.Terrain;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.PlanetarySystemGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Desktop;

/// <summary>Generates one system at startup, then maps N2 snapshots to renderer-neutral frames.</summary>
internal sealed class OverviewSceneModel
{
    private const double CompressionScaleAu = 12;
    private readonly OrbitHierarchy _hierarchy;
    private readonly ImmutableArray<BodyTemplate> _templates;
    private readonly ImmutableArray<GuideTemplate> _guides;
    private readonly StableId _rootId;
    private readonly StableId _primaryStarId;
    private SurfaceRenderDescriptor? _sourceAppearancePreset;

    internal OverviewSceneModel(SecondarySystem generated, StellarGenerationInput input)
    {
        GeneratedSystem = generated;
        Configuration = new((long)input.Seed, input.MassKg / SolarMassKg, input.MetallicityDex,
            input.DiskPercent, input.DiskLifetimeSeconds / MyrSeconds,
            input.Automatic ? OverviewPopulationMode.Procedural : OverviewPopulationMode.Manual);
        _hierarchy = OrbitalPropagationModel.Build(generated);
        _rootId = _hierarchy.Bodies.Single(x => x.ParentId is null).Id;
        var byKey = _hierarchy.Bodies.ToDictionary(x => x.Key, StringComparer.Ordinal);
        var templates = new List<BodyTemplate>();
        ImmutableArray<StellarState> stars = generated.Intrinsic.Stellar.Multiple?.Stars
            ?? [generated.Intrinsic.Stellar.Primary];
        for (int i = 0; i < stars.Length; i++)
        {
            string key = ((char)('A' + i)).ToString();
            var state = stars[i];
            string classification = $"{state.Properties.Classification.SpectralClass}{state.Properties.Classification.Subtype} {state.Properties.Classification.LuminosityClass}".TrimEnd();
            string label = stars.Length == 1 ? $"Star · {classification}" : $"Star {key} · {classification}";
            templates.Add(new(byKey[key], label, StarOverviewRadius(state.Properties.RadiusM),
                state.Properties.MassKg, state.Properties.RadiusM, state.Properties.TemperatureK,
                StarColor(state.Properties.Rgb), null, default));
        }

        for (int i = 0; i < generated.Intrinsic.Planets.Length; i++)
        {
            var planet = generated.Intrinsic.Planets[i];
            string key = $"P{i + 1}";
            var secondaries = generated.Planets.Single(x => x.Planet.Ordinal == planet.Ordinal);
            OverviewRing? ring = secondaries.Satellites.Ring is { } sourceRing
                ? new(sourceRing.InnerRadiusM, sourceRing.OuterRadiusM, 0, 0,
                    Vector3.Lerp(new(.66f, .45f, .28f), new(.50f, .76f, .90f), (float)sourceRing.IceFraction), default)
                : null;
            string label = $"{planet.Class} · zone {planet.Ordinal}";
            var planetSurface = ResolveSurface(planet.Id, secondaries.LegacyRotationSeed,
                planet.Class != PlanetClass.Rocky, planet.MassKg / EarthMassKg, planet.GasFraction,
                planet.IceFraction, planet.RadiusM, planet.TemperatureK, secondaries.Rotation);
            templates.Add(new(byKey[key], label, PlanetOverviewRadius(planet.RadiusM), planet.MassKg,
                planet.RadiusM, planet.TemperatureK, PlanetColor(planet), ring, default, planetSurface));
            foreach (var moon in secondaries.Satellites.Moons)
            {
                string moonKey = $"{key}.L{moon.Ordinal + 1}";
                templates.Add(new(byKey[moonKey], $"Moon {moon.Ordinal + 1} of {label}", MoonOverviewRadius(moon.RadiusM),
                    moon.MassKg, moon.RadiusM, moon.TemperatureK, PlanetColor(moon.Composition, PlanetClass.Rocky), null,
                    default, ResolveSurface(moon.Id, moon.LegacySeed, moon.GasFraction > .25,
                        moon.MassKg / EarthMassKg, moon.GasFraction, moon.IceFraction, moon.RadiusM,
                        moon.TemperatureK, moon.Rotation)));
            }
        }

        _primaryStarId = byKey["A"].Id;
        _templates = templates.Select(x => x with { LightSourceId = _primaryStarId }).ToImmutableArray();
        _guides = _hierarchy.Bodies.Where(x => x.Orbit is not null).Select(x =>
        {
            var orbit = x.Orbit!;
            double factor = x.PositionScale;
            var scaled = orbit with
            {
                SemiMajorAxisMetres = orbit.SemiMajorAxisMetres * Math.Abs(factor),
                ArgumentOfPeriapsisRadians = orbit.ArgumentOfPeriapsisRadians + (factor < 0 ? Math.PI : 0),
            };
            return new GuideTemplate(x.Id, x.ParentId!.Value, scaled);
        }).ToImmutableArray();

        Multiplicity = generated.Intrinsic.Stellar.Multiple is { } multiple
            ? $"{stars.Length}-star {multiple.Mode}-type multiple" : "single star";
    }

    public SecondarySystem GeneratedSystem { get; }
    public OverviewConfiguration Configuration { get; }
    public string Multiplicity { get; }
    public int GeneratedSystemCount => 1;

    public void SetSourceAppearancePreset(string preset)
    {
        var body = preset switch
        {
            "rocky" => new SurfaceBodyProperties(new StableId(1), 42, false, 1, 0, .02, 6_000_000, 288, 24, 23.4*Math.PI/180, false),
            "icy" => new SurfaceBodyProperties(new StableId(1), 14, false, .35, 0, .82, 4_200_000, 125, 30, 5*Math.PI/180, false),
            "ocean" => new SurfaceBodyProperties(new StableId(1), 31, false, 1.2, 0, .35, 6_500_000, 285, 19, 18*Math.PI/180, false),
            _ => throw new ArgumentOutOfRangeException(nameof(preset)),
        };
        var d = SurfaceDescriptor.FromBody(body with { Id = _templates.First(x => x.Definition.Key == "P1").Definition.Id });
        _sourceAppearancePreset = new(d.BodyId, d.Seed, false,
            new(d.Seed, (float)d.RadiusM, (float)d.SurfaceTemperatureK, (float)d.Water),
            new((float)d.Air, (float)d.Geo, (float)d.Age, (float)d.Morph),
            new((float)d.Erosion, (float)d.Volcanic, (float)d.LatitudeCoolingK, (float)d.SeasonAmplitudeK),
            new((float)d.LapseRateKPerKm, (float)d.HeatTransport, (float)d.TidalContrastK, (float)d.ClimateTilt),
            new((float)d.ContinentRelief, (float)d.CoastRoughness, (float)d.MountainRelief, (float)d.ValleyDepth),
            d.ClimateLocked ? 1 : 0, (float)d.IceFraction,
            new((float)d.SourceRockColor.X,(float)d.SourceRockColor.Y,(float)d.SourceRockColor.Z,1),
            new((float)d.SourceAccentColor.X,(float)d.SourceAccentColor.Y,(float)d.SourceAccentColor.Z,1),
            new((float)d.SourceGasColor.X,(float)d.SourceGasColor.Y,(float)d.SourceGasColor.Z,1),
            new((float)d.SourceIceTint.X,(float)d.SourceIceTint.Y,(float)d.SourceIceTint.Z,1),
            new((float)d.SourceLiquidAbsorption.X,(float)d.SourceLiquidAbsorption.Y,(float)d.SourceLiquidAbsorption.Z,0),
            new((float)d.SourceLiquidScatter.X,(float)d.SourceLiquidScatter.Y,(float)d.SourceLiquidScatter.Z,0),
            (float)d.SourceIceCover);
    }

    public SystemOverview Evaluate(double timeSeconds, OverviewScaleMode scaleMode)
    {
        var snapshot = OrbitEvaluator.Evaluate(_hierarchy, timeSeconds);
        var overviewPositions = new Dictionary<StableId, Vector3d>(_hierarchy.Bodies.Length);
        foreach (var body in _hierarchy.Bodies)
        {
            if (body.ParentId is null)
            {
                overviewPositions[body.Id] = default;
                continue;
            }
            Vector3d parent = overviewPositions[body.ParentId.Value];
            overviewPositions[body.Id] = parent + Compress(snapshot.Bodies[body.Id].PositionInParentMetres);
        }

        var bodies = ImmutableArray.CreateBuilder<OverviewBody>(_templates.Length);
        foreach (var template in _templates)
        {
            var surface = template.Definition.Key == "P1" && _sourceAppearancePreset is { } preset
                ? preset : template.Surface;
            double renderedRadius = surface?.SeedRadiusTempWater.Y ?? template.RadiusM;
            var state = snapshot.Bodies[template.Definition.Id];
            var ring = template.Ring;
            if (ring is { } source)
            {
                double overviewRadius = template.OverviewRadius;
                var normal = state.BodyFixedFrameId is { } fixedId
                    ? snapshot.Frames.TransformDirection(fixedId, _rootId, new(0, 0, 1)) : new Vector3d(0, 1, 0);
                ring = source with
                {
                    OverviewInnerRadius = overviewRadius * source.InnerRadiusM / template.RadiusM,
                    OverviewOuterRadius = overviewRadius * source.OuterRadiusM / template.RadiusM,
                    Normal = normal,
                };
            }
            double spinPhase = template.Definition.Spin is { } spin
                ? Math.IEEERemainder(spin.PhaseAtEpochRadians
                    + spin.AngularVelocityRadiansPerSecond * (timeSeconds - spin.EpochSeconds), Math.Tau)
                : 0;
            Rotation3d bodyOrientation = state.BodyFixedFrameId is { } bodyFixed
                ? snapshot.Frames.Orientation(bodyFixed) : Rotation3d.Identity;
            bodies.Add(new OverviewBody(template.Definition.Id, template.Definition.Key, template.Label,
                state.BarycentricPositionMetres, overviewPositions[template.Definition.Id], renderedRadius,
                template.OverviewRadius, template.Color, template.MassKg, renderedRadius,
                template.Definition.Orbit?.SemiMajorAxisMetres ?? 0, template.TemperatureK, spinPhase,
                snapshot.Bodies[template.LightSourceId].BarycentricPositionMetres,
                overviewPositions[template.LightSourceId], ring)
            { Surface = surface, BodyFixedToWorld = template.Definition.Key == "P1" && _sourceAppearancePreset.HasValue ? Rotation3d.Identity : bodyOrientation });
        }

        var guides = ImmutableArray.CreateBuilder<OverviewOrbitGuide>(_guides.Length);
        foreach (var guide in _guides)
            guides.Add(new(guide.BodyId, guide.ParentId, snapshot.Bodies[guide.ParentId].BarycentricPositionMetres,
                overviewPositions[guide.ParentId], guide.Elements));

        double physicalExtent = 0, overviewExtent = 0;
        var physicalReach = new Dictionary<StableId, double>(_hierarchy.Bodies.Length);
        var overviewReach = new Dictionary<StableId, double>(_hierarchy.Bodies.Length);
        foreach (var body in _hierarchy.Bodies)
        {
            double physicalParent = body.ParentId is { } pid ? physicalReach[pid] : 0;
            double overviewParent = body.ParentId is { } oid ? overviewReach[oid] : 0;
            double maximumOrbit = body.Orbit is { } orbit
                ? orbit.SemiMajorAxisMetres * (1 + orbit.Eccentricity) * Math.Abs(body.PositionScale) : 0;
            physicalReach[body.Id] = physicalParent + maximumOrbit;
            overviewReach[body.Id] = overviewParent + OverviewLength(maximumOrbit);
            physicalExtent = Math.Max(physicalExtent, physicalReach[body.Id]);
            overviewExtent = Math.Max(overviewExtent, overviewReach[body.Id]);
        }
        foreach (var body in _templates)
        {
            physicalExtent = Math.Max(physicalExtent, physicalReach[body.Definition.Id] + body.RadiusM);
            overviewExtent = Math.Max(overviewExtent, overviewReach[body.Definition.Id] + body.OverviewRadius);
        }
        return new(Configuration, Multiplicity, bodies.MoveToImmutable(), guides.MoveToImmutable(),
            scaleMode, timeSeconds, Math.Max(physicalExtent, 1), Math.Max(overviewExtent, 8), _primaryStarId);
    }

    private static Vector3d Compress(Vector3d metres)
    {
        double radius = Math.Sqrt(metres.X * metres.X + metres.Y * metres.Y + metres.Z * metres.Z);
        if (radius == 0) return default;
        double compressed = OverviewLength(radius);
        return (compressed / radius) * metres;
    }

    private static double OverviewLength(double metres) =>
        CompressionScaleAu * Math.Log(1 + metres / AuMetres / CompressionScaleAu);

    private static double StarOverviewRadius(double radiusM) =>
        Math.Clamp(.12 + .025 * Math.Log2(radiusM / SolarRadiusM), .055, .22);

    private static double PlanetOverviewRadius(double radiusM) =>
        Math.Clamp(.026 + .014 * Math.Log2(1 + radiusM / EarthRadiusM), .026, .11);

    private static double MoonOverviewRadius(double radiusM) =>
        Math.Clamp(.009 + .006 * Math.Log2(1 + radiusM / EarthRadiusM), .009, .035);

    private static Vector3 StarColor(StellarRgb color) => Vector3.Clamp(
        new Vector3((float)color.Red, (float)color.Green, (float)color.Blue) * .70f, new(.04f), Vector3.One);

    private static SurfaceRenderDescriptor ResolveSurface(StableId id, int seed, bool gas, double massEarth,
        double gasFraction, double iceFraction, double radiusM, double temperatureK, BodyRotation rotation)
    {
        var d = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(id, seed, gas, massEarth,
            gasFraction, iceFraction, radiusM, temperatureK, rotation.PeriodSeconds / 3600,
            rotation.AxialTiltRadians, rotation.Locked));
        return new(d.BodyId, d.Seed, d.IsGasBody,
            new(d.Seed % 100000, (float)d.RadiusM, (float)d.SurfaceTemperatureK, (float)d.Water),
            new((float)d.Air, (float)d.Geo, (float)d.Age, (float)d.Morph),
            new((float)d.Erosion, (float)d.Volcanic, (float)d.LatitudeCoolingK, (float)d.SeasonAmplitudeK),
            new((float)d.LapseRateKPerKm, (float)d.HeatTransport, (float)d.TidalContrastK, (float)d.ClimateTilt),
            new((float)d.ContinentRelief, (float)d.CoastRoughness, (float)d.MountainRelief, (float)d.ValleyDepth),
            d.ClimateLocked ? 1 : 0, (float)d.IceFraction,
            new((float)d.SourceRockColor.X, (float)d.SourceRockColor.Y, (float)d.SourceRockColor.Z, 1),
            new((float)d.SourceAccentColor.X, (float)d.SourceAccentColor.Y, (float)d.SourceAccentColor.Z, 1),
            new((float)d.SourceGasColor.X, (float)d.SourceGasColor.Y, (float)d.SourceGasColor.Z, 1),
            new((float)d.SourceIceTint.X, (float)d.SourceIceTint.Y, (float)d.SourceIceTint.Z, (float)d.SourceIceCover),
            new((float)d.SourceLiquidAbsorption.X, (float)d.SourceLiquidAbsorption.Y, (float)d.SourceLiquidAbsorption.Z, 0),
            new((float)d.SourceLiquidScatter.X, (float)d.SourceLiquidScatter.Y, (float)d.SourceLiquidScatter.Z, 0), (float)d.SourceIceCover);
    }

    private static Vector3 PlanetColor(PlanetState planet) => PlanetColor(planet.Composition, planet.Class);

    private static Vector3 PlanetColor(PlanetComposition composition, PlanetClass planetClass)
    {
        var baseColor = planetClass switch
        {
            PlanetClass.Giant => new Vector3(.86f, .48f, .19f),
            PlanetClass.SubNeptune => new Vector3(.22f, .67f, .86f),
            _ => new Vector3(.70f, .32f, .18f),
        };
        return composition == PlanetComposition.VolatileRich
            ? Vector3.Lerp(baseColor, new(.46f, .72f, .94f), .6f) : baseColor;
    }

    private sealed record BodyTemplate(OrbitBodyDefinition Definition, string Label, double OverviewRadius,
        double MassKg, double RadiusM, double TemperatureK, Vector3 Color, OverviewRing? Ring, StableId LightSourceId,
        SurfaceRenderDescriptor? Surface = null);

    private sealed record GuideTemplate(StableId BodyId, StableId ParentId, KeplerianElements Elements);
}

internal static class OverviewScene
{
    public const int LayoutVersion = 2;
    public const double DefaultSeed = 42;

    public static OverviewSceneModel Create(StellarGenerationInput input)
    {
        Stream Open(string name) => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "assets", "config", name));
        using var stars = Open("stellar.v1.json"); using var disks = Open("disk.v1.json");
        using var formation = Open("formation.v1.json"); using var planets = Open("planet.v1.json");
        using var secondary = Open("secondary-bodies.v1.json");
        var generator = new PlanetarySystemGenerator(StellarCatalog.Load(stars), DiskCatalog.Load(disks),
            FormationCatalog.Load(formation), PlanetCatalog.Load(planets));
        var generated = new SecondarySystemGenerator(generator, SecondaryBodyCatalog.Load(secondary)).Generate(input);
        return new(generated, input);
    }

    internal static string Describe(OverviewBody body, OverviewScaleMode mode) =>
        body.OrbitM == 0
            ? FormattableString.Invariant($"{body.Label} · {body.MassKg / SolarMassKg:F2} M☉ · {body.TemperatureK:F0} K")
            : FormattableString.Invariant($"{body.Label} · {body.MassKg / EarthMassKg:F2} M⊕ · {body.OrbitM / AuMetres:F3} AU · {body.TemperatureK:F0} K");
}
