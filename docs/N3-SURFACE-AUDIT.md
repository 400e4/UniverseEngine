# N3.0 G4.5.2 surface generation audit

## Scope and provenance

This is a source audit of the byte-for-byte archived `reference/web/G4.5.2.html`, SHA-256 `ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba`. It documents what the archive implements. It does not define a native port or infer behavior from screenshots. The extraction harness pins two exact source slices and records their SHA-256 values with every fixture in [`surface-fixtures.v1.json`](../reference/web/surface-fixtures.v1.json).

The terrain/surface code found in the archive is procedural shading and scalar field evaluation on a sphere. There is no heightfield tile set, terrain mesh generation, terrain residency, editable terrain, cave representation, or surface collision API in the archive. A sphere's visible normal is perturbed from nearby scalar field samples. The renderer's sphere and orbital/body geometry are separate from this surface field.

## Source map and execution order

Line numbers refer to the pinned HTML; exact function anchors are more stable than line numbers if a future archive is introduced.

| Order | Location | Behavior and inputs |
| --- | --- | --- |
| 1 | Lines 65–73: `cfg.atmosphere`, `cfg.geography`, `cfg.regional`, `cfg.liquid`, `atmosphereState`, `liquidState`, `resolve` | Projects body mass, radius, gravity proxy, ice, temperature, spin, seed and generated appearance state into per-body visual/climate uniforms. Geography values are fractions of radius: continent relief `.034`, mountain relief `.012`, valley depth `.004`, shelf width `.0025`; coast roughness `.19`. |
| 2 | Lines 75–82: `FixedKernel`, `fixedGLSL` | Shared integer hash, quantized smooth value noise and five-octave FBM reference implementation, plus a GLSL kernel for its GPU check. |
| 3 | Lines 85–97: `FieldCPU` | CPU reference: float32-rounded operations, canonical input quantization, deterministic site table, drainage, 48 impact contributions, and `query(q, seed, visual, season)`. Returns intermediate trace values, relative height, regional temperature and ocean mask. `rockField` is a separate cratered rocky-only helper. |
| 4 | Lines 102–157: `fs` / `surfaceField` / fragment `main` | Active appearance shader. Evaluates surface field, material/color, liquids, climate masks, frost and gas bands for body-surface fragments. `direction(uv)` maps equirectangular UV to body-centered unit direction. |
| 5 | Lines 158–210: `normalFS` | Repeats the field in a normal shader, samples two offset directions at `e=.003`, applies sea clamping, derives a perturbed normal and mixes it toward the radial normal for gas cover. |
| 6 | Lines 268 onward: `testFields` | Interactive CPU/GPU parity path. Samples 64 directions; uses WebGL2 RGBA32F framebuffer readback and reports per-field errors plus diagnostic intermediates. It requires `EXT_color_buffer_float`; failure is surfaced as “GPU not validated.” |
| 7 | Rendering/material setup near lines 99 onward and body draw | `resolve` output is bound as uniforms for the body appearance. Seed, visual parameters, canonical sites, season and climate mode are uploaded. The shader runs as part of the body's surface rendering. |

The archived page has a keyboard `B` toggle named `terrainLegacy` at line 608 and a frame sampler/download named `terrainFrameReport` at line 610 (`terrain_g4312_frames.json`). These are historical UI leftovers: the toggle is not consumed by the surface shader or body draw, and the frame sampler only records page frame intervals. It is not a raymarcher selection or a terrain benchmark. A repository-wide history search found no retained independent raymarching/geometry/hybrid terrain implementation or matching exported benchmark artifact. Do not attribute the toggle or filename to an existing alternative implementation.

## Field, coordinates and precision

`q` is a normalized, body-centered direction. `+Y` is north; longitude zero points along `+Z`; positive longitude rotates toward `+X`. The UI accepts latitude in degrees `[-90,90]` and longitude in degrees `[-180,180]`; `FieldCPU.query` itself accepts a direction vector, not a latitude/longitude pair. The equirectangular shader mapping is `lon=(u-.5)*2π`, `lat=(v-.5)*π`, `q=(sin(lon)cos(lat), sin(lat), cos(lon)cos(lat))`. Longitude is physically identified modulo 360 degrees; the two poles have no unique longitude. No cube-face coordinate API exists.

CPU arithmetic is intentionally rounded through `Math.fround` for most operations, while integer kernels use JS 32-bit operations. The shader uses GLSL `highp` float/int, unsigned 32-bit hash arithmetic, and explicit fixed-point lattice arithmetic; float transcendental functions and implementation precision can still differ. The active fragment field and `FieldCPU.query` are separate source implementations, not one shared compiled program. The normal shader repeats a shader-side copy. The interactive comparison checks this difference; it is the only archived CPU/GPU parity observation path found.

