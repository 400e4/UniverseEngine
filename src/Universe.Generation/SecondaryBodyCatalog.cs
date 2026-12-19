using System.Collections.Immutable;
using System.Text.Json;

namespace Universe.Generation;

public sealed record SecondaryBodyCatalog(int Version, RotationDefaults Rotation, SatelliteDefaults Satellites,
    MinorBodyDefaults MinorBodies)
{
    public static SecondaryBodyCatalog Load(Stream json)
    {
        var catalog = JsonSerializer.Deserialize<SecondaryBodyCatalog>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        });
        if (catalog is not { Version: 1 } || !ValidSlopes(catalog.MinorBodies.Slopes.Belt)
            || !ValidSlopes(catalog.MinorBodies.Slopes.Outer) || !ValidSlopes(catalog.MinorBodies.Slopes.Comet))
            throw new InvalidDataException("Expected secondary body catalog version 1 with three valid slopes per region.");
        return catalog;
    }

    private static bool ValidSlopes(ImmutableArray<double> slopes) =>
        !slopes.IsDefault && slopes.Length == 3 && slopes.All(slope => double.IsFinite(slope) && slope != 1);
}

public sealed record RotationDefaults(double RockHours, double GasHours, double RockSigma, double GasSigma,
    double RetrogradeRock, double RetrogradeGas, double TiltDegrees, double ExtremeTiltChance, double AgeGyr,
    double LockingEfficiency, double RockK2Q, double GasK2Q, double MaxFlattening, double BreakupSafetyFactor,
    double RockResponse, double GasResponse, double PreviewHoursPerSecond);

public sealed record SatelliteDefaults(double RingChanceRock, double RingChanceGas, double MoonChanceRock,
    double MoonChanceGas, double MaxMoons, double HillFraction, double MoonBudgetRock,
    double MoonBudgetGas, double RingMassFraction, double Spacing);

public sealed record MinorBodyDefaults(double RetainedFraction, double MinRadius, double MaxRadius,
    MinorBodySlopes Slopes, double DwarfFraction);

public sealed record MinorBodySlopes(ImmutableArray<double> Belt, ImmutableArray<double> Outer,
    ImmutableArray<double> Comet);
