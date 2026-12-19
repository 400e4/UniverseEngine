using System.Collections.Immutable;
using Universe.Core;
using static Universe.Generation.DiskGenerator;
using static Universe.Generation.PlanetarySystemGenerator;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

internal sealed class PlanetSatelliteGenerator(RotationDefaults rotation, SatelliteDefaults satellites)
{
    private const double G = 6.6743e-11;
    private const double HourSeconds = 3600;
    private const uint MoonDomain = 0x4D4F4F4E; // MOON
    private const uint RingDomain = 0x52494E47; // RING

    public PlanetSecondaries Generate(PlanetState planet, FormationInputs host)
    {
        double seed = host.Seed * 1664525 + planet.Ordinal * 1013904223.0;
        uint rotationSeed = LegacyMulberry32V1.CoerceSeed(seed);
        double hostMass = host.MassKg / SolarMassKg;
        double ageGyr = host.StellarAgeSeconds / GyrSeconds ?? rotation.AgeGyr;
        double mass = planet.MassKg / EarthMassKg;
        double radius = planet.RadiusM / EarthRadiusM;
        double orbit = planet.OrbitM / AuMetres;
        var spin = Rotate(mass, radius, orbit, planet.GasFraction, hostMass, ageGyr, rotationSeed);
        var random = new LegacyMulberry32V1(rotationSeed ^ 0x58ab31);
        var moonsAndRing = GenerateSatellites(planet, seed, mass, radius, orbit, hostMass, ageGyr, ref random);
        return new(planet, unchecked((int)rotationSeed), spin, moonsAndRing);
    }

    private BodyRotation Rotate(double massEarth, double radiusEarth, double orbitAu, double gasFraction,
        double hostSolarMass, double ageGyr, uint seed)
    {
        var k = rotation;
        var random = new LegacyMulberry32V1(seed ^ 0x71b3a9);
        double gas = Clamp(gasFraction / .5);
        double mass = massEarth * EarthMassKg;
        double radius = radiusEarth * EarthRadiusM;
        double host = hostSolarMass * SolarMassKg;
        double orbit = orbitAu * AuMetres;
        double orbitalHours = Math.Tau * Math.Sqrt(Math.Pow(orbit, 3) / (G * (host + mass))) / HourSeconds;
        double z = Math.Sqrt(-2 * Math.Log(Math.Max(1e-12, random.NextDouble())))
            * Math.Cos(Math.Tau * random.NextDouble());
        double hours = Lerp(k.RockHours, k.GasHours, gas) * Math.Exp(z * Lerp(k.RockSigma, k.GasSigma, gas));
        double tilt = Math.Min(85, Math.Abs(z) * k.TiltDegrees * random.NextDouble());
        if (random.NextDouble() < k.ExtremeTiltChance)
            tilt = 45 + 45 * random.NextDouble();
        if (random.NextDouble() < Lerp(k.RetrogradeRock, k.RetrogradeGas, gas))
            tilt = 180 - tilt;

        double minimumHours = Math.Tau * Math.Sqrt(Math.Pow(radius, 3) / (G * mass)) / HourSeconds
            / k.BreakupSafetyFactor;
        hours = Math.Max(hours, minimumHours);
        double omega = Math.Tau / (hours * HourSeconds);
        double inertia = (.33 - .08 * gas) * mass * radius * radius;
        double torque = 1.5 * Lerp(k.RockK2Q, k.GasK2Q, gas) * G * host * host * Math.Pow(radius, 5)
            / Math.Pow(orbit, 6) * k.LockingEfficiency;
        double lockGyr = inertia * Math.Abs(omega - Math.Tau / (orbitalHours * HourSeconds))
            / Math.Max(1e-30, torque) / GyrSeconds;
        bool locked = lockGyr < ageGyr && orbitalHours >= minimumHours;
        if (locked)
        {
            hours = orbitalHours;
            tilt = 0;
        }
        omega = Math.Tau / (hours * HourSeconds);
        double q = Math.Pow(omega, 2) * Math.Pow(radius, 3) / (G * mass);
        double flattening = Math.Min(k.MaxFlattening, q * Lerp(k.RockResponse, k.GasResponse, gas));
        return new(hours * HourSeconds, orbitalHours * HourSeconds, tilt * (Math.PI / 180), q, flattening,
            locked, lockGyr * GyrSeconds, random.NextDouble() * Math.Tau, omega, inertia * omega);
    }

