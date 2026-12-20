# ADR 0016: Adaptive planetary geometry candidate

## Status

Proposed for N3.3; not yet accepted as the permanent representation.

## Decision under evaluation

Use a cube-sphere quadtree as the first geometric candidate. Tile identity is
the stable tuple `(face, level, x, y)`. Face projection is deterministic and
uses double precision; the canonical N3.1 CPU field defines height in metres.
Selection has explicit tile and depth limits, screen-space error and a horizon
test. Geometry remains body-local until the renderer subtracts the camera in
double precision. GPU surface evaluation must be persistent and renderer-owned;
the current N3.2 batch readback is diagnostic only.

This candidate supports bounded visibility and refinement and gives explicit
shared cube-face edges. It needs balanced neighbors and edge stitching or
morphing before it can be drawn without T-junctions. It does not define caves:
a radial height field cannot represent overhangs or enclosed voids. Editable
terrain would require a versioned edit field, deterministic ordering, and CPU,
GPU, collision and render agreement.

Raymarching would preserve the existing scalar field naturally but repeats its
cost for screen samples and has no bounded geometric residency. A hybrid can
keep a coarse sphere and raymarch near the viewer, but doubles precision and
seam concerns. No archived G4.5.2 terrain geometry or comparative benchmark was
found. The candidate remains reversible until native visual and performance
measurements justify a representation.

## Evidence and limits

The N3.2 GTX 1050 run measured 5.562 ms median compute dispatch and 12.395 ms
median end-to-end for 4096 synchronous readbacks, including 7.18 MB managed
allocation per dispatch. Therefore that API cannot be used once per frame.
Actual GPU geometry integration, edge stitching, visibility diagnostics and
physical desktop measurements remain required before acceptance.
