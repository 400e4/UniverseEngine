using System.Text;
using Universe.Core;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

/// <summary>Adapts N1's source-matched diagnostic orbit nodes for propagation without altering generated state.</summary>
public static class OrbitalPropagationModel
{
    public const int AdapterVersion = 1;
    private const uint BodyDomain = 0x4F524254; // ORBT

    public static OrbitHierarchy Build(SecondarySystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        var nodes = OrbitalStability.BuildNodes(system);
        double seed = system.Intrinsic.Stellar.Formation.Seed;
        ulong seedKey = LegacyMulberry32V1.CoerceSeed(seed);
        var ids = nodes.ToDictionary(x => x.Id, x => StableId.FromSeed(seedKey, BodyDomain, AdapterVersion, HashKey(x.Id)), StringComparer.Ordinal);
        var bodies = new List<OrbitBodyDefinition>(nodes.Length);
        foreach (var node in nodes)
        {
            KeplerianElements? orbit = node.Orbit is { } o
                ? new(o.SemiMajorAxisM, o.Eccentricity, o.GravitationalParameter,
                    o.InclinationRadians, o.AscendingNodeRadians, o.PeriapsisRadians, o.MeanAnomalyRadians)
                : null;
            SpinModel? spin = GetSpin(node.Id, node.Orbit, system);
            bodies.Add(new(ids[node.Id], node.Id, node.ParentId is null ? null : ids[node.ParentId],
                node.MassSolar * SolarMassKg, orbit, node.Factor, spin));
        }
        return new(bodies);
    }

    private static SpinModel? GetSpin(string key, OrbitalElements? orbit, SecondarySystem system)
    {
        BodyRotation? rotation = null;
        if (key.Length > 1 && key[0] == 'P' && int.TryParse(key.AsSpan(1), out int hostPlanetIndex)
            && hostPlanetIndex > 0 && hostPlanetIndex <= system.Intrinsic.Planets.Length)
        {
            var planet = system.Intrinsic.Planets[hostPlanetIndex - 1];
            rotation = system.Planets.Single(x => x.Planet.Ordinal == planet.Ordinal).Rotation;
        }
        else if (key.Contains(".L", StringComparison.Ordinal))
        {
            int separator = key.IndexOf(".L", StringComparison.Ordinal);
            if (int.TryParse(key.AsSpan(separator + 2), out int moonIndex))
            {
                int planetIndex = int.Parse(key.AsSpan(1, separator - 1));
                var planet = system.Intrinsic.Planets[planetIndex - 1];
                var secondaries = system.Planets.Single(x => x.Planet.Ordinal == planet.Ordinal);
                rotation = secondaries.Satellites.Moons.Single(x => x.Ordinal + 1 == moonIndex).Rotation;
            }
        }
        if (rotation is null || orbit is null) return null;

        var r = rotation.Value;
        Rotation3d plane = Rotation3d.FromAxisAngle(new(0, 0, 1), orbit.AscendingNodeRadians)
            .Compose(Rotation3d.FromAxisAngle(new(1, 0, 0), orbit.InclinationRadians));
        if (r.Locked)
        {
            double meanMotion = Math.Sqrt(orbit.GravitationalParameter / orbit.SemiMajorAxisM
                / orbit.SemiMajorAxisM / orbit.SemiMajorAxisM);
            return new(plane.Compose(Rotation3d.FromAxisAngle(new(0, 0, 1), orbit.PeriapsisRadians)),
                new(0, 0, 1), meanMotion, orbit.MeanAnomalyRadians + Math.PI);
        }
        return new(plane.Compose(Rotation3d.FromAxisAngle(new(0, 1, 0), r.AxialTiltRadians)),
            new(0, 0, 1), r.AngularVelocityRadiansPerSecond, r.PhaseRadians);
    }

    private static ulong HashKey(string key)
    {
        ulong hash = 14695981039346656037;
        foreach (byte b in Encoding.UTF8.GetBytes(key)) hash = (hash ^ b) * 1099511628211;
        return hash;
    }
}
