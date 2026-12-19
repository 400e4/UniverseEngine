# N2.V native system overview

The default window shows canonical automatic seed 31, with the evolved host,
ten surviving planets and one ring. To choose an automatic system, pass a
signed exact-integer seed from −9,007,199,254,740,991 through 9,007,199,254,740,991.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --seed 14
dotnet run --project src/Universe.Desktop -c Release --no-build -- --smoke
```

| Control | Action |
| --- | --- |
| Left drag | Orbit the camera target |
| Right drag | Pan parallel to the image plane |
| Mouse wheel | Zoom toward or away from the target |
| Tab / Shift+Tab | Select the next / previous body |
| F | Focus on the selected body |
| Home | Restore the overview camera |
| Esc | Close the window |

The window title shows the selected body's classification, physical mass,
temperature and, for planets, semimajor axis. Planet IDs come from generation,
and the host marker has a stable seed-derived ID. Multiple systems use one
central marker for the applicable host. Empty systems show the host alone.
Warm orange marks rock-dominated giants or rocky planets, and cyan and blue
distinguish sub-Neptunes and volatile-rich composition. Lighting uses an
illustrative host direction and ambient fill.

Display distances are in illustrative units. For semimajor axis
`a` in AU, a guide starts at `6 + 4 log2(1 + 3a)` and is moved out as needed
to clear the previous displayed body and rings. The displayed planet radius is
`clamp(0.83 + 0.47 log2(1 + R/R⊕), 0.9, 2.6)`. The host has a separate
compressed radius. Ring edges retain their ratio to the displayed planet
radius. Angles are equally stepped by the golden angle in semimajor-axis order.
The orbital and ring planes are drawn flat, and layout stays static during
camera motion. Physical mass, radius, semimajor axis and temperature stay on
the snapshot. Moons, minor-body visualization, orbital propagation, terrain and
physical lighting are outside this view.

Desktop runs the existing planetary generator once. The secondary projection
provides rings and holds only bounded region metadata for minor bodies. The
backend-neutral overview contains no native handles. The Vulkan renderer
builds the sphere and annulus geometry in the vertex shader. It uses the
existing GLFW and Silk.NET Vulkan bindings with Vulkan 1.2, D32 depth attachment
support and FIFO presentation. Shader source is embedded and compiled at startup
with the pinned [Silk.NET Shaderc package](https://www.nuget.org/packages/Silk.NET.Shaderc/2.23.0).
Headless restore, build and tests need no loader, GPU or shader compiler process.
Install the [Khronos validation layer](https://github.com/KhronosGroup/Vulkan-ValidationLayers)
or set `VK_LAYER_PATH` to its manifest directory for `--smoke`.

The Windows native smoke exercised seeds 31 and 32 on a GeForce GTX 1050
with Khronos core and synchronization validation. Each run presented
36 frames across 1280×720 and 960×540 with zero validation warnings or errors.
The native window also showed the orbit guides, the ring and the focused
planet. The selection updated the title and Escape closed the window.
The [benchmark](../benchmarks/README.md) records timings and memory for seed 31.
