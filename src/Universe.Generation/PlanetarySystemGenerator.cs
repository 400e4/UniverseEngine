using System.Collections.Immutable;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public sealed class PlanetarySystemGenerator(StellarCatalog stellarCatalog, DiskCatalog diskCatalog,
    FormationCatalog formationCatalog, PlanetCatalog planetCatalog)
{
    public const int AlgorithmVersion = 1;
    public const double EarthRadiusM = 6371000;

    private readonly StellarGenerator _stellar = new(stellarCatalog with
    {
        ManualLuminosityExponent = diskCatalog.Thermal.LuminosityExponent,
    });
    private readonly PlanetaryFormationGenerator _formation = new(diskCatalog, formationCatalog);

    /// <summary>Generates a system with optional bounds for a single host. Multiple systems use their own bounds.</summary>
    public PlanetarySystem Generate(StellarGenerationInput input, DiskBounds? bounds = null)
    {
        var stellar = _stellar.Generate(input);
        var formation = bounds is { } limits && stellar.Multiple is null
            ? _formation.Generate(new DiskGenerator(diskCatalog).Generate(stellar.Formation,
                stellar.FormationHost.Properties, limits), stellar.FormationHost)
            : _formation.Generate(stellar);
        var disk = formation.Disk;
        var birth = formation.Precursors.Select(p => ProjectBirthPlanet(p, disk.LuminosityW)).ToImmutableArray();
        var result = new PlanetarySystem(stellar, formation, birth, birth,
            stellar.TotalHostLuminosityW, disk.SnowLineM, null, null)
        {
            SourceBounds = stellar.Multiple is { } companionBounds
                ? new(companionBounds.InnerBoundM, companionBounds.OuterBoundM) : bounds,
        };

        if (stellar.Multiple is { } multiple)
        {
            if (!multiple.AnyComponentEvolved)
                return result;

            var lost = birth.Select(p => new PlanetLoss(p.Id, p.Ordinal, PlanetLossReason.MultipleEvolutionUnresolved))
                .ToImmutableArray();
            return result with { Planets = [], History = new("multiple", lost) };
        }

        if (!input.Automatic)
        {
            // The clipped return precedes the archive's final manual stellar projection.
            if (!disk.Zones.IsEmpty)
                return result;
            var host = _stellar.SamplePopulationBirth(LegacyMulberry32V1.CoerceSeed(input.Seed));
            return result with
            {
                Stellar = stellar with
                {
                    Primary = new(host, host.Properties, null, null, null),
                    CurrentHost = host.Properties,
                    TotalHostLuminosityW = disk.LuminosityW,
                },
            };
        }

        return EvolveSingle(result);
    }

    internal PlanetState ProjectBirthPlanet(PlanetaryPrecursor precursor, double luminosityW)
    {
        var c = planetCatalog.Classification;
        var materials = planetCatalog.Materials;
        double core = precursor.CoreKg / EarthMassKg;
        double envelope = precursor.EnvelopeKg / EarthMassKg;
        double mass = core + envelope;
        double gas = envelope / mass;
        double ice = (precursor.IceKg / EarthMassKg) / mass;
        var planetClass = gas >= c.GiantGasFraction && mass >= c.GiantMinMass ? PlanetClass.Giant
            : gas >= c.SubNeptuneGasFraction ? PlanetClass.SubNeptune : PlanetClass.Rocky;
        var composition = ice >= c.IceFraction ? PlanetComposition.VolatileRich : PlanetComposition.RockDominated;
        double density = 1 / ((1 - gas - ice) / materials.RockDensity
            + ice / materials.IceDensity + gas / materials.GasDensity);
        double radius = Math.Pow(mass * 5.51 / density, 1.0 / 3);
        double temperature = diskCatalog.Thermal.EarthTemperature * Math.Pow(luminosityW / SolarLuminosityW, .25)
            / Math.Sqrt(precursor.OrbitM / AuMetres);

        return new(precursor, mass * EarthMassKg, radius * EarthRadiusM, gas, ice, planetClass, composition,
            precursor.OrbitM, temperature, ThermalRegime(temperature));
    }

    private PlanetarySystem EvolveSingle(PlanetarySystem system)
    {
        var star = system.Stellar.Primary;
        var birth = system.Stellar.FormationHost.Properties;
        var evolution = stellarCatalog.Evolution;
        double luminosity = system.HostLuminosityW / SolarLuminosityW;
        double engulfLimit = star.PeakRadiusM!.Value / SolarRadiusM * .00465047 * evolution.EngulfFactor;
        bool blast = star.Stage is "neutron star" or "black hole" && !evolution.SupernovaSurvival;
        double expansion = (birth.MassKg / SolarMassKg) / (star.Properties.MassKg / SolarMassKg);

        var planets = ImmutableArray.CreateBuilder<PlanetState>();
        var lost = ImmutableArray.CreateBuilder<PlanetLoss>();
        foreach (var p in system.BirthPlanets)
        {
            double orbit = p.OrbitM / AuMetres;
            bool engulfed = orbit < engulfLimit;
            if (engulfed || blast)
            {
                lost.Add(new(p.Id, p.Ordinal, engulfed ? PlanetLossReason.Engulfed : PlanetLossReason.Supernova));
                continue;
            }

            orbit *= expansion;
            // The evolution function uses its own literal, including on the main sequence.
            double temperature = 278 * Math.Pow(Math.Max(0, luminosity), .25) / Math.Sqrt(orbit);
            planets.Add(p with
            {
                BirthOrbitM = p.OrbitM,
                BirthTemperatureK = p.TemperatureK,
                OrbitM = orbit * AuMetres,
                TemperatureK = temperature,
                ThermalRegime = ThermalRegime(temperature),
            });
        }

        return system with
        {
            Planets = planets.ToImmutable(),
            SnowLineM = system.SnowLineM * Math.Sqrt(luminosity / (birth.LuminosityW / SolarLuminosityW)),
            FormationSnowLineM = system.SnowLineM,
            History = new(star.Stage!, lost.ToImmutable()),
        };
    }

    private static PlanetThermalRegime ThermalRegime(double temperature) =>
        temperature < 170 ? PlanetThermalRegime.Cold
            : temperature > 400 ? PlanetThermalRegime.Hot : PlanetThermalRegime.Intermediate;
}
