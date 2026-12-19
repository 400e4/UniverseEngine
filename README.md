# UniverseEngine

Desktop-first C# engine for deterministic universe simulation and Vulkan rendering.
N0 provides the solution, headless foundations and a native presentation smoke test.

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
N0 desktop acceptance was verified on Windows. The default app clears and
presents a window until it closes. The authored startup settings are in
[desktop.v1.json](assets/config/desktop.v1.json).

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build
```

Install the Vulkan SDK validation layers for the automated smoke check.
If the layer is unpacked separately, set `VK_LAYER_PATH` to the folder containing
its manifest. The smoke check enables core and synchronization validation,
presents frames at two window sizes, and exits with a failure code for relevant
validation warnings or errors, timeout, or shutdown failure.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --smoke
```

For manual validation use `--validate`. For timing and memory collection at
1920×1080, see the [benchmark protocol and baseline](benchmarks/README.md).

## Project references

- [Architecture and roadmap](docs/ARCHITECTURE.md)
- [Architecture decisions](docs/adr/README.md)
- [Agent guidance by module and milestone](AGENTS.md)
- [G4.5.2 web reference status](reference/web/README.md)