    private PlanetSatellites GenerateSatellites(PlanetState planet, double seed, double mass, double radius,
        double orbit, double host, double ageGyr, ref LegacyMulberry32V1 random)
    {
        var k = satellites;
        double gas = Clamp(planet.GasFraction / .25);
        double hill = orbit * 149597870.7 * Math.Cbrt(mass / (3 * host * 332946)) / (radius * 6371);
        double density = 5.51 * mass / Math.Pow(radius, 3);
        double ice = Clamp((180 - planet.TemperatureK) / 100);
        double materialDensity = 3.2 - 2.2 * ice;
        double roche = 2.44 * Math.Cbrt(density / materialDensity);
        double outer = hill * k.HillFraction;
        double ringOuter = 0;
        PlanetRing? ring = null;
        if (random.NextDouble() < Lerp(k.RingChanceRock, k.RingChanceGas, gas) && Math.Min(roche, outer) > 1.35)
        {
            double end = Math.Min(roche, outer) * (.86 + .14 * random.NextDouble());
            double start = 1.15 + (end - 1.15) * random.NextDouble() * .35;
            if (end > start + .08)
            {
                ringOuter = end;
                ring = new(StableId.FromSeed(planet.Id.Value, RingDomain, SecondarySystemGenerator.AlgorithmVersion, 0),
                    start * planet.RadiusM, end * planet.RadiusM, ice, .18 + .75 * random.NextDouble(),
                    random.NextDouble() * 1000, mass * k.RingMassFraction * EarthMassKg);
            }
        }

        var moons = ImmutableArray.CreateBuilder<PlanetMoon>();
        int preserved = 0, moved = 0, rejected = 0;
        double rejectedMass = 0;
        double budget = mass * Lerp(k.MoonBudgetRock, k.MoonBudgetGas, gas);
        double a = Math.Max(1.5, Math.Max(roche * 1.12, ringOuter * 1.2));
        if (random.NextDouble() < Lerp(k.MoonChanceRock, k.MoonChanceGas, gas))
        {
            int count = checked(1 + (int)Math.Floor(random.NextDouble()
                * Math.Max(1, Math.Floor(2 + (k.MaxMoons - 2) * gas))));
            double previousMass = 0, previousOrbit = 0;
            for (int j = 0; j < count; j++)
            {
                a *= 1.08 + random.NextDouble() * .3;
                if (a > outer)
                    break;
                double moonMass = budget * (.12 + .65 * random.NextDouble());
                double moonRadius = Math.Cbrt(moonMass * 5.51 / materialDensity);
                double original = a;
                double h = j > 0 ? 4.000001 * Math.Cbrt((previousMass + moonMass) / (3 * mass)) / 2 : 0;
                double spacing = h < 1 ? previousOrbit * (1 + h) / (1 - h) : double.PositiveInfinity;
                a = Math.Max(Math.Max(a, 1 + moonRadius / radius),
                    Math.Max(ring is null ? 0 : ringOuter + moonRadius / radius, spacing));
                if (a > outer)
                {
                    rejected++;
                    rejectedMass += moonMass;
                    break;
                }
                budget -= moonMass;
                if (a > original)
                    moved++;
                else
                    preserved++;

                double moonOrbit = a * radius * EarthRadiusM;
                double hours = Math.Tau * Math.Sqrt(Math.Pow(moonOrbit, 3) / (G * mass * EarthMassKg)) / HourSeconds;
                uint moonSeed = LegacyMulberry32V1.CoerceSeed(seed + j * 7919.0) ^ 0x765abc;
                // The archive overrides these fields only. The other spin diagnostics describe the original draw.
                var spin = Rotate(moonMass, moonRadius, orbit, 0, host, ageGyr, moonSeed) with
                {
                    PeriodSeconds = hours * HourSeconds,
                    AngularVelocityRadiansPerSecond = Math.Tau / (hours * HourSeconds),
                    Locked = true,
                    AxialTiltRadians = 0,
                    Flattening = 0,
                };
                moons.Add(new(StableId.FromSeed(planet.Id.Value, MoonDomain, SecondarySystemGenerator.AlgorithmVersion, (ulong)j),
                    j, unchecked((int)moonSeed), moonMass * EarthMassKg, moonRadius * EarthRadiusM, 0, ice * .65,
                    ice > .5 ? PlanetComposition.VolatileRich : PlanetComposition.RockDominated,
                    planet.OrbitM, planet.Precursor.FormationOrbitM, planet.TemperatureK, moonOrbit, hours * HourSeconds, spin));
                previousMass = moonMass;
                previousOrbit = a;
                a *= k.Spacing;
            }
        }
        return new(hill * planet.RadiusM, roche * planet.RadiusM, outer * planet.RadiusM, ring,
            moons.ToImmutable(), new(preserved, moved, rejected, rejectedMass * EarthMassKg), budget * EarthMassKg);
    }

    private static double Clamp(double x) => Math.Clamp(x, 0, 1);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
