using System.Text.Json;

namespace Universe.Generation;

public sealed record PlanetCatalog(int Version, PlanetMaterials Materials, PlanetClassificationDefaults Classification)
{
    public static PlanetCatalog Load(Stream json)
    {
        var catalog = JsonSerializer.Deserialize<PlanetCatalog>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        });
        if (catalog is not { Version: 1 })
            throw new InvalidDataException("Expected planet catalog version 1.");
        return catalog;
    }
}

// The projection formula uses the original densities in grams per cubic centimetre.
public sealed record PlanetMaterials(double RockDensity, double IceDensity, double GasDensity);
public sealed record PlanetClassificationDefaults(double GiantGasFraction, double GiantMinMass,
    double SubNeptuneGasFraction, double IceFraction);
