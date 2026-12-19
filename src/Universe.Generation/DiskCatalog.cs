using System.Text.Json;

namespace Universe.Generation;

public sealed record DiskCatalog(int Version, DiskDefaults Disk, DiskFormationDefaults Formation, DiskThermalDefaults Thermal)
{
    public static DiskCatalog Load(Stream json)
    {
        var catalog = JsonSerializer.Deserialize<DiskCatalog>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        });
        if (catalog is not { Version: 1, Formation.Zones: > 0 })
            throw new InvalidDataException("Expected disk catalog version 1 with at least one zone.");
        return catalog;
    }
}

public sealed record DiskDefaults(double MassScatter, double LifeScatter, double SolarToEarth,
    double MetallicityExponent, double SolidFraction, double Efficiency, double RadialExponent,
    double InnerAU, double OuterAU);
public sealed record DiskFormationDefaults(int Zones, double RegionalScatter, double SystemScatter,
    double IceBoost, double SnowTemperature, double GasEfficiency);
public sealed record DiskThermalDefaults(double EarthTemperature, double LuminosityExponent);
