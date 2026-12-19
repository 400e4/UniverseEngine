# ADR 0005 — Module graph and cross-thread contracts

Status: Accepted for N0.

Arrows represent project references from caller to dependency.

```mermaid
graph TD
    Generation --> Core
    Simulation --> Core
    Terrain --> Core
    Streaming --> Core
    Rendering --> Core
    Vulkan[Rendering.Vulkan] --> Rendering
    Desktop --> Rendering
    Desktop --> Vulkan
```

Core contains graphics-independent primitives. Simulation has a fixed-step
clock with immutable tick values and bounded catch-up per call. A caller owns
clock mutation. Streaming has a bounded handoff queue with explicit backpressure,
cancellable reads and completion. Consumers own executing jobs and must
cooperatively cancel obsolete work. Future state publication uses immutable
snapshots. Desktop composes domain modules when their milestones introduce
runtime use cases.

Version the authored desktop JSON and reject unknown schemas at load. Keep
presentation contracts in Rendering, platform setup in Desktop and resource
ownership in Vulkan. The headless tests reference Core, Rendering, Simulation
and Streaming and run without native interop. Generation and Terrain start as
assembly boundaries until their milestones.
