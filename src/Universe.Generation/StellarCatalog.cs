using System.Text.Json;

namespace Universe.Generation;

public sealed record StellarCatalog(int Version, StellarProjection Stellar, StellarPopulation Population,
    StellarEvolution Evolution, StellarMultiples Multiple, double ManualLuminosityExponent, double ManualAgeGyr)
{
    public static StellarCatalog Load(Stream json)
    {
        var catalog = JsonSerializer.Deserialize<StellarCatalog>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        });
        if (catalog is not { Version: 1 })
            throw new InvalidDataException("Expected stellar catalog version 1.");
        return catalog;
    }
}

public sealed record StellarProjection(double SolarKelvin, double RadiusExponent, double MetalTemperatureExponent,
    double MinKelvin, double MaxKelvin, double SpectralStrength, double Exposure);
public sealed record StellarPopulation(double MinMass, double BreakMass, double MaxMass, double LowSlope,
    double HighSlope, double MaxAge, double MetalMean, double MetalScatter, double DiskMassExponent,
    double DiskLifeExponent, double ActivityFloor, double ActivityCeiling);
public sealed record StellarEvolution(double GiantFraction, double GiantRadiusFactor, double GiantLuminosityFactor,
    double EngulfFactor, double WhiteDwarfCooling, bool SupernovaSurvival);
public sealed record StellarMultiples(double BinaryChance, double TripleChance, double MinSeparation,
    double MaxSeparation, double OuterRatio);
