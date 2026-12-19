using System.Collections.Immutable;
using Universe.Core;

namespace Universe.Generation;

public readonly record struct BodyRotation(double PeriodSeconds, double StellarOrbitPeriodSeconds,
    double AxialTiltRadians, double RotationParameter, double Flattening, bool Locked, double LockTimeSeconds,
    double PhaseRadians, double AngularVelocityRadiansPerSecond, double AngularMomentumKgM2PerSecond)
{
    public bool Retrograde => AxialTiltRadians > Math.PI / 2;
}

public sealed record PlanetRing(StableId Id, double InnerRadiusM, double OuterRadiusM, double IceFraction,
    double Opacity, double LegacySeed, double MassKg);

public sealed record PlanetMoon(StableId Id, int Ordinal, int LegacySeed, double MassKg, double RadiusM,
    double GasFraction, double IceFraction, PlanetComposition Composition, double HostOrbitM,
    double FormationOrbitM, double TemperatureK, double OrbitM, double OrbitPeriodSeconds, BodyRotation Rotation);

public readonly record struct MoonPlacement(int Preserved, int Moved, int Rejected, double RejectedMassKg);

public sealed record PlanetSatellites(double HillRadiusM, double RocheLimitM, double OuterLimitM, PlanetRing? Ring,
    ImmutableArray<PlanetMoon> Moons, MoonPlacement Placement, double ResidualMoonBudgetKg);

public sealed record PlanetSecondaries(PlanetState Planet, int LegacyRotationSeed, BodyRotation Rotation,
    PlanetSatellites Satellites);

public sealed record SecondarySystem(PlanetarySystem Intrinsic, ImmutableArray<PlanetSecondaries> BirthPlanets,
    ImmutableArray<PlanetSecondaries> Planets, MinorBodyPopulation MinorBodies);
