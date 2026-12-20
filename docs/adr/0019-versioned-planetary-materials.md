# ADR 0019: Versioned physically driven planetary material appearance

## Status

Proposed for N3.5.

## Decision

Add an immutable material descriptor with its own version, independent of
morphology. Derive bounded linear albedo, roughness and normalized appearance
weights from the current body surface descriptor and canonical local field.
Keep material evaluation deterministic in body-fixed coordinates. Compile the
same GLSL function for terrain vertex evaluation and compute diagnostics, with
CPU evaluation matching its material channels.

Generated bulk rock, gas and ice fractions do not establish mineral assays or
exposed strata. Iron, basalt, sediment and regolith are therefore explicitly
labeled appearance proxies. Gas bodies retain their separate representation.
Lighting remains in the rendering path and is not baked into albedo.

## Consequences

Compute result stride grows to nine `vec4` values. Terrain geometry budgets,
descriptor upload bounds and resource lifetime are unchanged. The shader adds a
small bounded per-vertex material calculation and the existing terrain
fragment path shades its linearly interpolated result. Material version 1 is
reversible and does not alter generation, RNG, orbital or V1/V2 morphology
contracts.

Surface detail is limited by current terrain geometry LOD. No dense maps,
continuous surface navigation, liquid or atmosphere rendering is introduced.

Current Vulkan atlas evidence varies seeds for a single rocky archetype and does not isolate descriptor-driven material differences. Controlled same-seed, same-camera archetype comparisons remain an N3.5 visual acceptance item. Full high-resolution LOD maturation remains deferred to N3.L.
