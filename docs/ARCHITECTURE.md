# UniverseEngine — Native architecture

## Principles
Desktop-first C#/.NET and Vulkan; select bindings and windowing via ADR and smoke test. The web prototype G4.5.2 is a behavioral reference, not a source architecture. Keep deterministic domain logic independent of rendering. SI units, double precision hierarchical frames, camera-relative float GPU coordinates. Version generation algorithms and configuration; stable object IDs. No global mutable world singleton.

## Repository

Migration is source-first. Recover behavior already present in the archived prototypes before adding new domain or rendering behavior. Keep source-faithful appearance and geometry experiments distinct from validated native versions, and carry unresolved differences to their owning milestone. See [the N3.R crosswalk](N3-R-SOURCE-CROSSWALK.md).

```
src/Universe.Core/
src/Universe.Generation/
src/Universe.Simulation/
src/Universe.Terrain/
src/Universe.Streaming/
src/Universe.Rendering/
src/Universe.Rendering.Vulkan/
src/Universe.Desktop/
assets/config/
shaders/
tests/
benchmarks/
docs/adr/
reference/web/
```
Core owns math, units, IDs, RNG and frame transforms. Generation owns deterministic stellar and planetary models. Simulation owns orbital evaluation and fixed ticks. Terrain owns canonical metric height and mesh topology. Streaming owns bounded jobs, residency and cancellation. Rendering owns backend-neutral contracts; Vulkan implements them and owns GPU lifetime. Desktop composes modules and input. Dependencies point toward Core; domain modules never reference Vulkan or Desktop. Use immutable snapshots across threads; GPU uploads and disposal are render-thread controlled, fence-aware and budgeted.

## Performance and correctness
Measure frame p50/p95/p99, CPU/GPU stages, allocations, resident bytes and queue depth. Target 60 FPS at 1080p on documented hardware; do not claim achieved without measurement. Preserve parent coverage until child patches are resident. Visible adjacent terrain patches respect 2:1, including cube-face boundaries; stitch shared edges and test watertightness. Canonical height queries must agree with rendered geometry within explicit tolerance; separate collision from visual LOD but validate their error. No unbounded synchronous selection or upload work. Use deterministic checkpoints and parity fixtures. Web baseline: 55 FPS at 47.6 m altitude, 336 patches, 23808 triangles, one terrain draw; minor cracks remain.

## Milestones
N0 foundation, validation and tests; N1 generation parity; N2 frames, orbit and flight; N3 terrain and streaming; N4 materials and atmosphere; N5 exploration. Each milestone independently buildable and testable. Avoid speculative gameplay and premature full port. Exact web HTML must be archived separately; never substitute reconstructed source.