`FixedKernel` hashes signed lattice coordinates with `Math.imul` and constants `0x8da6b343`, `0xd8163841`, `0xcb1ab31f`, then avalanches with `0x7feb352d` and `0x846ca68b`. Value interpolation uses a 4096 step fixed-point fraction, rounded integer lerps and smooth interpolation. FBM sums five octaves weighted by `16,8,4,2,1`, doubling coordinates and adding `70861`. Field inputs quantize directions with a `2^20` canonical scale and feature multiplier; noise helpers quantize to a 4096 lattice. Seed is coerced to float32 and reduced by `% 100000` in `FieldCPU`; there is no separate per-feature random stream. Sites and impacts are pure hashes of `(index, seed, channel)`; resolved visual values use a deterministic sequential RNG rooted at the body-derived seed.

Height is dimensionless, expressed as a fraction of body radius. It is not metres. Sea level is `-.013 + sqrt(water)*.030`; the ocean mask is enabled only when `water >= .015`. To convert field height to radial displacement, multiply by body radius in metres. Radius is separately converted to kilometres in `resolve`; regional lapse cooling includes `radiusKm * lapseRate * .12`, capped at 75 K. Geographic relief amplitudes themselves do not scale with an independently supplied metric terrain unit.

## Morphology and appearance: implemented features and proxies

| Feature | Implemented behavior | Limit |
| --- | --- | --- |
| Continents and coastlines | Up to seven seed-derived spherical land centers (indices 80–86), enabled according to `morph`; distance masks plus FBM coast perturbation become continental and upland smooth masks. | Analytic blobs and noise, not plates, coast erosion simulation, or a hydrologic coastline. |
| Geological provinces | A 12-site nearest/second-nearest boundary/ridge signal plus FBM province value; ridge strength is scaled by `geo`. | Shader coloring/relief proxy; no named geology, age model, or material strata. |
| Mountains and valleys | Ridge-weighted uplift on upland; drainage FBM drives a steep valley mask scaled by `erosion`. | No watershed graph, flow accumulation, or erosion simulation. `rainShadow` affects shader humid coloring, not terrain evolution. |
| Craters | 48 deterministic centers (indices 20–67), radius derived from a seed hash, perturbed distance, bowl/rim/peak profile. Strength is gated by body `age`, `erosion`, and `volcanic`. | Overlay profile only; no impact chronology, ejecta transport, overlap resolution, or geology history. |
| Fine detail | Five-octave quantized FBM drives fine relief and material variation. | Bounded procedural shader work per field evaluation; not geometric mesh detail or a measured terrain LOD. |
| Temperature | Base resolved temperature plus latitude, seasonal tilt, height lapse, and optional locked-body tidal term; heat transport damps gradients. | Deterministic climate appearance formula; no atmosphere circulation or energy-balance simulation. |
| Composition/materials | `resolve` selects seeded rock/accent colors and scalar proxies for water, ice, gas, dust, erosion, volcanism; shader mixes rock, ocean, frost and gas appearance. Liquid absorption/scatter/roughness and atmosphere optical properties are resolved separately. | Not physical chemistry, a volumetric atmosphere model, or a persistent material map. |
| Liquids | Height-threshold ocean mask, color/depth approximation from absorption and scatter, shelf/coast blend and water coverage. | No fluid simulation, drainage network, shore dynamics, or body-fixed stored ocean geometry. |
| Gas bodies | Same field can be evaluated, but `gasCover` mixes in banded gas appearance and suppresses the perturbed normal. Interactive `testFields` declines CPU/GPU surface checks above gas cover `.5`. | Solid geography under a gas envelope is not an asserted physical surface; the gas shader is a visual proxy. |
| Atmosphere | `resolve` estimates composition, scale height, optical depth, haze and tint. Shader uses atmospheric appearance uniforms. | Not a native atmospheric transport or volumetric ray integration contract for N3. |

Moon/body inputs are supported through the same `resolve`/field path when supplied a radius, mass, temperature, ice/gas values, rotation and seed. No distinct moon terrain algorithm or generated geology catalog is present. For generated planets, appearance seed is derived from system seed and planet ordinal; standalone/moon bodies use their own `seed` path. N1 generation supplies the planet and moon properties; N2 frame transforms determine where the body is presented, but neither orbit nor reference-frame coordinates enter `q` or the field itself. The field is body-local and rotation is an appearance/climate input, not a world-space geographic query transform.

## Retained experiments, performance and limits

