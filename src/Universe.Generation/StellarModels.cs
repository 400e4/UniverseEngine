using System.Collections.Immutable;

namespace Universe.Generation;

public static class StellarUnits
{
    public const double SolarMassKg = 1.98847e30;
    public const double SolarRadiusM = 6.957e8;
    public const double SolarLuminosityW = 3.828e26;
    public const double GyrSeconds = 3.15576e16;
    public const double MyrSeconds = 3.15576e13;
    public const double AuMetres = 149597870700;
}

public sealed record StellarGenerationInput(double Seed, bool Automatic = true,
    double MassKg = StellarUnits.SolarMassKg, double MetallicityDex = 0,
    double DiskPercent = 3, double DiskLifetimeSeconds = 3 * StellarUnits.MyrSeconds);

public readonly record struct StellarRgb(double Red, double Green, double Blue)
{
    public static StellarRgb operator +(StellarRgb a, StellarRgb b) =>
        new(a.Red + b.Red, a.Green + b.Green, a.Blue + b.Blue);
    public static StellarRgb operator *(StellarRgb rgb, double factor) =>
        new(rgb.Red * factor, rgb.Green * factor, rgb.Blue * factor);
}

public sealed record StellarClassification(string SpectralClass, int Subtype, string LuminosityClass);
public sealed record StellarProperties(double MassKg, double RadiusM, double LuminosityW, double TemperatureK,
    StellarRgb Rgb, StellarClassification Classification);
public sealed record FormationInputs(double Seed, double MassKg, double MetallicityDex, double DiskPercent,
    double DiskLifetimeSeconds, double? StellarAgeSeconds);
public sealed record StellarBirth(StellarProperties Properties, double AgeSeconds, double MetallicityDex,
    double? LifetimeSeconds, double? Activity, double DiskPercent, double DiskLifetimeSeconds);
public sealed record StellarState(StellarBirth Birth, StellarProperties Properties, string? Stage,
    double? PeakRadiusM, double? PeakLuminosityW);
public sealed record MultipleStarSystem(ImmutableArray<StellarState> Stars, double SeparationM, double Eccentricity,
    double? OuterSeparationM, string Mode, double InnerBoundM, double OuterBoundM, bool AnyComponentEvolved);
public sealed record StellarSystem(StellarBirth FormationHost, FormationInputs Formation, StellarState Primary,
    StellarProperties CurrentHost, double TotalHostLuminosityW, MultipleStarSystem? Multiple);
