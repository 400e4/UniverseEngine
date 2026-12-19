# N1.2c intrinsic planetary systems

Load the [stellar](../assets/config/stellar.v1.json), [disk](../assets/config/disk.v1.json),
[formation](../assets/config/formation.v1.json) and [planet](../assets/config/planet.v1.json)
catalogs with their respective `Load(Stream)` methods. Construct
`PlanetarySystemGenerator` with the four catalogs and call
`Generate(StellarGenerationInput)`. An optional `DiskBounds` clips a single
host's disk. In a multiple system, the generated S/P bounds take precedence.

`PlanetarySystem.Stellar` exposes the formation host, current host, and ordered
stellar components. `Formation` retains the N1.2a disk and N1.2b precursors,
mass budgets, loss counters, and RNG continuation. The planet projection and
stellar evolution consume no draws from the formation stream.

| Result | Units and meaning |
| --- | --- |
| `BirthPlanets` | Ordered post-formation planets, including those later removed. Their orbit is the post-migration, post-encounter semimajor axis. |
| `Planets` | Ordered current survivors with the same stable keys and zone ordinals as their birth entries. Masses are in kilograms, radii and semimajor axes are in metres, and temperatures are in kelvin. Gas and ice fractions use total planet mass. |
| `PlanetState.Precursor` | Preserves the formation orbit, component masses, isolation mass, last envelope target, birth time and optional critical time. Times are in seconds. A critical time also indicates the source's `runaway` flag. |
| `BirthOrbitM`, `BirthTemperatureK` | Source optional fields on current planets from automatic single-star systems, including the main sequence. The birth checkpoint is available separately for every system. |
| `HostLuminosityW`, `SnowLineM`, `FormationSnowLineM` | Current system light in watts and snow line in metres. The extra formation snow line appears on automatic single-star systems. The disk checkpoint always retains its original snow line. |
| `History` | Optional evolution stage and ordered losses keyed by stable ID and zone ordinal. A history with zero losses is meaningful. Formation ejections and escape remain on the formation checkpoint. |

The projection uses the archived density mixture in g/cm³, masses in Earth
masses, orbits in AU, luminosity in solar units, and the archived Earth radius
of 6,371,000 m. The planet catalog holds the material densities and classification
thresholds. The disk thermal catalog supplies the birth temperature scale and
manual luminosity exponent. The archived evolution expression uses its own
fixed 278 K coefficient.

Manual systems preserve the birth planets. On the clipped-empty manual return,
the archive reports the sampled population star as the current host and keeps
the manual disk luminosity as the system light. Automatic single-star evolution
tests engulfment against peak stellar radius before checking remnant destruction.
It scales surviving orbits by birth mass divided by current mass, then
recomputes temperature, thermal regime and the snow line. Multiple systems
retain the birth orbits and snow line while updating the host light. Any evolved
component causes removal of every birth planet in order.

The next intrinsic checkpoint consumers are rotation and satellites. Ring,
minor-body, orbital propagation, atmosphere, appearance, and terrain fields
are deferred as well. In the archive the rotation and satellite calls use
their own streams and neither changes the intrinsic fields compared here.

## Verification

```sh
node reference/web/extract-fixtures.mjs --planet-probes assets/config/planet.v1.json reference/web/planet-probes.v1.json
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore --logger "console;verbosity=detailed"
```

The five canonical cases compare current intrinsic fields against the unchanged
N1.0 fixtures and birth fields against the archived birth checkpoint. The
stellar, disk and formation suites verify the earlier checkpoints used by the
integrated result. Additional seeds cover giant expansion, evolved multiples,
clipped disks and both compact-remnant destruction paths. Labeled synthetic
probes cover exact classification boundaries, a zero-mass disk, remnant
survival, engulfment precedence and thermal overrides. Continuous quantities
use the source-unit tolerance `1e-12 * max(1, abs(expected))`. Discrete fields,
optional-field presence, order and RNG continuation compare exactly.
This corpus samples generation behavior. Population statistics and long-term
orbital stability are outside its coverage.
