using System.Collections.Immutable;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public sealed class StellarGenerator(StellarCatalog catalog)
{
    public StellarSystem Generate(StellarGenerationInput input)
    {
        if (!input.Automatic)
        {
            var k = catalog.Stellar;
            double mass = input.MassKg / SolarMassKg;
            double luminosity = Math.Pow(mass, catalog.ManualLuminosityExponent);
            double radius = Math.Pow(mass, k.RadiusExponent);
            double temperature = Math.Clamp(k.SolarKelvin * Math.Pow(luminosity / (radius * radius), .25)
                * Math.Pow(10, input.MetallicityDex * k.MetalTemperatureExponent), k.MinKelvin, k.MaxKelvin);
            var birth = new StellarBirth(Properties(mass, radius, luminosity, temperature),
                catalog.ManualAgeGyr * GyrSeconds, input.MetallicityDex, null, null,
                input.DiskPercent, input.DiskLifetimeSeconds);
            return Single(input, birth, new(birth, birth.Properties, null, null, null));
        }

        uint seed = LegacyMulberry32V1.CoerceSeed(input.Seed);
        var primary = SamplePopulationBirth(seed);
        var random = new LegacyMulberry32V1(seed ^ 0x371928);
        var multiple = catalog.Multiple;
        double massSolar = primary.Properties.MassKg / SolarMassKg;
        if (random.NextDouble() >= Math.Min(.85, multiple.BinaryChance * Math.Pow(massSolar, .25)))
            return Single(input, primary, Evolve(primary));

        var secondary = Companion(primary, Math.Max(.08, massSolar * (.2 + .8 * random.NextDouble())));
        double separation = multiple.MinSeparation * Math.Pow(multiple.MaxSeparation / multiple.MinSeparation, random.NextDouble());
        double e = .5 * random.NextDouble();
        double combinedMass = primary.Properties.MassKg + secondary.Properties.MassKg;
        double mu = secondary.Properties.MassKg / combinedMass;
        double sc = separation * (.464 - .38 * mu - .631 * e + .586 * mu * e + .15 * e * e - .198 * mu * e * e);
        double pc = separation * (1.60 + 5.10 * e - 2.22 * e * e + 4.12 * mu - 4.27 * e * mu
            - 5.09 * mu * mu + 4.61 * e * e * mu * mu);
        bool triple = random.NextDouble() < multiple.TripleChance;
        double outer = separation * multiple.OuterRatio;
        var first = Evolve(primary);
        var second = Evolve(secondary);
        ImmutableArray<StellarState> stars = triple
            ? [first, second, Evolve(Companion(primary, Math.Max(.08, massSolar * (.2 + .8 * random.NextDouble()))))]
            : [first, second];
        bool circumbinary = separation < 1;
        var birthHost = circumbinary ? primary with { Properties = primary.Properties with
        {
            MassKg = combinedMass,
            LuminosityW = primary.Properties.LuminosityW + secondary.Properties.LuminosityW,
        }} : primary;

        var host = first.Properties;
        double total = host.LuminosityW;
        var rgb = host.Rgb * (host.LuminosityW / SolarLuminosityW);
        if (circumbinary)
        {
            total += second.Properties.LuminosityW;
            host = host with { MassKg = host.MassKg + second.Properties.MassKg };
            rgb += second.Properties.Rgb * (second.Properties.LuminosityW / SolarLuminosityW);
        }
        host = host with { Rgb = rgb * (1 / Math.Max(1e-20, total / SolarLuminosityW)) };
        return new(birthHost, Formation(input, birthHost), first, host, total,
            new(stars, separation * AuMetres, e, triple ? outer * AuMetres : null,
                circumbinary ? "P" : "S", circumbinary ? pc * AuMetres : 0,
                circumbinary ? (triple ? outer * .15 * AuMetres : double.PositiveInfinity) : sc * AuMetres,
                stars.Any(star => star.Stage != "main sequence")));
    }

    private static FormationInputs Formation(StellarGenerationInput input, StellarBirth host) =>
        new(input.Seed, host.Properties.MassKg, host.MetallicityDex, host.DiskPercent,
            host.DiskLifetimeSeconds, input.Automatic ? host.AgeSeconds : null);

    private static StellarSystem Single(StellarGenerationInput input, StellarBirth birth, StellarState state) =>
        new(birth, Formation(input, birth), state, state.Properties, state.Properties.LuminosityW, null);

    internal StellarBirth SamplePopulationBirth(uint seed)
    {
        var k = catalog.Population;
        var random = new LegacyMulberry32V1(seed ^ 0x713a93);
        double low = Integral(k.MinMass, k.BreakMass, k.LowSlope);
        double high = Math.Pow(k.BreakMass, k.HighSlope - k.LowSlope) * Integral(k.BreakMass, k.MaxMass, k.HighSlope);
        double mass = random.NextDouble() < low / (low + high)
            ? Sample(k.MinMass, k.BreakMass, k.LowSlope, random.NextDouble())
            : Sample(k.BreakMass, k.MaxMass, k.HighSlope, random.NextDouble());
        double luminosity = mass < 20 ? CompanionLuminosity(mass) : 1.5 * Math.Pow(20, 3.5) * Math.Pow(mass / 20, 1.5);
        double age = random.NextDouble() * k.MaxAge;
        double metal = Math.Clamp(k.MetalMean + k.MetalScatter
            * (random.NextDouble() + random.NextDouble() + random.NextDouble() + random.NextDouble() - 2)
            * Math.Sqrt(3), -2.5, .7);
        double radius = Math.Pow(mass, mass < 1 ? .8 : .65);
        return new(Properties(mass, radius, luminosity, Temperature(luminosity, radius)),
            age * GyrSeconds, metal, 10 * mass / luminosity * GyrSeconds,
            Math.Clamp(Math.Pow(1 / Math.Max(.08, age), .6) * (mass < .6 ? 2 : 1), k.ActivityFloor, k.ActivityCeiling),
            Math.Clamp(3 * Math.Pow(mass, k.DiskMassExponent), .1, 10),
            Math.Clamp(3 * Math.Pow(mass, k.DiskLifeExponent), .5, 10) * MyrSeconds);
    }

    private static double Integral(double a, double b, double slope) =>
        (Math.Pow(b, 1 - slope) - Math.Pow(a, 1 - slope)) / (1 - slope);

    private static double Sample(double a, double b, double slope, double sample) =>
        Math.Pow(Math.Pow(a, 1 - slope) + sample * (Math.Pow(b, 1 - slope) - Math.Pow(a, 1 - slope)), 1 / (1 - slope));

    private static double CompanionLuminosity(double mass) =>
        mass < .43 ? .23 * Math.Pow(mass, 2.3) : mass < 2 ? Math.Pow(mass, 4) : 1.5 * Math.Pow(mass, 3.5);

    private static StellarBirth Companion(StellarBirth primary, double mass)
    {
        double luminosity = CompanionLuminosity(mass);
        double radius = Math.Pow(mass, mass < 1 ? .8 : .65);
        return primary with
        {
            Properties = Properties(mass, radius, luminosity, Temperature(luminosity, radius)),
            LifetimeSeconds = 10 * mass / luminosity * GyrSeconds,
        };
    }

    public StellarState Evolve(StellarBirth birth)
    {
        var k = catalog.Evolution;
        if (birth.LifetimeSeconds is not double lifetime || lifetime <= 0)
            throw new ArgumentException("Evolution requires a positive birth lifetime.", nameof(birth));
        double initialMass = birth.Properties.MassKg / SolarMassKg;
        double mass = initialMass;
        double radius = birth.Properties.RadiusM / SolarRadiusM;
        double luminosity = birth.Properties.LuminosityW / SolarLuminosityW;
        double peakRadius = radius;
        double peakLuminosity = luminosity;
        string stage = "main sequence";
        string luminosityClass = "V";
        double relativeAge = birth.AgeSeconds / lifetime;
        if (relativeAge >= 1)
        {
            double fraction = Math.Clamp((relativeAge - 1) / k.GiantFraction, 0, 1);
            peakRadius = radius * k.GiantRadiusFactor;
            peakLuminosity = luminosity * k.GiantLuminosityFactor;
            luminosityClass = "";
            if (fraction < 1)
            {
                stage = "giant";
                luminosityClass = "III";
                peakRadius = radius *= 1 + (k.GiantRadiusFactor - 1) * fraction;
                peakLuminosity = luminosity *= 1 + (k.GiantLuminosityFactor - 1) * fraction;
                mass *= 1 - .15 * fraction;
            }
            else if (birth.Properties.MassKg < 8 * SolarMassKg)
            {
                stage = "white dwarf";
                mass = Math.Min(1.35, .109 * initialMass + .394);
                radius = .012 * Math.Pow(.6 / mass, 1.0 / 3);
                luminosity = k.WhiteDwarfCooling / Math.Pow(1 + Math.Max(0,
                    birth.AgeSeconds / GyrSeconds - lifetime / GyrSeconds * (1 + k.GiantFraction)), 1.4);
            }
            else if (birth.Properties.MassKg < 25 * SolarMassKg)
            {
                stage = "neutron star";
                (mass, radius, luminosity) = (1.4, 1.7e-5, 1e-5);
            }
            else
            {
                stage = "black hole";
                mass = initialMass * .25;
                (radius, luminosity) = (4.25e-6 * mass, 0);
            }
        }

        double temperature = luminosity > 0 ? Temperature(luminosity, radius) : 0;
        var properties = Properties(mass, radius, luminosity, temperature, luminosityClass, evolved: true);
        return new(birth, properties, stage, peakRadius * SolarRadiusM, peakLuminosity * SolarLuminosityW);
    }

    private static double Temperature(double luminosity, double radius) =>
        5772 * Math.Pow(luminosity / (radius * radius), .25);

    private static StellarProperties Properties(double mass, double radius, double luminosity, double temperature,
        string luminosityClass = "V", bool evolved = false) =>
        new(mass * SolarMassKg, radius * SolarRadiusM, luminosity * SolarLuminosityW, temperature,
            temperature == 0 ? default : Color(evolved ? Math.Max(1000, temperature) : temperature),
            Classify(temperature, luminosityClass));

    private static StellarClassification Classify(double temperature, string luminosityClass)
    {
        (string name, double low, double high) = temperature switch
        {
            >= 30000 => ("O", 30000, 50000),
            >= 10000 => ("B", 10000, 30000),
            >= 7500 => ("A", 7500, 10000),
            >= 6000 => ("F", 6000, 7500),
            >= 5200 => ("G", 5200, 6000),
            >= 3700 => ("K", 3700, 5200),
            _ => ("M", 0, 3700),
        };
        return new(name, (int)Math.Clamp(Math.Floor(10 * (high - temperature) / (high - low)), 0, 9), luminosityClass);
    }

    private static StellarRgb Color(double temperature)
    {
        double red = Band(temperature, [590, 620, 650, 680]);
        double green = Band(temperature, [490, 520, 550, 580]);
        double blue = Band(temperature, [420, 445, 470, 495]);
        double luminance = red * .2126 + green * .7152 + blue * .0722;
        return new(red / luminance, green / luminance, blue / luminance);
    }

    private static double Band(double temperature, ReadOnlySpan<int> wavelengths)
    {
        double sum = 0;
        double solar = 0;
        foreach (int nm in wavelengths)
        {
            double metres = nm * 1e-9;
            double scale = Math.Pow(metres, 5);
            sum += 1 / (scale * double.ExpM1(.01438776877 / (metres * temperature)));
            solar += 1 / (scale * double.ExpM1(.01438776877 / (metres * 5772)));
        }
        return sum / solar;
    }
}
