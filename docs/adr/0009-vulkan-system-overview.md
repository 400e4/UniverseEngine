# ADR 0009 — Draw the generated system through a desktop overview

Status: Accepted for N2.V.

Desktop maps the existing immutable N1 results once into a backend-neutral
overview. The display scale is illustrative, and the snapshot keeps physical
units and original planet IDs. The renderer can consume that overview without
a dependency on generation or GLFW input.

Keep the existing single-submission Vulkan loop and per-image present
semaphores. The overview uses a graphics render pass and a shared depth image
whose reuse is guarded by the submission fence. Framebuffers, views, depth
allocation and pipeline follow the swapchain lifetime. Both GLSL stages are
embedded and compiled into memory at startup using the pinned Silk.NET Shaderc
binding. Procedural sphere and annulus vertices require no streamed meshes.
The existing transfer clear remains available for the N0 benchmark.
