# N0 benchmark

The target for native engine workloads is **60 FPS at 1920×1080**, with a
16.67 ms frame budget. This baseline covers one Vulkan transfer clear plus FIFO
presentation, with one submit in flight. Measure generation, terrain, streaming
and scene rendering when those workloads exist.

## Reproduce

Use a graphical machine with the required Vulkan device and a display that can
accommodate a 1920×1080 borderless window. Build in Release, then run:

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --benchmark
```

The app warms up for 120 frames and reports 600 sampled frames at the exact
1920×1080 framebuffer size. It prints JSON to stdout and exits. Record the CPU,
GPU, driver, OS, runtime, display refresh mode and whether validation was
enabled. Run `--smoke` separately for resize and validation evidence.

- Frame intervals are elapsed wall time between completed loop iterations with
  presented frames, including acquire, submission, present, fence and event
  processing time.
- CPU record/submit/present measures elapsed time across those API calls,
  including any wait inside present. It excludes acquisition, the explicit
  fence wait and timestamp readback.
- GPU clear measures the transfer stage with Vulkan timestamp queries. Frame,
  CPU and GPU timings overlap.
- Per-frame allocations count managed bytes on the render thread after warmup.
  Heap, working set and private bytes are process-level snapshots at the end.
- Device-local heap usage is the driver estimate from `VK_EXT_memory_budget`
  when supported. Swapchain payload is width × height × four bytes × image
  count. No native allocation counters are sampled.

## Baseline — 2026-12-19

Windows 10 x64 build 19045, Intel Core i7-7700HQ, 8 GiB RAM, NVIDIA GeForce
GTX 1050 with NVIDIA driver 560.94, 1920×1080 display at nominal 60 Hz.
.NET SDK 10.0.401 and runtime 10.0.12. Release, FIFO, validation disabled
for timing. The separate validation run used Khronos validation 1.4.372.

| Elapsed time | p50 | p95 | p99 |
| --- | ---: | ---: | ---: |
| Frame interval | 16.666 ms | 16.689 ms | 16.741 ms |
| CPU record/submit/present | 16.631 ms | 16.650 ms | 16.703 ms |
| GPU clear | 0.007424 ms | 0.008288 ms | 0.015520 ms |

The run averaged **59.99 FPS**. The render thread allocated **0 managed bytes**
during the 600 measured frames. The managed heap was 1,593,240 bytes, working set
155,496,448 bytes, private memory 206,802,944 bytes, estimated device-local heap
usage 117,309,440 bytes and nominal swapchain payload 24,883,200 bytes.
These figures cover the native N0 smoke workload. The G4.5.2 web workload has its
own baseline in the [architecture](../docs/ARCHITECTURE.md).
