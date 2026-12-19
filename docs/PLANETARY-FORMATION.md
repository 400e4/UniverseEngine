# N1.2b planetary formation

Load [formation.v1.json](../assets/config/formation.v1.json) with
`FormationCatalog.Load`. Construct `PlanetaryFormationGenerator` with the
formation and disk catalogs. Call `Generate(StellarSystem)` to run from a
stellar system or `Generate(DiskFormationState, StellarBirth)` to continue an
existing disk checkpoint with its corresponding birth host. Supply the disk
catalog that produced the checkpoint.

The result contains the starting disk and birth host, ordered precursors and
remaining zone pools, critical events, Hill encounters, gas escape by ordinal,
budgets and the RNG continuation. Masses, semimajor axes and times are exposed
in kilograms, metres and seconds. The simulation uses Earth masses, AU, Myr,
solar masses and solar luminosities. The precursor ordinal is the source zone
ordinal. Native stable IDs use the JS-coerced seed, the `PLNT` domain
(`0x504C4E54`), algorithm version 1 and that ordinal. Identity construction
uses no RNG draws.

## Archive behavior

- Nucleation visits every zone in order. A hit draws the core seed fraction
  and birth time. After all seeds, isolation consumes one draw per embryo
  using its depleted source pool. Claims use fixed source zone ordinals.
- Each of the 64 steps grows cores in zone and claim order, computes envelope
  requests in embryo order, then fills those requests and decays residual gas
  in zone order. The ice mass grows from the existing zone ice flags. The
  critical event is a diagnostic threshold. Envelope growth is possible below
  it. The archive applies migration once after the growth loop and the minimum
  core filter, and clamps migrated orbits to the clipped inner edge.
- The initial orbit sort is stable. An encounter can pull prior survivors off
  the end of the array. A merger keeps the current candidate's ordinal, birth,
  isolation and critical state, while it combines masses and weights the two
  orbits by total mass. An ejection between exactly equal masses keeps the
  current candidate. Escape uses birth luminosity and automatic birth activity.
- The archive counts ejected core and envelope and subsequent gas escape.
  The minimum core filter and pool gas decay have their own budget entries.
  Gross accretion counts retained mass plus previously accreted material
  removed by the filter, ejection or escape. Unallocated mass represents
  raw inventory outside the initial pools, including the raw inventory of
  a clipped-empty disk. This bookkeeping applies to the formation pools.
- A clipped-empty disk returns with no further draws. A zero-mass disk with
  valid bounds still visits every zone and runs the growth steps.

## Verification

```sh
node reference/web/extract-fixtures.mjs --formation-probes assets/config/formation.v1.json reference/web/formation-probes.v1.json
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore --logger "console;verbosity=detailed"
```

The [formation probes](../reference/web/formation-probes.v1.json) capture
post-nucleation, post-isolation, steps 1, 32 and 64, post-migration and the final
ordered state. Precursor rows store ordinal, current and formation AU, core,
ice and envelope mass, birth Myr, isolation mass, critical Myr and the last
envelope request target. An absent critical time is null. Zone rows hold
ordinal, AU, weight, ice flag and remaining solid and gas mass. Encounter rows
hold kind, incoming, neighbor and surviving ordinal, followed by solid and
gas lost. Escape rows hold ordinal and gas lost. The probe buffers RNG
lookahead and returns it on the next generator draw.

The five canonical inputs cover manual and automatic formation, including
S/P hosts. Synthetic inputs exercise clipped-empty and bounded zero-mass
disks, strong envelope growth and Hill encounters, the minimum-core filter,
and tied orbits at the migration floor. The tests compare discrete fields
and RNG lookahead exactly. Numeric comparisons use source units and
`1e-12 * max(1, abs(expected))`. This suite samples default-catalog behavior.
It has no dedicated equal-mass ejection fixture or custom-catalog seed sweep.
