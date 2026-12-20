# UniverseEngine

Desktop-first C# engine for deterministic universe simulation and Vulkan rendering.
The native desktop shows the deterministic N1 planetary system in a Vulkan overview.

## Build and test

Install the .NET 10 SDK. Restore uses NuGet lock files. The build and headless tests
run without a window, Vulkan loader or physical GPU.

```sh
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore
```

## Run the desktop

Use a graphical session, a Vulkan 1.2 driver and an adapter with a queue family
that supports graphics, presentation and timestamps on the window surface.
The default view opens the procedural system for seed 42. Use `--seed`,
`--mass`, `--metallicity`, `--disk-percent`, `--lifetime`, `--population`, and
`--view` to choose generation inputs and presentation scale. See the
[overview guide](docs/SYSTEM-OVERVIEW.md) for argument ranges and controls.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build
dotnet run --project src/Universe.Desktop -c Release --no-build -- --seed 14
dotnet run --project src/Universe.Desktop -c Release --no-build -- --seed 42 --mass 1 --metallicity 0 --disk-percent 3 --lifetime 3 --population procedural --view overview
dotnet run --project src/Universe.Desktop -c Release --no-build -- --diagnostics-ui
```

Install the Vulkan SDK validation layers for the automated smoke check.
If the layer is unpacked separately, set `VK_LAYER_PATH` to the folder containing
its manifest. The smoke check enables core and synchronization validation,
presents frames at two window sizes, and exits with a failure code for relevant
validation warnings or errors, timeout, or shutdown failure.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --smoke
```

For manual validation use `--validate`. See the [overview guide](docs/SYSTEM-OVERVIEW.md)
for controls and display scale, and the [benchmark protocol](benchmarks/README.md)
for timing and memory collection at 1920×1080.

## Project references

- [Architecture and roadmap](docs/ARCHITECTURE.md)
- [Architecture decisions](docs/adr/README.md)
- [Agent guidance by module and milestone](AGENTS.md)
- [G4.5.2 web reference status](reference/web/README.md)
- [N1.5 end-to-end validation and reproduction](docs/N1.5-VALIDATION.md)
- [N2 orbital propagation and reference frames](docs/N2-ORBITAL-PROPAGATION.md)
- [N3.0 surface generation audit and source fixtures](docs/N3-SURFACE-AUDIT.md)
- [N3.1 CPU surface query](docs/N3.1-SURFACE-QUERY.md)
- [N3.2 Vulkan GPU surface query and parity results](docs/N3.2-GPU-SURFACE.md)
- [N3.D planetary inspector and Vulkan UI verification](docs/N3.D-INSPECTOR.md)
