using System.Collections.Immutable;
using Universe.Core;

namespace Universe.Generation;

public enum PlanetClass { Rocky, SubNeptune, Giant }
public enum PlanetComposition { RockDominated, VolatileRich }
public enum PlanetThermalRegime { Cold, Intermediate, Hot }
public enum PlanetLossReason { Engulfed, Supernova, MultipleEvolutionUnresolved }

public sealed record PlanetState(PlanetaryPrecursor Precursor, double MassKg, double RadiusM,
    double GasFraction, double IceFraction, PlanetClass Class, PlanetComposition Composition,
    double OrbitM, double TemperatureK, PlanetThermalRegime ThermalRegime,
    double? BirthOrbitM = null, double? BirthTemperatureK = null)
{
    public StableId Id => Precursor.Id;
    public int Ordinal => Precursor.Ordinal;
}

public readonly record struct PlanetLoss(StableId Id, int Ordinal, PlanetLossReason Reason);
public sealed record PlanetEvolutionHistory(string Stage, ImmutableArray<PlanetLoss> Lost);

public sealed record PlanetarySystem(StellarSystem Stellar, FormationSimulationResult Formation,
    ImmutableArray<PlanetState> BirthPlanets, ImmutableArray<PlanetState> Planets,
    double HostLuminosityW, double SnowLineM, double? FormationSnowLineM, PlanetEvolutionHistory? History)
{
    public DiskBounds? SourceBounds { get; init; }
}
