using System.Collections.Immutable;

namespace Universe.Generation;

public sealed class SecondarySystemGenerator(PlanetarySystemGenerator planetaryGenerator, SecondaryBodyCatalog catalog)
{
    public const int AlgorithmVersion = 1;
    private readonly PlanetSatelliteGenerator _satellites = new(catalog.Rotation, catalog.Satellites);

    public SecondarySystem Generate(StellarGenerationInput input, DiskBounds? bounds = null) =>
        Complete(planetaryGenerator.Generate(input, bounds));

    /// <summary>Projects secondaries from an existing intrinsic checkpoint.</summary>
    public SecondarySystem Complete(PlanetarySystem system)
    {
        var host = system.Formation.Disk.ScatteredInputs;
        var birth = system.BirthPlanets.Select(p => _satellites.Generate(p, host)).ToImmutableArray();
        var byOrdinal = birth.ToDictionary(p => p.Planet.Ordinal);
        bool recompute = system.Stellar.Multiple is null
            && system.Stellar.Primary.Stage is not (null or "main sequence");
        var currentHost = host with { MassKg = system.Stellar.CurrentHost.MassKg };
        var current = system.Planets.Select(p => recompute
            ? _satellites.Generate(p, currentHost)
            : byOrdinal[p.Ordinal] with { Planet = p }).ToImmutableArray();
        return new(system, birth, current, MinorBodyGenerator.Build(system, catalog.MinorBodies));
    }
}
