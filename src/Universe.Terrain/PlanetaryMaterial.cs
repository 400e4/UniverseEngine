using Universe.Core;

namespace Universe.Terrain;

/// <summary>Versioned appearance only; abundance-like terms are explicitly heuristic proxies.</summary>
public sealed record PlanetaryMaterialDescriptor(int Version, SurfaceDescriptor Surface)
{
    public const int CurrentVersion = 1;
    public static PlanetaryMaterialDescriptor FromSurface(SurfaceDescriptor surface) => new(CurrentVersion,
        surface ?? throw new ArgumentNullException(nameof(surface)));
}

/// <summary>Linear albedo and bounded surface response. Weights are ordered rock, iron proxy, basalt, sediment, regolith, ice.</summary>
public readonly record struct PlanetaryMaterialSample(double AlbedoR, double AlbedoG, double AlbedoB,
    double Roughness, double Rock, double IronProxy, double Basalt, double Sediment, double Regolith, double Ice,
    int Version);

/// <summary>Deterministic body-fixed material appearance. No measured mineral abundances are implied.</summary>
public static class PlanetaryMaterial
{
    public static PlanetaryMaterialSample Query(PlanetaryMaterialDescriptor descriptor, SurfaceSample field,
        Vector3d bodyFixedDirection)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Version != PlanetaryMaterialDescriptor.CurrentVersion)
            throw new NotSupportedException($"Unsupported material version {descriptor.Version}.");
        if (descriptor.Surface.IsGasBody) throw new NotSupportedException("Gas bodies use their separate representation.");
        if (!double.IsFinite(bodyFixedDirection.X) || !double.IsFinite(bodyFixedDirection.Y) || !double.IsFinite(bodyFixedDirection.Z))
            throw new ArgumentOutOfRangeException(nameof(bodyFixedDirection));
        var d = descriptor.Surface;
        // Composition and geological inputs remain proxies because generated bodies do not carry mineral assays.
        double frost = Math.Clamp(d.IceFraction * Math.Clamp((205 - field.TemperatureK) / 100, 0, 1), 0, 1);
        double wet = Math.Clamp(d.Water * (1 - field.OceanMask) * Math.Clamp((field.TemperatureK - 245) / 85, 0, 1), 0, 1);
        double volcanic = Math.Clamp(d.Volcanic * (0.35 + 0.65 * field.Ridge), 0, 1);
        double sediment = Math.Clamp(wet * (0.25 + 0.75 * d.Erosion) * (1 - volcanic), 0, 1);
        double iron = Math.Clamp((0.10 + 0.48 * d.Geo + 0.12 * d.Volcanic) * (1 - 0.35 * d.IceFraction), 0, 1);
        double regolith = Math.Clamp((0.25 + 0.5 * d.Age + 0.25 * (1 - d.Geo)) * (1 - sediment), 0, 1);
        double[] weights = [1 - Math.Max(frost, sediment), iron, volcanic, sediment, regolith, frost];
        double sum = weights.Sum();
        for (int i = 0; i < weights.Length; i++) weights[i] /= sum;

        double directionLength = Math.Sqrt(bodyFixedDirection.X * bodyFixedDirection.X + bodyFixedDirection.Y * bodyFixedDirection.Y + bodyFixedDirection.Z * bodyFixedDirection.Z);
        if (!double.IsFinite(directionLength) || directionLength <= 1e-15) throw new ArgumentOutOfRangeException(nameof(bodyFixedDirection));
        double qx = bodyFixedDirection.X / directionLength, qy = bodyFixedDirection.Y / directionLength, qz = bodyFixedDirection.Z / directionLength;
        // Low amplitude, direction-anchored detail; independent of view, LOD and lighting.
        double detail = Math.Sin(qx * 71 + qy * 37 + qz * 53 + (d.Seed % 100000) * .017) * .035;
        double r = .24 * weights[0] + .29 * weights[1] + .31 * weights[2] + .42 * weights[3] + .34 * weights[4] + .72 * weights[5];
        double g = .20 * weights[0] + .25 * weights[1] + .16 * weights[2] + .31 * weights[3] + .25 * weights[4] + .78 * weights[5];
        double b = .17 * weights[0] + .20 * weights[1] + .12 * weights[2] + .18 * weights[3] + .19 * weights[4] + .86 * weights[5];
        r = Math.Clamp(r + detail, 0, 1); g = Math.Clamp(g + detail, 0, 1); b = Math.Clamp(b + detail, 0, 1);
        double roughness = Math.Clamp(.86 - .32 * weights[5] - .2 * weights[3] - .14 * weights[2] + .08 * weights[4], .18, .98);
        return new(r, g, b, roughness, weights[0], weights[1], weights[2], weights[3], weights[4], weights[5], descriptor.Version);
    }
}
