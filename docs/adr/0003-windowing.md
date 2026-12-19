# ADR 0003 — Windowing with GLFW

Status: Accepted for N0.

Use Silk.NET Windowing with GLFW in Desktop. GLFW supplies the native window,
framebuffer dimensions in pixels and the Vulkan surface bridge. It keeps window
creation and event handling in the composition root and keeps OS-specific
window handles out of domain and rendering contracts.

Process events, render and dispose on the same thread. Use the current
framebuffer dimensions for swapchain creation and skip rendering at zero extent.
Rebuild on extent changes or Vulkan out-of-date/suboptimal results. Destroy the
surface and the device before disposing the native window. The smoke exercises
a programmatic resize and verifies presentation at the changed extent, with
Windows as the verified native desktop platform for N0.

[GLFW Vulkan guide](https://www.glfw.org/docs/latest/vulkan_guide.html)
