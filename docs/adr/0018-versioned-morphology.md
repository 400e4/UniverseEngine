# ADR 0018: Explicit morphology versions and shared GPU evaluation

## Status

Proposed for N3.4.

## Decision

Preserve the source field as version 1. Default new descriptors to version 2,
which adds three deterministic spatial fields after the legacy crater calculation.
Keep legacy fixture bytes and tolerances. Treat relief as an authored morphology
proxy, with independently versioned native checkpoints.

Compile compute and terrain vertex evaluation from surface_field.glsl. Carry
morphology in a sixth vec4 instead of overwriting legacy slots. Intermediate
float32 rounding stays explicit. Inspector version changes invalidate the
persistent GPU descriptor table; generation/session state stays immutable.

## Consequences

Compute result stride grows from 80 to 96 bytes. Three additional five-octave
noise fields add bounded work. No continuous readback is introduced. Current
geometry budgets remain unchanged. These fields are not tectonic simulation.

The added relief uses min(radius,250 km) and explicit ice-fraction damping. The 4.75 km conservative addition cap prevents large-body amplitude growth. Geometric fragment normals expose existing triangle slopes without additional surface evaluations.


The selected physical solid body uses terrain patches independently of inspector
overlays. Overlays modify presentation and preserve the camera. Inspection
samples are scoped to the effective rendering configuration, selected body and
version. Export schema 2 records that context and omits samples after a context
change until the next query.
