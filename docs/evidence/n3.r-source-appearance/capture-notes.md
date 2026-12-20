# Capture notes

`vulkan-source.png` was captured from the final source appearance shader using Vulkan swapchain transfer/readback after 120 warmup frames. It uses seed 42, rocky P1 source inputs, the source field normal and the native fixed body orientation/light. The `close` camera preset improves the surface coverage, but the current mesh does not resolve the reference's fine relief at this scale.

`html-full.png` is a full-page capture of the archived G4.5.2 prototype at its default seed 42. It shows the root/system view and controls, not the surface view. In the interactive reference, P1 focus, day 0 and zoom -0.5 were selected and the P1 surface rendered, but the browser screenshot could not be saved to the evidence directory. Exploratory HTML UI-only duplicates were removed.

The checked-in captures do not satisfy the matched screenshot comparison requested in PR review. Matching still requires saving the configured prototype surface view and capturing the native renderer with the same body orientation, light and comparable framing.
