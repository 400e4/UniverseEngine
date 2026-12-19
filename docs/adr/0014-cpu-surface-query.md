# ADR 0014 — CPU planetary surface query contract

Status: Accepted for N3.1.

Port the archived G4.5.2 `FieldCPU.query` and `FixedKernel` as a versioned,
headless `Universe.Terrain` contract. Keep body-local coordinates independent of
N2 frame evaluation and accept explicit resolved surface parameters so fixture
parity is not coupled to deferred system-seed differences. Preserve source
float32 rounding, integer hash semantics, evaluation order, radius-fraction
height and climate fields. Provide stable geographic conversion and batch
queries. Do not assert solid terrain for gas bodies; expose their archived field
only as appearance evaluation. Defer meshes, LOD, GPU work, materials, fluids,
atmosphere rendering, editing and caves.
