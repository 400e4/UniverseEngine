# N1.1 stellar generation

Load the versioned catalog from `assets/config/stellar.v1.json` with
`StellarCatalog.Load` and pass it to `StellarGenerator`. The catalog contains the
archived stellar, population, evolution and multiple-system defaults and the two
manual projection constants. Catalog values retain their web units. The public
generation input and result use kilograms, metres, watts, kelvin and seconds.
Metallicity is in dex and disk fraction is expressed as a percentage.
`StellarUnits` defines the conversions. Compare evolution mass boundaries
directly in kilograms to preserve the exact 8 and 25 solar mass branch points.

`FormationHost` and `Formation` expose properties before formation scatter.
For P systems, birth host mass and luminosity sum the first two components.
The current P host sums mass and luminosity-weights RGB while its luminosity
field retains the primary's luminosity. Use `TotalHostLuminosityW` for the
aggregate light. Raw bounds live on the multiple system, with positive infinity
for the unbounded upper limit. The ordered component states retain their births,
which also supply formation radii and luminosities. Manual mode exposes a birth
projection with no evolved stage or lifetime.

The generator uses the versioned legacy 32-bit stream and .NET 10
`double.ExpM1` for the Planck calculation. The tests compare continuous fields
in source units with a tolerance of `1e-12 * max(1, abs(expected))` and compare
stages, classifications, counts, order, modes and bounds sentinels exactly.
The existing five N1.0 fixtures remain the canonical system baseline. Additional
probes cover RNG draws, the seed-34 triple and synthetic giant, neutron-star and
black-hole evolution. The synthetic ages and lifetimes exercise specific branches.

```sh
node reference/web/extract-fixtures.mjs --stellar-probes assets/config/stellar.v1.json reference/web/stellar-probes.v1.json
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore --logger "console;verbosity=detailed"
```
