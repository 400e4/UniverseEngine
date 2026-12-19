# G4.5.2 generation parity

## Source map

The archive SHA-256 pins the model and its embedded default catalog. G4.5.2 is
the artifact version. G3.17 and G3.18.2 are the embedded orbital and minor-body
export versions. The generator itself has no independent version field.

| Stage | Source and dependencies | Inputs and outputs |
| --- | --- | --- |
| N1.1 Stars and multiples | `inputs`, `generate`, `populationStar`, `companion`, `stellarState`, `stellarClassification`, `stellarRGB`, `evolveStar` (lines 2–4, 47–60). Catalog sections `population`, `stellar`, `multiple`, `evolution`. | Seed, mode and manual mass/metallicity/disk/lifetime. Auto samples the population and derives disk inputs. Emits birth and evolved stellar properties and ordered companions, S/P mode, separation, eccentricity and disk bounds. |
| N1.2 Planets | `generateBirth`, `evolveSystem` (lines 5–39, 58). Catalog `disk`, `formation`, `thermal`, `materials`, `classification`. | Default 32 radial zones and 64 growth steps. Embryos accrete core and envelope, migrate, sort by semimajor axis, then merge/eject and lose gas. Output includes zone ordinals, mass, gas and ice fractions, temperature, formation orbit and loss history. Evolution filters engulfed or destroyed planets. `resolve` (line 72) is a downstream appearance and atmosphere projection. |
| N1.3 Moons, rings and minors | `rotationState`, `satelliteState` (61–62), `MinorBodies.build/materialize` (319–332). Catalog `rotation`, `satellites`, and private minor-body config. | Planet and host properties yield spin, Hill/Roche limits, moons in accepted order and an optional ring. Minor bodies use leftover solids, ordered belt/outer/comet regions, mass bins and indexed identities. Each fixture records region summaries and the first and last identity. |
| N1.4 Orbits and stability diagnostics | Binary bounds in `generate`; formation mutual-Hill encounters in `generateBirth`; satellite placement in `satelliteState`; `Orbital.build/elements`; and G3.19.2 `Stability.audit` (304-311, 342-353). | S/P bounds clip formation. Orbital nodes carry parent IDs, masses and seeded elements in SI and radians. The auditor reports overlaps, mutual-Hill limits, compact warnings, period-ratio resonances, moon and ring limits, and binary bounds. Findings are diagnostic only and never remove or alter bodies. Five canonical outputs are captured in `stability-probes.v1.json`; empty/single-body cases and source boundary comparison are checked separately. No long-term propagation is implied. |
| N1.5 End-to-end validation | All prior generation stages, `Orbital.build`, `MinorBodies.build/materialize`, and `Stability.audit`. | Compare canonical serialized input and source-stage outputs against the native pipeline. Exact discrete fields; source-unit floating tolerance `1e-12 * max(1, abs(expected))`, with region-budget scaling for subtractive residuals. Run 10,000 native seeds and an opt-in 100-seed JS/native corpus with parameter sweeps, rare cases, deterministic replay, invariant summaries and a bounded CI smoke. This establishes source parity and code-level invariants, not independent physical truth. |

## Parity contract

Compare IDs and parents, seed and zone ordinals, ordered membership, counts,
classes, S/P modes and loss reasons exactly. The JSON preserves source array
order and sorts object keys. A missing source property is omitted and the
unbounded upper orbital limit is encoded as the string `Infinity`. The schema
records the legacy units. Convert explicitly at the native boundary.

For floating values, the browser probe uses
`abs(actual - expected) <= max(1e-12, 1e-12 * abs(expected))` in source units.
For minor-body residuals, use the region mass as an additional scale because
the residual subtracts two large masses.
This is a numerical extraction check. Native comparisons should set tolerances
per field and unit before accepting results. Population distributions require a
separate defined seed corpus and statistical criteria.

The primary generator uses a Mulberry32-style closure with signed 32-bit seed
coercion, wrapping addition, logical shifts and `Math.imul`. Samples use the
full unsigned 32-bit result divided by 2^32. Population, multiples and orbital
elements XOR the seed with their own constants. Formation starts from the
original seed. Rotation and satellites derive streams from seed and zone
ordinal, and minor region generation uses `seed ^ 0x183ba`. Minor identity
materialization uses a SplitMix64-style stream initialized from the mixed
unsigned region seed XOR the full index. Native SplitMix64 v1 starts directly
from a 64-bit seed and emits doubles from 53 high bits. Preserve web behavior
with an explicit versioned legacy mode retaining JS seed coercion, stream
derivation and draw order. Compare native IDs through explicit ordinal mappings.

## Reproduction and coverage

Run from the repository root with Node.js 20.

```sh
node reference/web/extract-fixtures.mjs first.json
node reference/web/extract-fixtures.mjs second.json
git diff --no-index first.json second.json
git diff --no-index first.json reference/web/generation-fixtures.v1.json
```

The harness checks the archive digest and evaluates three unchanged source
slices with Node's VM. The slices contain the embedded catalog and generation
functions, `Orbital`, and `MinorBodies`. Browser UI initialization is outside
these slices. The browser probe appends only capture code to a temporary copy,
then runs the entire original script in Edge. Use `--browser-probe probe.html`
to write the temporary copy, capture it with Edge
`--headless --enable-unsafe-swiftshader --use-angle=swiftshader --dump-dom`,
and pass the dumped UTF-8 HTML to `--compare-browser browser.html`.

The five cases cover manual seed 42 and auto seeds 1, 14, 31 and 42. They include
main-sequence stars, a white dwarf, S/P multiples, rocky and envelope-bearing
worlds, moons, a ring and minor-body populations. The small set does not
exercise every remnant, triple systems, custom catalog edits, atmosphere
resolution, or population statistics.

The [N1.2b formation probes](../../docs/PLANETARY-FORMATION.md) instrument
`generateBirth` between the end of disk allocation and the planet projection.
They pin the intermediate growth state, ordering, loss bookkeeping and
RNG continuation against the same archive.

The [N1.2c intrinsic system probes](../../docs/PLANETARY-SYSTEMS.md) capture birth
planets before stellar evolution and additional evolved systems. The probe
labels synthetic configuration overrides and injects synthetic precursors only
for the classification boundaries. The archive evaluates the projection and
evolution formulas in every probe.

The [N1.3 secondary probes](../../docs/SECONDARY-BODIES.md) capture archived
satellite branches and mass bins alongside the canonical fixtures. They also
materialize indices above 32 bits and include a labeled synthetic region
that reaches the archive's exact integer limit.

Regenerate the G3.19.2 stability reports from the exact archived source with
`node reference/web/extract-fixtures.mjs --stability-probes reference/web/stability-probes.v1.json`.
These reports supplement rather than replace the five complete generation
fixtures.