The historical GPU parity tool can read back 64 fields and additional intermediate layers on WebGL2. The fixed-kernel tool separately compares 1024 integer-kernel/FBM points. Those are source-level correctness probes, not terrain performance benchmarks. The exported frame sampler measures whole-page frame intervals with no controlled scene, hardware record, stage timing, allocation count, terrain queue depth or isolated workload. No raymarching-vs-geometry-vs-hybrid benchmark result is retained, so this audit records no winner and no FPS claim.

The active surface renderer performs repeated procedural evaluations in color, normal, and CPU/GPU check paths. Each scalar field call evaluates fixed noise/FBM, nearest-site work, drainage and 48 crater terms; shader costs multiply with fragment count and, for normals, neighboring field samples. There is no explicit surface tile cache, cancellation, bounded upload queue, terrain residency, parent coverage or geometric adjacency contract in the archive. GPU measurements must use the existing interactive readback as an observation aid and report adapter, browser, resolution, sample count, stage and tolerances; performance profiling must be a separate reproducible workload.

Caves cannot be inferred from a single-valued radial field: overhangs and enclosed voids are unrepresentable. Editable terrain would need a versioned edit representation, deterministic ordering/replication rules, canonical CPU queries, collision/render agreement, and a decision about how edits interact with procedural layers. Those are future design questions only; N3.0 does not implement them.

## Fixture contract and coverage

[`extract-surface-fixtures.mjs`](../reference/web/extract-surface-fixtures.mjs) evaluates the exact config/resolve and `FixedKernel`/`FieldCPU` slices in Node's VM; it never starts a browser and never calls a GPU. Six explicit source body inputs cover rocky, icy, ocean-bearing, dry, cratered and gas appearance regimes, with stable `surface.*` identities. Inputs include their seed, mass, gas/ice fractions, radius, temperature, rotation and tilt. The set includes a 6000 km case and seeds `-1`, `0`, `14`, `31`, `42`, `99999`; the seed boundary rule documents that `100000` reduces to zero (the normalized zero case is represented). These are intentionally explicit appearance inputs, not claims of end-to-end generated-body parity.

Each body samples equator origin, both poles, both antimeridians, a paired seam direction, and four deterministic Fibonacci directions (seven bodies × eleven directions). Output captures the full `FieldCPU.query` trace, including warp, edge, land, continental/upland masks, mountain, drainage, ridge, base, crater contribution, noise layers, relative height, temperature and ocean mask. Values are finite-checked and direction/unit and output bounds are validated before serialization. The schema records source/archive hashes, source precision, coordinate convention and units. Exact JSON bytes are the repeatability criterion within the same Node runtime. CPU-to-GPU tolerances remain explicitly unmeasured; do not reinterpret the stored values as GPU observations.

Reproduce and compare bytes from the repository root (Node 20):

```sh
node reference/web/extract-surface-fixtures.mjs surface-a.json
node reference/web/extract-surface-fixtures.mjs surface-b.json
git diff --no-index surface-a.json surface-b.json
node reference/web/extract-surface-fixtures.mjs --check
```

The committed set is bounded (seven bodies × eleven directions) and preserves all existing N1/N2 fixtures. Coverage gaps: no actual browser GPU readback has been archived in this fixture; no native implementation exists to compare; no custom catalog edit or all 100,000 seed values are covered; no triangle/mesh seam or collision tests can be run against the source field because the archive has no mesh/collision terrain API. The archive's interactive `testFields` is the prescribed next GPU comparison mechanism when run on a browser with WebGL2 float readback support. Its observed errors and adapter/browser details must be recorded separately from these CPU rows.

## Proposed N3.1 CPU contract and GPU validation

N3.1 should port a versioned, body-local, deterministic scalar sampler first. Its input contract should contain the complete resolved body surface parameters, stable body ID, generation/field version, canonical unit direction, and season/climate state where required. Its output should state units explicitly and expose only chosen diagnostic intermediates behind a test-facing API. CPU calculations should define precision/rounding, seed derivation, seam behavior, pole behavior and tolerances against this source fixture. Separate geographic coordinates from N2 frame transforms; convert to metres only at an explicit radius boundary. Do not couple the domain sampler to Vulkan or Desktop.

For later GPU validation, feed identical canonical directions and parameters to CPU and shader, capture output with a float framebuffer/readback, and compare height in metres, temperature in kelvin, mask error, and named intermediate layers. Record device/driver/browser/shader, sample corpus and per-field tolerances. Test seam pairs, poles, 6000 km radius, seed boundaries, rocky/icy/ocean/dry/cratered and gas-covered cases. Keep GPU resource work on the render thread and bounded. N3.0 does not choose raymarching, tessellation, clipmaps, cube-sphere patches or a hybrid geometry technique; compare candidate techniques only after the CPU contract and workload are established.
