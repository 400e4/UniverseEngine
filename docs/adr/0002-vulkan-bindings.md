# ADR 0002 — Silk.NET Vulkan and explicit resource lifetime

Status: Accepted for N0.

Use Silk.NET Vulkan 2.23.0 and its KHR/EXT bindings with a Vulkan 1.2 minimum.
The low-level API exposes Vulkan handles and synchronization directly and avoids
maintaining handwritten bindings. Require one queue family with graphics,
presentation and timestamp support. Use FIFO presentation and a transfer clear
on a 32-bit swapchain image. Evaluate the binding by acquiring, clearing,
timestamping and presenting images with the Khronos layer active.

The creating thread owns Vulkan resources. N0 allows one GPU submission at a
time. Its fence covers command, query and acquire-semaphore reuse. A presentation
semaphore is associated with each swapchain image and is reused after that image
is acquired again. An explicit device drain precedes retiring a swapchain and
tearing down resources. Future streaming uploads and disposal belong behind
bounded render-thread queues and completed fences. N0 only has swapchain and
fixed smoke resources.

Validation enables core and synchronization checks and counts validation and
performance warnings/errors through `VK_EXT_debug_utils`. GPU timings use
timestamp queries and the selected queue family's valid bits. When available,
`VK_EXT_memory_budget` gives a driver estimate for device-local heap usage.

[Silk.NET release](https://github.com/dotnet/Silk.NET/releases/tag/v2.23.0) ·
[Khronos on presentation semaphore reuse](https://docs.vulkan.org/guide/latest/swapchain_semaphore_reuse.html)
