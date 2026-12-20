# N3.R source-to-native crosswalk

N3.R recovers behavior from the archived prototypes before extending it. Source anchors refer to the exact `reference/web/G4.5.2.html` archive and the recovered PlanetLab files. Existing generation fixtures and `N3-SURFACE-AUDIT.md` remain the evidence for established generation and field contracts.

| Area | Source anchor | Native counterpart | Status and next action |
| --- | --- | --- | --- |
| Stellar and planet generation | G4.5.2 `generateSystem`, `generatePlanets`; `reference/web/*-probes.v1.json` | `Universe.Generation`, `docs/STELLAR-GENERATION.md`, `docs/PLANETARY-FORMATION.md` | Existing parity fixtures and checkpoints remain authoritative. Preserve the separately reported seed 42 discrepancy. No generation rewrite in N3.R. |
| Surface field | G4.5.2 `FieldCPU.query`, `surfaceField` (lines 85–157); `surface-fixtures.v1.json` | `SurfaceField`, `surface_field.glsl`, N3.1/N3.2 fixtures | Canonical v1 CPU/GPU field is already ported. Keep it as the geographic input to appearance. |
| Morphology | G4.5.2 `surfaceField` relief equations; `normalFS` (158–210) | `SurfaceDescriptor`, versioned morphology and `AdaptivePlanetaryGeometry` | Field morphology matches its fixture contract. Rendered relief is geometry-resolution limited. Carry that gap to N3.L. |
| Appearance and normal shading | G4.5.2 `resolve` (72), fragment `main` (102–157), `normalFS` (158–210), body uniform upload/draw path | N3.5 `PlanetaryMaterial`, source color inputs in `SurfaceDescriptor`, and terrain fragment mode 25 | `--terrain-source-preset rocky|icy|ocean` runs explicit body inputs from `surface-fixtures.v1.json`. Mode 25 uses source mineral palette selection, accent, detail, coast/ocean absorption and scatter, dust, volcanic tint, humidity, frost and illumination. The source field normal now uses the original tangent/bitangent `.003` samples and sea-level clamps. A v1 height-only evaluator preserves the source elevation equations while skipping discarded climate/material work. Samples are restricted to vertices inside a conservative expanded clip volume; vertices outside that volume retain radial normals. |
| LOD and camera | PlanetLab P1.3 best-first `score`/`plan`, reusable 16×16 grid, instancing and camera-relative delta; P1.4 local-region hybrid | `AdaptivePlanetaryGeometry`, `TerrainBenchmark`, Vulkan patch upload | Experiments are archived intact. Current bounded resident selector differs. N3.L should adapt best-first selection to camera state and metric clearance while preserving residency, precision, and upload budgets. |
| Oceans | G4.5.2 `surfaceField` sea threshold and fragment `main` ocean/coast blend | Canonical ocean mask and N3.5 material path | Surface-color mask blend belongs in source appearance parity. Dedicated ocean geometry/effects remain N3.6. |
| Atmosphere | G4.5.2 `resolve`, `atmosphereState`, `atColor` and shader uniforms | Existing overview/body color path | Not volumetric parity. Recover reference appearance in N3.6 before novel atmospheric effects. |
| Gas | G4.5.2 fragment `main` `flowWarp`, bands and `gasCover`; `normalFS` gas normal suppression | Existing gas body representation | Separate visual proxy. Recover reference bands and shading in N3.7. |

## Recovered geometry sources

`reference/web/planetlab/PlanetLab-P1.3.html` is the original 14,925-byte UTF-8 source, SHA-256 `df5947d433d699b9fb7d197893f5751b1d9d7849d7d9dfadf0a9c1cf3598f1e0`.

`reference/web/planetlab/PlanetLab-P1.4.html` is the original 19,926-byte UTF-8 source, SHA-256 `2e3eff229f7f643300741d45909cb690f73fd987716ca50d4fe8dc82cfba5028`.

They are geometry/LOD experiments, not canonical geology sources. The historical 256-probe observation recorded in issue #39 is not a new controlled benchmark.

The Vulkan preset captures are `docs/evidence/n3.r-source-appearance/vulkan-rocky.png`, `vulkan-icy.png`, and `vulkan-ocean.png`. They use `--terrain-preview orbit --terrain-source-appearance --terrain-source-preset <rocky|icy|ocean> --capture <path>`, 1280x720, seed 42 for the generated system, identity body orientation, and its primary light. Explicit body parameters are listed in `capture-notes.md`. These are native preset captures, not matched HTML pairs. The current HTML capture uses the generated seed-42 P1, generated day-0 orientation, and 25,060 km camera distance. The native orbit pose uses 48,000 km for the rocky body, and the HTML explorer does not expose the explicit native preset descriptors. Matching body parameters, orientation, framing, and light remains an open review item. Do not describe these images as matched comparisons.

The upwind field evaluation is retained for source humidity shading. On the physical GTX 1050, a 1920x1080 regional stationary-camera run used 58 patches and 1,960 triangles. After 60 warmup and 240 measured frames, mode 25 measured 34.08/34.74/35.57 ms GPU p50/p95/p99; neutral mode 16 with the same body, camera, geometry, and draw path measured 10.97/11.20/11.28 ms. Restricting source-only field samples to the expanded clip volume reduced source p50 from 48.77 ms to 34.08 ms (30.1%). The remaining cost is the source humidity upwind sample and two source normal offsets. Keep the source height equations unchanged and defer further optimization and integration validation to N3.L/N3.9. Vulkan supports one-shot swapchain readback. Capture paths and run parameters are in `docs/evidence/n3.r-source-appearance/`.

## Roadmap

N3.5 remains the incremental native material checkpoint. N3.R is source appearance recovery. N3.L adapts the recovered LOD/grid experiments and handles close relief. N3.6/N3.7 recover ocean, atmosphere, and gas appearance. N3.8–N3.9 integrate and validate reference behaviors. Novel effects follow parity.
