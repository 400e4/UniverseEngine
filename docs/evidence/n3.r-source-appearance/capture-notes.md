# Capture notes

`vulkan-source.png` was captured from the final source appearance shader using Vulkan swapchain transfer/readback after 120 warmup frames. It uses seed 42, rocky P1 source inputs, the source field normal and the native fixed body orientation/light. The `close` camera preset improves the surface coverage, but the current mesh does not resolve the reference's fine relief at this scale.

`html-full.png` is a full-page capture of the archived G4.5.2 prototype at its default seed 42. `html-source.png` is a direct screen capture of its P1 surface canvas at seed 42, day 0 and zoom -0.5. The native capture is the same generated P1 seed and source rocky body inputs, but uses a 48,000 km camera distance versus 25,060 km in the HTML view. It also fixes the native body orientation to identity; the HTML prototype uses its day-0 generated orientation.

The checked-in captures document the source and native P1 views but do not satisfy the matched screenshot comparison requested in PR review. Matching still requires aligning the body orientation and camera distance/framing. Both use the seed-42 generated system and its primary light.
