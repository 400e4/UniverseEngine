using System.Text.Json;

namespace Universe.Generation;

public sealed record FormationCatalog(int Version, AccretionDefaults Formation)
{
    public static FormationCatalog Load(Stream json)
    {
        var catalog = JsonSerializer.Deserialize<FormationCatalog>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        });
        if (catalog is not { Version: 1, Formation.Steps: > 0, Formation.FeedingZones: >= 0 })
            throw new InvalidDataException("Expected formation catalog version 1 with positive steps and a nonnegative feeding radius.");
        return catalog;
    }
}

public sealed record AccretionDefaults(
    double NucleationRate, double NucleationMass, double SeedCoreFraction, double IceCoreFraction,
    double IsolationScale, double IsolationScatter, int FeedingZones, int Steps,
    double GrowthTime, double OrbitalGrowthExponent, double CoreThreshold,
    double CoolingTime, double CoolingExponent, double EnvelopeRate, double GasDecay,
    double MinCore, double MigrationChance, double MigrationMin, double HillSpacing,
    double MergeChance, double EscapeStrength, double EscapeExponent);
