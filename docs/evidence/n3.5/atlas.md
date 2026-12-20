# Terrain atlas evidence

![Eight Vulkan terrain body previews](terrain-atlas-8-body.png)

Eight deterministic rocky P1 bodies were rendered at 20 km canonical clearance with the same 1920x1080 benchmark view and per-body seeded descriptor. Seeds are 42, 14, 101, 202, 314, 999, 2026 and 1000. Each tile has full camera, clearance, LOD, final tile IDs, selector decisions, GPU draw summary, and PNG SHA-256 in `atlas-metadata.json`.

Seed 42 additionally has orbital, regional and closer captures in `captures/`. The 20 km and 200 m cases select different patch counts and LOD distributions depending on camera pose. The close path now clips to a body-relative far plane and reaches the actual selected-terrain draw; the 64-patch frontier still limits near-ground detail to LOD 1–4. The captures establish rendered body composition and camera-dependent selection, but do not establish resolved ground relief.

These captures vary the generated field seed while keeping the rocky P1 archetype. They do not isolate physical-property-driven material differences from seed-driven field detail. No controlled fixed-seed, fixed-camera Vulkan comparison across ice-rich, iron-proxy-rich, volcanic and sedimentary descriptors is claimed here. That material visual acceptance remains open. Full high-resolution LOD maturation and resolved close relief remain deferred to N3.L.


The fixed-seed controlled Vulkan descriptor comparisons and material debug layers are recorded in [controlled-material-comparison.md](controlled-material-comparison.md). Those shader-only contrasts reuse identical field evaluation, camera and selected terrain geometry.
