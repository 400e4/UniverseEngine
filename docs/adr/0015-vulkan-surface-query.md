# ADR 0015 — Vulkan compute planetary surface query

Status: Accepted for N3.2.

Keep the archived G4.5.2 field evaluator and the N3.1 CPU query as the reference
contract. Add a Vulkan compute implementation in `Universe.Rendering.Vulkan`
that accepts immutable Vulkan surface DTOs populated at the Desktop composition
boundary from resolved N3.1 `SurfaceDescriptor` values, plus body-fixed
directions, and returns the named trace fields, radius fraction, elevation in
metres, temperature and ocean mask. The shader owns field evaluation; the CPU
prepares a compact table of the seed-derived site vectors and site radii because
GPU `sin`/`cos` can differ at float32 rounding boundaries from the audited .NET
reference. These values are immutable inputs to the dispatch.

Keep `Universe.Rendering.Vulkan` independent of `Universe.Terrain`; the Vulkan
surface DTO carries only the resolved numeric values needed by the shader.

Use 32-bit integer lattice/hash operations with wrapping arithmetic and 32-bit
floating point. Do not require `shaderFloat64`. Mark sensitive interpolation and
height expressions `precise`; leave other float32 operations and transcendental
functions subject to the Vulkan implementation. Record CPU/GPU field errors on
the available adapter and keep the N3.1 field tolerances. Driver-specific parity
must be measured before supporting a new adapter.

The validation path is an explicit bounded batch, not part of frame rendering.
Allocate host-visible coherent storage buffers for the call, check both the
documented batch limit and `maxStorageBufferRange`, dispatch 64 threads per work
group, wait on a fence, use a compute-write to host-read barrier, then map the
result. Record GPU timestamps around dispatch and wall time through readback
separately. Destroy the command, fence, descriptor and buffer resources on the
renderer thread. Do not issue readback per frame or retain a global surface map.

Shaderc compiles the kernel in the Vulkan desktop path and in a GPU-independent
headless test so Windows/Linux CI catches shader source failures. Actual parity
and timing require a Vulkan device and are run separately with
`--surface-gpu`.
