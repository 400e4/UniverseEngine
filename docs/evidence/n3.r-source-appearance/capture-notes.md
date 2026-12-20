# Capture notes

## Vulkan source-appearance presets

`vulkan-rocky.png`, `vulkan-icy.png`, and `vulkan-ocean.png` were captured from the Vulkan swapchain after 120 warmup frames on an NVIDIA GeForce GTX 1050. Each uses the existing orbit preview, source appearance mode, a 1280x720 window, seed 42 for the generated system, identity body-fixed orientation, and that generated system's primary light. The explicit body inputs are the presets already defined in `OverviewScene.SetSourceAppearancePreset`.

| Preset | Body seed | Radius | Temperature | Ice | Rotation | Tilt |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Rocky | 42 | 6,000 km | 288 K | 0.02 | 24 h | 23.4° |
| Icy | 14 | 4,200 km | 125 K | 0.82 | 30 h | 5° |
| Ocean | 31 | 6,500 km | 285 K | 0.35 | 19 h | 18° |

The shared orbit pose places the rocky body's camera 48,000 km from its center. The source HTML screenshot `html-source.png` is a seed-42 generated P1 at day 0 and zoom -0.5, with a 25,060 km camera distance. The HTML explorer does not expose the native preset descriptors, and its day-0 generated body orientation differs from the native identity orientation. The three Vulkan captures therefore document each native preset, but they are not matched HTML/Vulkan pairs. Do not present them as such. Matching the per-preset HTML body inputs, orientation, framing, and light remains open.

## Existing performance evidence and deferral

The controlled 1920x1080 regional profile on the GTX 1050 used 58 patches and 1,960 triangles after 60 warmup and 240 measured frames. Source mode 25 measured GPU p50/p95/p99 of 34.08/34.74/35.57 ms. Neutral mode 16 under the same workload measured 10.97/11.20/11.28 ms. Clip-volume gating reduced source-mode p50 from 48.77 ms to 34.08 ms, a 30.1% reduction. The remaining source cost comes from the humidity upwind field sample and two normal-offset field samples. Keep the source equations unchanged and defer further optimization and integration validation to N3.L/N3.9.

The older `vulkan-source.png` and `html-full.png` remain historical captures and are not part of the matched-preset set.
