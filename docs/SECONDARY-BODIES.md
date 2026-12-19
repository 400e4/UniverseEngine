# N1.3 rotation and secondary bodies

Load [secondary-bodies.v1.json](../assets/config/secondary-bodies.v1.json) with
`SecondaryBodyCatalog.Load`. Construct `SecondarySystemGenerator` with that
catalog and the existing [PlanetarySystemGenerator](PLANETARY-SYSTEMS.md).
`Generate(input, bounds)` runs the complete pipeline. `Complete(intrinsic)`
accepts an existing snapshot and preserves it on `SecondarySystem.Intrinsic`.

| Result | Units and meaning |
| --- | --- |
| `BirthPlanets`, `Planets` | Ordered secondary projections wrapping the birth and current intrinsic planet states. Moons and rings use stable IDs derived from the planet ID and source ordinal. |
| `BodyRotation` | Period, stellar orbital period and locking time in seconds. Tilt and phase are radians, angular velocity is rad/s, and angular momentum is kg·m²/s. Flattening and the rotation parameter are dimensionless. Retrograde is derived from the final tilt. |
| `PlanetSatellites` | Hill, Roche and outer limits in metres. Ring distances and moon orbital distances are planet-centred metres. Masses and budgets are kilograms. Moon temperature is kelvin. Ring opacity and ice fractions are dimensionless. |
| `MinorBodyPopulation` | Ordered belt, outer and comet regions with host ID, host mass in kilograms and budget in kilograms. Each region stores at most 24 bins, AU converted to metres, density in kg/m³, mass allocation and residual in kilograms. |
| `Materialize(kind, index)` | Returns one immutable indexed body. Radius and semimajor axis are metres, rotation is seconds, orbital angles are radians and the gravitational parameter is m³/s². Eccentricity, axis ratios and ice fraction are dimensionless. |

Rotation and satellites use separate legacy Mulberry32 streams for each planet.
The seed expression multiplies the raw system seed before applying JS 32-bit
coercion. Moon rotation derives its own seed from the source moon ordinal. The
formation RNG continuation is untouched. Main-sequence singles keep their birth
rotation and satellites. Evolved single-star survivors recompute them using the
current host mass. Multiple systems follow their existing intrinsic survival
rules. For synchronized moons the archive overwrites period, angular speed,
locking flag, tilt and flattening. The other rotation diagnostics retain their
original calculation.

The minor-body budget uses leftover solids after accounting for current planet
cores and formation ejections. Evolved multiples with unresolved evolution and
neutron-star or black-hole systems have zero minor-body budget. The raw bounds
in `PlanetarySystem.SourceBounds` are used for this stage. The disk checkpoint
keeps its own clipped formation bounds. Minor body placement uses the archive's
host labels `A`, `root` and `AB`.

`MinorRegion.Count` counts ordinary bodies. An optional dwarf is at index
`Count`, and `TotalCount` includes it. Indices start at zero. Counts and bin
offsets are stored as 64-bit integers, with values checked against the
archive's exact integer range during construction. Out-of-range indices
throw `ArgumentOutOfRangeException`. The signed source region seed is
reinterpreted as unsigned, mixed, and XORed with the full index before the
first SplitMix64 draw. The source identity `seed:region:index` is represented
by the three fields of `MinorBodyIdentity` alongside the native stable ID.
A lookup searches the bounded region and bin tables and draws only the
requested body.

The catalog uses the archive's units and defaults. The archive's radius
bins use fixed edges at 100, 1,000, 10,000 and 100,000 m. The private
`minRadius` and `maxRadius` settings and rotation's display-only
`previewHoursPerSecond` are retained for reference.

## Verification

```sh
node reference/web/extract-fixtures.mjs --secondary-probes assets/config/secondary-bodies.v1.json reference/web/secondary-probes.v1.json
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore --logger "console;verbosity=detailed"
```

The five unchanged canonical fixtures compare satellite and minor-body states,
counts, order, seeds and identities. The additional probes use the archived
formulas for birth/current rotation, rare placement branches, empty systems,
and wide unsigned and fractional seed and index cases. The small synthetic bin
reaches the highest safe index, including a dwarf there. Continuous comparisons
use `1e-12 * max(1, abs(expected))` in source units. Region residuals use the
region mass as an additional scale because the archive subtracts two large
masses to compute the residual. The suite also exercises independent streams,
bin accounting, index bounds, overflow and allocation.

This stage supplies initial orbital elements for the indexed bodies. Time
propagation, long-term stability, spatial queries, residency and renderer
integration remain downstream. The probes sample behavior and make no
population-wide statistical claims.
