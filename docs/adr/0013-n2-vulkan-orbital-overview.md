# ADR 0013: N2 orbital state in the Vulkan overview

## Status

Accepted for N2.V.

## Decision

Desktop generates one secondary system at startup, builds the N2 orbital
hierarchy once, and evaluates immutable snapshots at the requested simulation
time. It maps those states to backend-neutral render records with stable body
IDs. Vulkan consumes the snapshot but does not depend on Simulation or
Generation.

Physical presentation keeps SI coordinates and uses double-precision
camera-relative subtraction before float conversion. The compressed view is a
presentation-only logarithmic mapping of each parent-relative displacement.
Stable IDs persist across time and presentation changes. Orbit guides derive
from supported bound Keplerian elements; spin and satellite positions use N2
models.

## Consequences

This keeps domain assemblies headless and preserves the renderer module
boundary. Physical view can span a wide range of scales and therefore uses a
distance-adaptive projection depth range. Compressed view improves overview
readability while intentionally not representing physical distances visually.
No population-sized minor-body draw list or per-frame generation is created.

## Validation

Headless tests compare mapped body positions to `OrbitEvaluator`, exercise
clock pause/seek and physical/compressed states, and check extreme camera
coordinates. Native Vulkan smoke and any visual checks are recorded with the
issue and PR.
