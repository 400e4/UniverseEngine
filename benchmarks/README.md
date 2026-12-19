# Native Vulkan benchmarks

## N0 transfer clear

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

## N2.V system overview

The integrated N2 overview was measured on 2026-12-19 using seed 42, 1 solar
mass, [Fe/H] 0, 3% disk fraction, 3 Myr lifetime and procedural population. The
system contained a 2-star S-type multiple, four planets and one moon. Hardware
was Windows 10 x64 build 19045 with an NVIDIA GeForce GTX 1050, at 1920×1080,
FIFO and validation disabled. The run used .NET runtime 10.0.12, 120 warmup
frames and 600 samples, with one submission in flight.

| Measurement | p50 | p95 | p99 |
| --- | ---: | ---: | ---: |
| Frame interval | 16.666 ms | 16.713 ms | 16.934 ms |
| CPU record/submit/present | 16.574 ms | 16.606 ms | 16.702 ms |
| GPU overview | 0.071 ms | 0.073 ms | 0.085 ms |

Throughput averaged 60.002 FPS. Managed render-thread allocation was 53,056
bytes per frame (31,833,600 bytes across the 600 sampled frames). The managed
heap was 2,662,664 bytes, working set 178,503,680 bytes, private memory
232,062,976 bytes, estimated device-local heap usage 126,136,320 bytes, swapchain
payload 24,883,200 bytes and depth allocation 8,847,360 bytes. The validation
layer was unavailable on the machine, so this timing run does not establish a
clean validation smoke result.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --benchmark-scene --seed 31
```

The N2.V run uses the same CPU, GPU, driver, OS, runtime, 1920×1080 framebuffer
and nominal 60 Hz FIFO display as the N0 baseline above. The static seed 31
overview draws one star, ten planets, ten orbit guides and one ring. It warms up
for 120 frames and samples 600 with validation off. GPU times span the graphics
frame, including its clears. Queue depth is one GPU submission in flight.

| Elapsed time | p50 | p95 | p99 |
| --- | ---: | ---: | ---: |
| Frame interval | 16.666 ms | 16.704 ms | 16.801 ms |
| CPU record/submit/present | 16.633 ms | 16.653 ms | 16.705 ms |
| GPU overview | 0.105 ms | 0.115 ms | 0.119 ms |

Average throughput was **60.00 FPS**. The frame median was within the 16.67 ms
budget for this workload, with p95 and p99 slightly above it. The render
thread allocated **0 managed bytes** during sampling. The managed heap was
1,135,968 bytes, working set 164,106,240 bytes, private memory 220,434,432 bytes
and estimated device-local heap usage 124,784,640 bytes. The swapchain color
payload was 24,883,200 bytes and the depth allocation was 8,847,360 bytes.
