# ADR 0017: Developer inspector UI technology

## Status

Accepted for N3.D developer tools only; renderer integration remains open.

## Decision

Use Dear ImGui through pinned ImGui.NET 1.91.6.1 for internal diagnostic
panels. Keep inspection calculations and deterministic tests in
`Universe.Diagnostics`, outside native UI dependencies. Use built-in ImGui
plots; ImPlot is deferred. Do not introduce a second graphics backend.

## Compatibility evidence and remaining work

ImGui.NET 1.91.6.1 provides a `net6.0` asset compatible with this repository's
`net10.0` target. The repository uses Silk.NET 2.23.0. Silk.NET's available
Vulkan ImGui controller is published under its Lab/Experiments source and is
experimental, not a supported Vulkan extension package. The existing renderer
owns its render pass, swapchain framebuffers, command buffer, and a single
in-flight fence; that controller creates its own render pass and expects the
host to provide a compatible framebuffer. It cannot be wired in as a drop-in
package. A renderer-owned ImGui Vulkan backend must be implemented, then
verified for docking, input capture, DPI, resize, texture/font lifetime,
synchronization, disposal, Windows/Linux native assets, and diagnostic
overhead before N3.D is accepted.

The current renderer smoke verifies the pre-existing scene path only. It does
not verify ImGui rendering or UI lifecycle.
