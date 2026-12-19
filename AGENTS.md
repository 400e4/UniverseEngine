# UniverseEngine agent guidance

Start with [the architecture](docs/ARCHITECTURE.md), the active GitHub issue
and [the ADRs](docs/adr/README.md). Implement and verify the active milestone
against its issue. Keep each milestone independently buildable and testable.
N1 owns deterministic stellar and planetary generation and parity fixtures.
N2 owns orbital evaluation and flight. N3 owns terrain and residency, N4 owns
materials and atmosphere, and N5 owns exploration.

## Git workflow

- Keep `main` exclusively for stable, validated versions. Never commit directly
  to `main`.
- Never merge automatically without explicit maintainer authorization. A merge
  requires human review and passing CI.
- Use `feature/nX-descricao` for milestones, `fix/descricao` for bugs,
  `perf/descricao` for optimizations, `refactor/descricao` for refactors, and
  `docs/descricao` for documentation.
- Write Conventional Commits in English with a scope when applicable. Keep
  commits small, cohesive and logically independent.
- Never force-push or rewrite shared history.
- End each milestone with a pull request linked to its issue.
- After approval and merge, create an annotated tag for the completed milestone
  using the N-series pattern `n0.0.0`, `n1.0.0`, and so on.
- Keep temporary files, generated binaries, credentials and caches out of Git.


## Module ownership

| Project | Owns |
| --- | --- |
| Universe.Core | SI math, stable IDs, seeded RNG and double-precision frame transforms |
| Universe.Generation | Deterministic stellar and planetary models and generation versions |
| Universe.Simulation | Fixed ticks, orbital evaluation and immutable simulation snapshots |
| Universe.Terrain | Canonical metric heights and mesh topology |
| Universe.Streaming | Bounded, cancellable jobs and CPU-side residency |
| Universe.Rendering | Backend-neutral rendering contracts and camera-relative conversion |
| Universe.Rendering.Vulkan | GPU selection, uploads, synchronization, presentation and resource lifetime |
| Universe.Desktop | Window, input and module composition |

Keep project references pointed toward Core. Domain assemblies must build
headlessly and stay independent of the GPU, window system and Desktop. Publish
immutable snapshots across threads and keep GPU uploads and disposal on the render
thread behind explicit synchronization and budgets. Keep world state scoped to a
session. Use the fixed simulation tick for domain time and carry substep time
across frames.

Use metres and radians, and keep transforms in double precision until the
camera-relative subtraction has been evaluated. Version authored schemas,
generation algorithms and deterministic fixtures. Assign stable keys from the
seed, version and canonical identity. Keep the exact G4.5.2 HTML under
`reference/web/` once the original is available. Use it to establish behavioral
checkpoints and record the fixture inputs and tolerances.

## Verification

Run the locked restore, Release build and headless tests from the [README](README.md).
For window, Vulkan or resource-lifetime changes, run the validation smoke on a
physical desktop. For performance changes, record the scenario, hardware,
resolution, p50/p95/p99, stage timings, allocations, memory and applicable queue
depths. Check measured results against the target for the stated workload.

For terrain, keep parent coverage until children are resident. Test 2:1
adjacency across cube-face boundaries, stitched seams and height agreement
between the canonical sampler, collision and rendered geometry. Bound selection,
queued work and per-frame uploads.

Record architectural decisions as ADRs and post verification results, open
dependencies and remaining acceptance criteria on the active issue.
