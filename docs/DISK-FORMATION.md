# N1.2a disk formation

Load `assets/config/disk.v1.json` with `DiskCatalog.Load` and pass the catalog to
`DiskGenerator`. `Generate(StellarSystem)` takes the nominal inputs and birth host
from N1.1, applies the S/P bounds, and returns the checkpoint immediately before
embryo nucleation. The archive labels the disk lifetime input “Vida Myr” and
uses it directly as the duration of the formation steps. The SI boundary
converts Myr to seconds, AU to metres, solar luminosities to watts and Earth
masses to kilograms. The legacy ratio of 332946 Earth masses per solar mass
remains part of the disk formula.

`RawTotalKg`, `RawSolidKg` and `RawGasKg` record the disk inventory before clipping.
`SolidKg` and `GasKg` preserve the archive's reported budgets, which are zero for
an empty clipped disk. For a populated disk, the zone pools use the solid and gas
efficiency fractions of those budgets. The remainder is unallocated.

The result carries the value-type legacy RNG at the exact checkpoint. Copy
`Continuation` into a local variable to advance it. The default populated disk
consumes 44 draws, and a clipped empty disk consumes eight. Absent system
scatter on the empty path is represented by null.

The Node probe instruments the original empty return and the boundary just
before embryo nucleation. It captures the five N1.0 inputs and a synthetic
manual disk with clipped bounds of 36–40 AU. The probe reads one additional RNG
sample for comparison without consuming the native continuation.
Zone ordinals, ice flags, counts and the next RNG sample compare exactly.
Continuous values compare in source units at
`1e-12 * max(1, abs(expected))`.

```sh
node reference/web/extract-fixtures.mjs --disk-probes assets/config/disk.v1.json reference/web/disk-probes.v1.json
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore --logger "console;verbosity=detailed"
```
