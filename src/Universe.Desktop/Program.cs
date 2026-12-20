using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Universe.Core;
using Universe.Generation;
using Universe.Rendering;
using Universe.Rendering.Vulkan;
using Universe.Terrain;
using Universe.Diagnostics;
using Universe.Diagnostics.UI;

namespace Universe.Desktop;

internal static class Program
{
    private const string Usage = "Usage: Universe.Desktop [--morphology-version <1|2>] [--seed <integer>] [--mass <solar>] [--metallicity <dex>] [--disk-percent <percent>] [--lifetime <Myr>] [--population <procedural|manual>] [--view <overview|physical>] [--validate] [--smoke [--no-validation] | --benchmark | --benchmark-scene | --terrain-benchmark | --surface-gpu [--surface-gpu-count <count>]]";

    private static int Main(string[] args)
    {
        if (args.Contains("--help"))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        bool smoke = false, benchmark = false, benchmarkScene = false, terrainBenchmark = false, validation = false, noValidation = false, surfaceGpu = false, diagnosticsUi = false;
        int surfaceGpuCount = 4096, morphologyVersion = 2;
        long seed = (long)OverviewScene.DefaultSeed;
        double massSolar = 1, metallicity = 0, diskPercent = 3, lifetimeMyr = 3;
        bool automatic = true;
        OverviewScaleMode scaleMode = OverviewScaleMode.Compressed;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--smoke": smoke = true; break;
                case "--benchmark": benchmark = true; break;
                case "--benchmark-scene": benchmarkScene = true; break;
                case "--terrain-benchmark": terrainBenchmark = true; break;
                case "--surface-gpu": surfaceGpu = true; break;
                case "--morphology-version" when i+1<args.Length && args[i+1] is "1" or "2": morphologyVersion=int.Parse(args[++i],CultureInfo.InvariantCulture); break;
                case "--diagnostics-ui": diagnosticsUi = true; break;
                case "--surface-gpu-count" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int batch) && batch is >= 256 and <= 65536:
                    surfaceGpuCount = batch; i++; break;
                case "--validate": validation = true; break;
                case "--no-validation": noValidation = true; break;
                case "--seed" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out long parsed) && Math.Abs((double)parsed) <= 9007199254740991:
                    seed = parsed;
                    i++;
                    break;
                case "--mass" when ReadDouble(args, ref i, out double mass): massSolar = mass; break;
                case "--metallicity" when ReadDouble(args, ref i, out double iron): metallicity = iron; break;
                case "--disk-percent" when ReadDouble(args, ref i, out double disk): diskPercent = disk; break;
                case "--lifetime" when ReadDouble(args, ref i, out double life): lifetimeMyr = life; break;
                case "--population" when i + 1 < args.Length && args[i + 1] is "procedural" or "manual":
                    automatic = args[++i] == "procedural";
                    break;
                case "--view" when i + 1 < args.Length && args[i + 1] is "overview" or "physical":
                    scaleMode = args[++i] == "physical" ? OverviewScaleMode.Physical : OverviewScaleMode.Compressed;
                    break;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        if (massSolar is < .08 or > 60 || metallicity is < -2.5 or > .7
            || diskPercent is < .1 or > 10 || lifetimeMyr is < .5 or > 10)
        {
            Console.Error.WriteLine("Invalid generation settings. Mass must be 0.08–60 solar, metallicity −2.5–0.7 dex, disk 0.1–10%, and lifetime 0.5–10 Myr.");
            return 2;
        }
        int benchmarkModes=(benchmark?1:0)+(benchmarkScene?1:0)+(terrainBenchmark?1:0)+(surfaceGpu?1:0);
        if ((smoke && benchmarkModes>0) || benchmarkModes>1)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var input = new StellarGenerationInput(seed, automatic, massSolar * StellarUnits.SolarMassKg,
                metallicity, diskPercent, lifetimeMyr * StellarUnits.MyrSeconds);
            var overview = (benchmark && !terrainBenchmark) || surfaceGpu ? null : OverviewScene.Create(input);
            return Run(smoke, benchmark || benchmarkScene || terrainBenchmark, validation || (smoke && !noValidation), overview, scaleMode, surfaceGpu, surfaceGpu || diagnosticsUi, surfaceGpuCount, terrainBenchmark, diagnosticsUi, morphologyVersion);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static bool ReadDouble(string[] args, ref int index, out double value)
    {
        value = 0;
        if (index + 1 >= args.Length || !double.TryParse(args[index + 1], NumberStyles.Float,
                CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)) return false;
        index++;
        return true;
    }

    private static int Run(bool smoke, bool benchmark, bool validation, OverviewSceneModel? overview,
        OverviewScaleMode scaleMode, bool surfaceGpu, bool surfaceCompute, int surfaceGpuCount, bool terrainBenchmark, bool diagnosticsEnabled, int morphologyVersion)
    {
        DesktopSettings settings = DesktopSettings.Load();
        var options = WindowOptions.DefaultVulkan;
        options.Title = "UniverseEngine";
        options.Size = benchmark ? new(FrameBenchmark.Width, FrameBenchmark.Height) : new(settings.Width, settings.Height);
        options.UpdatesPerSecond = 0;
        options.FramesPerSecond = 0;
        if (benchmark)
            options.WindowBorder = WindowBorder.Hidden;

        using IWindow window = Window.Create(options);
        VulkanRenderer? renderer = null;
        OverviewControls? controls = null;
        DiagnosticsUi? diagnosticsUi = diagnosticsEnabled ? new DiagnosticsUi() : null;
        var uiFrameHistory = new BoundedDiagnosticHistory<double>(180);
        var uiClock = Stopwatch.StartNew();
        TimeSpan uiPrevious = TimeSpan.Zero;
        FrameTiming? latestUiTiming = null;
        ulong? latestUiHeapBytes = null;
        int uiMetricsFrame = 0;
        IReadOnlyList<DiagnosticField> inspectedFields = [];
        SurfaceInspection? inspectedSurface = null;
        SurfaceDescriptor? inspectedDescriptor = null;
        StableId? inspectedBodyId = null;
        FrameBenchmark? measurements = benchmark && !terrainBenchmark ? new() : null;
        TerrainBenchmark? terrainMeasurements=terrainBenchmark?new():null;
        bool completed = false;
        int presentedFrames = 0;
        int resizedFrames = 0;
        (uint Width, uint Height) initialExtent = default;
        var deadline = Stopwatch.StartNew();

        window.Load += () =>
        {
            renderer = new VulkanRenderer(window.VkSurface ?? throw new InvalidOperationException("GLFW did not create a Vulkan surface."),
                validation, overview is not null, surfaceCompute);
            renderer.TerrainMorphologyVersion=morphologyVersion;
            Console.WriteLine($"Vulkan device: {renderer.DeviceName}. Validation enabled: {validation}.");
            if (surfaceGpu)
            {
                RunSurfaceGpuValidation(renderer, surfaceGpuCount);
                completed = true;
                window.Close();
                return;
            }
            if (overview is not null)
            {
                controls = diagnosticsUi is null ? new OverviewControls(window, overview, scaleMode)
                    : new OverviewControls(window, overview, scaleMode, diagnosticsUi);
                if(terrainBenchmark) controls.BeginTerrainBenchmark();
                var c = overview.Configuration;
                Console.WriteLine(FormattableString.Invariant(
                    $"Generated seed {c.Seed}: {overview.GeneratedSystem.Intrinsic.Planets.Length} planets, {overview.GeneratedSystem.Planets.Sum(p => p.Satellites.Moons.Length)} moons, {overview.Multiplicity}. Effective input: {c.StellarMassSolar:G4} solar masses, [Fe/H] {c.MetallicityDex:G3}, disk {c.DiskPercent:G3}%, lifetime {c.DiskLifetimeMyr:G3} Myr, {c.Population}."));
                Console.WriteLine("Drag left/right-click to orbit or pan; wheel zooms. Tab selects; F focuses; T tracks; Space pauses; -/= changes time scale; Left/Right seeks one day; R resets time; M toggles physical/compressed view; Home resets time and camera; Esc closes.");
            }
        };

        window.Render += _ =>
        {
            if ((smoke || benchmark) && deadline.Elapsed > TimeSpan.FromSeconds(60))
                throw new TimeoutException("Timed out waiting for the Vulkan run to complete.");

            VulkanRenderer backend = renderer!;
            if(terrainMeasurements is { Complete:false })
                controls!.SetTerrainBenchmarkPose(terrainMeasurements.Phase,0);
            Vector2D<int> size = window.FramebufferSize;
            OverviewFrame? renderFrame = controls?.Frame;
            DiagnosticsUiFrame? uiPacket = null;
            if (diagnosticsUi is not null && controls is not null && renderFrame is { } current)
            {
                OverviewBody selectedBody = current.System.Bodies.Single(b => b.Id == current.SelectedId);
                if (inspectedBodyId != selectedBody.Id)
                {
                    inspectedBodyId = selectedBody.Id;
                    inspectedSurface = null;
                    inspectedDescriptor = null;
                    inspectedFields = selectedBody.Surface is null
                        ? [new("surface", DiagnosticAvailability.Unavailable, null, "Selected stellar body has no planetary surface descriptor.")]
                        : selectedBody.Surface.Value.IsGasBody
                            ? [new("solidTerrain", DiagnosticAvailability.Unavailable, null, "Gas bodies have no solid surface geography."),
                               new("atmosphere", DiagnosticAvailability.Unavailable, null, "Atmosphere work belongs to N4.")]
                            : [];
                }
                var logical = window.Size;
                TimeSpan now = uiClock.Elapsed;
                float delta = (float)Math.Max(.001, (now - uiPrevious).TotalSeconds);
                uiPrevious = now;
                uiPacket = diagnosticsUi.BuildFrame(Math.Max(1, logical.X), Math.Max(1, logical.Y),
                    (float)size.X / Math.Max(1, logical.X), (float)size.Y / Math.Max(1, logical.Y),
                    delta, controls.UiInput(), current.IsPaused, current.System.Bodies.Select(b => $"{b.Key} · {b.Label}").ToArray(),
                    selectedBody.Key,
                    DescribeSelectedBody(selectedBody, current.System.Configuration, backend.DeviceName),
                    inspectedFields, uiFrameHistory.Snapshot().ToArray(), diagnosticsUi.DiagnosticsEnabled,
                    current.System.Configuration,
                    FormattableString.Invariant($"CPU record/submit/present {(latestUiTiming?.CpuRecordSubmitPresentMilliseconds.ToString("F2") ?? "unavailable")} ms · GPU {(latestUiTiming?.GpuMilliseconds.ToString("F2") ?? "unavailable")} ms\npatches {controls.TerrainPatchCount} · triangles {controls.TerrainTriangleCount} · selector queue depth unavailable · residency unavailable\nGPU heap {(latestUiHeapBytes is { } heap ? $"{heap / 1048576.0:F1} MiB" : "unavailable")} · upload bytes {backend.OverviewSurfaceUploadBytes + backend.OverviewPatchUploadBytes}"));
                if (diagnosticsUi.ConsumeSelectedBody() is { } selectedKey) controls.SelectBody(selectedKey);
                if (diagnosticsUi.ConsumePausedRequest() is { } paused) controls.SetPaused(paused);
                if (diagnosticsUi.ConsumeSeedRequest() is { } requestedSeed) controls.ApplySeed(requestedSeed);
                if (diagnosticsUi.ConsumeConfigurationRequest() is { } requestedConfig)
                    diagnosticsUi.SetStatus(controls.ApplyConfiguration(requestedConfig)
                        ? $"Generated reproducible seed {requestedConfig.Seed}." : "Override rejected: input is outside the supported generation ranges.");
                controls.SetTerrainDebugMode(diagnosticsUi.TerrainDebugMode, diagnosticsUi.TerrainDebugEnabled);
                backend.TerrainMorphologyVersion=diagnosticsUi.MorphologyVersion;
                if (diagnosticsUi.ConsumeCoordinateRequest() is { } coordinate)
                {
                    if (selectedBody.Surface is { } selectedSurface)
                    {
                        inspectedDescriptor = CreateSurfaceDescriptor(selectedSurface) with { FieldVersion=diagnosticsUi.MorphologyVersion };
                        if (GeographicCoordinate.TryParse(coordinate.Latitude, coordinate.Longitude, out var geographic))
                        {
                            inspectedSurface = PlanetaryInspector.Inspect(inspectedDescriptor, geographic.Direction,
                                PlanetaryInspector.ResolveVisiblePatch(geographic.Direction, current.TerrainPatches.IsDefault ? [] : current.TerrainPatches));
                            inspectedSurface=PlanetaryInspector.WithElevationDistribution(inspectedSurface,inspectedDescriptor);
                            inspectedFields = inspectedSurface.Fields;
                        }
                        else { inspectedSurface = null; inspectedFields = []; }
                    }
                    else diagnosticsUi.SetStatus(selectedBody.IsStar
                        ? "Stellar body selected; planetary surface sampling is unavailable."
                        : "Gas body selected; solid-terrain sampling is unavailable.");
                }
                if (diagnosticsUi.ConsumeGpuCompareRequest())
                {
                    if (inspectedSurface?.CpuSample is not null && inspectedDescriptor is { } descriptor)
                    {
                        var gpuQuery = new VulkanRenderer.SurfaceGpuQuery(PackSurfaceDescriptor(descriptor), inspectedSurface.BodyFixedDirection);
                        var gpu = backend.QuerySurfaceGpu([gpuQuery])[0].Sample;
                        inspectedSurface = PlanetaryInspector.WithGpuComparison(inspectedSurface, new SurfaceSample(
                            gpu.WarpX,gpu.WarpY,gpu.WarpZ,gpu.Edge,gpu.Land,gpu.Continental,gpu.Upland,gpu.Mountain,
                            gpu.Drainage,gpu.Ridge,gpu.Fine,gpu.Province,gpu.CoastNoise,gpu.BaseHeight,gpu.Craters,
                            gpu.HeightFraction,gpu.ElevationM,gpu.TemperatureK,gpu.OceanMask,gpu.MacroRelief,gpu.BasinRelief,gpu.ChainRelief), descriptor.RadiusM * 2e-5);
                        inspectedFields = inspectedSurface.Fields.Concat([new DiagnosticField("gpuElevationErrorM",
                            DiagnosticAvailability.Available, inspectedSurface.GpuAbsoluteElevationErrorM)]).Concat(
                            inspectedSurface.GpuAbsoluteErrors ?? []).ToArray();
                    }
                    else diagnosticsUi.SetStatus("Run a valid solid-body CPU surface query before GPU comparison.");
                }
            }
            FrameTiming? timing = backend.Render((uint)Math.Max(0, size.X), (uint)Math.Max(0, size.Y), renderFrame, uiPacket);
            if (timing is not { } frame)
                return;
            if (diagnosticsUi is not null)
            {
                latestUiTiming = frame;
                if (diagnosticsUi.DiagnosticsEnabled) uiFrameHistory.Add(frame.CpuRecordSubmitPresentMilliseconds);
                if (++uiMetricsFrame % 30 == 0) latestUiHeapBytes = backend.ReadDeviceLocalHeapUsageBytes();
                if (diagnosticsUi.ConsumeExportRequest() && controls is not null && renderFrame is { } exportFrame)
                {
                    OverviewBody body = exportFrame.System.Bodies.Single(b => b.Id == exportFrame.SelectedId);
                    string path = Path.Combine(Environment.CurrentDirectory,
                        $"diagnostic-case-{exportFrame.System.Configuration.Seed}-{body.Key}.json");
                    var sample = inspectedSurface;
                    var export = new DiagnosticExport(1, Environment.GetEnvironmentVariable("GIT_COMMIT"),
                        exportFrame.System.Configuration, body.Id, body.Key, body.Surface?.IsGasBody ?? false,
                        body.RadiusM, sample?.Coordinate.LatitudeRadians * (180 / Math.PI),
                        sample?.Coordinate.LongitudeRadians * (180 / Math.PI), sample?.CpuSample, sample?.GpuSample,
                        sample?.GpuAbsoluteElevationErrorM, exportFrame.Camera,
                        exportFrame.TerrainPatches.IsDefaultOrEmpty ? null : exportFrame.TerrainPatches.Min(p => p.Level),
                        exportFrame.TerrainPatches.IsDefaultOrEmpty ? null : exportFrame.TerrainPatches.Max(p => p.Level),
                        controls.TerrainPatchCount, controls.TerrainTriangleCount, frame.CpuRecordSubmitPresentMilliseconds,
                        backend.DeviceName, $"driverVersion={backend.DriverVersion}; framebuffer={size.X}x{size.Y}; scale={exportFrame.System.ScaleMode}",
                        sample?.GpuAbsoluteErrors, inspectedDescriptor ?? (body.Surface is { } surface ? CreateSurfaceDescriptor(surface) with { FieldVersion=diagnosticsUi.MorphologyVersion } : null), sample?.Fields);
                    File.WriteAllText(path, DiagnosticJson.Serialize(export));
                    diagnosticsUi.SetStatus($"Exported {path}");
                }
            }
            if (controls is { TerrainDiagnostic: true } && presentedFrames++ % 30 == 0)
            {
                ulong gpuBytes=backend.ReadDeviceLocalHeapUsageBytes()??0;
                controls.ReportTerrainPerformance(frame.CpuRecordSubmitPresentMilliseconds,frame.GpuMilliseconds,
                    gpuBytes,backend.OverviewSurfaceUploadBytes+backend.OverviewPatchUploadBytes);
                Console.WriteLine(FormattableString.Invariant($"terrain frame: CPU {frame.CpuRecordSubmitPresentMilliseconds:F3} ms, GPU {frame.GpuMilliseconds:F3} ms, GPU heap {gpuBytes} B, persistent uploads {backend.OverviewSurfaceUploadBytes+backend.OverviewPatchUploadBytes} B"));
            }

            if (smoke)
            {
                if (++presentedFrames == 1)
                {
                    initialExtent = (backend.Width, backend.Height);
                    Console.WriteLine($"Initial framebuffer: {initialExtent.Width}x{initialExtent.Height}.");
                }

                if (presentedFrames == 12)
                    window.Size = new(settings.SmokeResizeWidth, settings.SmokeResizeHeight);

                if (presentedFrames > 12 && backend.SwapchainGeneration > 1 && (backend.Width, backend.Height) != initialExtent
                    && ++resizedFrames == 24)
                {
                    Console.WriteLine($"Resized framebuffer: {backend.Width}x{backend.Height}. Swapchain generation: {backend.SwapchainGeneration}.");
                    Console.WriteLine($"Presented {presentedFrames} frames, including {resizedFrames} at the resized extent.");
                    completed = true;
                    window.Close();
                }
            }

            if (measurements?.Add(frame, backend.SwapchainGeneration, backend.Width, backend.Height) == true)
            {
                measurements.Print(backend.DeviceName, validation, backend.ReadDeviceLocalHeapUsageBytes(),
                    overview?.Configuration.Seed, backend.OverviewDepthAllocationBytes);
                completed = true;
                window.Close();
            }
            if(terrainMeasurements is { Complete:false } terrainRun)
            {
                ulong heap=backend.ReadDeviceLocalHeapUsageBytes()??0;
                if(terrainRun.Add(frame,controls!.TerrainPatchCount,controls.TerrainTriangleCount,heap,
                    backend.OverviewSurfaceUploadBytes+backend.OverviewPatchUploadBytes))
                {completed=true;window.Close();}
            }
        };

        try
        {
            // Run the loop explicitly so the surface is destroyed before the native window.
            window.Initialize();
            window.Run(() =>
            {
                window.DoEvents();
                if (!benchmark && !smoke && !window.IsClosing)
                    controls?.Poll();
                if (window.IsClosing)
                    return;
                window.DoRender();
            });
        }
        finally
        {
            try { controls?.Dispose(); }
            finally
            {
                try { renderer?.Dispose(); }
                finally { diagnosticsUi?.Dispose(); }
            }
        }

        if (renderer is null || !renderer.ShutdownSucceeded || ((smoke || benchmark || surfaceGpu) && !completed) || renderer.ValidationMessages != 0)
        {
            Console.Error.WriteLine($"Vulkan run failed. Validation warnings/errors: {renderer?.ValidationMessages ?? 0}.");
            return 1;
        }

        Console.WriteLine($"Clean Vulkan shutdown. Validation warnings/errors: {renderer.ValidationMessages}.");
        return 0;
    }

    private static void RunSurfaceGpuValidation(VulkanRenderer renderer, int stressCount)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "surface-fixtures.v1.json")));
        var fieldStats = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        var sourceStats = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        var worstCases = new Dictionary<string, (double Error, object Probe)>(StringComparer.Ordinal);
        var bodyElevationErrors = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        var tolerances = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["warpX"] = 2e-6, ["warpY"] = 2e-6, ["warpZ"] = 2e-6,
            ["edge"] = 2e-5, ["land"] = 2e-5, ["continental"] = 2e-5, ["upland"] = 2e-5,
            ["mountain"] = 2e-5, ["drainage"] = 2e-5, ["ridge"] = 2e-5, ["fine"] = 2e-5,
            ["province"] = 2e-5, ["coastNoise"] = 2e-5, ["base"] = 2e-5, ["craters"] = 2e-5,
            ["height"] = 2e-5, ["elevationM"] = 120, ["temperatureK"] = 2e-3, ["oceanMask"] = 2e-5,
            ["macroRelief"] = 2e-5, ["basinRelief"] = 2e-5, ["chainRelief"] = 2e-5,
        };
        var cases = new List<object>();
        var failures = new List<object>();
        int sampleTotal = 0, toleranceFailures = 0, sourceToleranceFailures = 0, discreteMismatches = 0;
        bool repeatedDeterministic = true, reversedBatchStable = true;
        bool bufferBoundariesStable = true;
        var fixtureRows = fixture.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        foreach (var row in fixtureRows)
        {
            var body = row.GetProperty("body"); var visual = row.GetProperty("visual");
            int seed = body.GetProperty("seed").GetInt32();
            string bodyId = body.GetProperty("id").GetString()!;
            var descriptor = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(
                new StableId((ulong)(seed + 1001)), seed, body.GetProperty("kind").GetString() == "gas",
                body.GetProperty("massEarth").GetDouble(), body.GetProperty("gasFraction").GetDouble(),
                body.GetProperty("iceFraction").GetDouble(), body.GetProperty("radiusKm").GetDouble() * 1000,
                body.GetProperty("temperatureK").GetDouble(), body.GetProperty("rotationHours").GetDouble(),
                body.GetProperty("tiltDegrees").GetDouble() * Math.PI / 180, visual.GetProperty("climateLocked").GetDouble() != 0));
            descriptor = descriptor with { FieldVersion = SurfaceDescriptor.LegacyFieldVersion };

            var queries = new List<VulkanRenderer.SurfaceGpuQuery>();
            var labels = new List<string>();
            var sourceExpectations = new List<JsonElement?>();
            foreach (var sample in row.GetProperty("samples").EnumerateArray())
            {
                var q = sample.GetProperty("point").GetProperty("q");
                var direction = new Vector3d(q[0].GetDouble(), q[1].GetDouble(), q[2].GetDouble());
                queries.Add(new(Pack(descriptor), direction));
                labels.Add(sample.GetProperty("point").GetProperty("id").GetString()!);
                sourceExpectations.Add(sample.GetProperty("output"));
            }
            // Fibonacci sphere stress samples plus explicit geographic edge cases in the archived fixture.
            for (int i = 0; i < 256; i++)
            {
                double y = 1 - 2 * (i + 0.5) / 256, radial = Math.Sqrt(1 - y * y), phi = i * Math.PI * (3 - Math.Sqrt(5));
                queries.Add(new(Pack(descriptor), new(Math.Cos(phi) * radial, y, Math.Sin(phi) * radial)));
                labels.Add($"fibonacci-{i:D3}"); sourceExpectations.Add(null);
            }
            uint state = unchecked((uint)descriptor.Seed) ^ 0x9e3779b9u;
            uint NextRandom() { state ^= state << 13; state ^= state >> 17; state ^= state << 5; return state; }
            for (int i = 0; i < 256; i++)
            {
                double y = 2 * (NextRandom() / 4294967296.0) - 1, phi = 2 * Math.PI * (NextRandom() / 4294967296.0), radial = Math.Sqrt(1 - y * y);
                queries.Add(new(Pack(descriptor), new(Math.Cos(phi) * radial, y, Math.Sin(phi) * radial)));
                labels.Add($"random-xorshift-{i:D3}"); sourceExpectations.Add(null);
            }
            // Deterministic CPU search chooses difficult edge, coast and crater samples from a uniform pool.
            var targets = new List<(Vector3d Direction, SurfaceSample Sample)>();
            for (int i = 0; i < 1024; i++)
            {
                double y = 2 * (NextRandom() / 4294967296.0) - 1, phi = 2 * Math.PI * (NextRandom() / 4294967296.0), radial = Math.Sqrt(1 - y * y);
                var q = new Vector3d(Math.Cos(phi) * radial, y, Math.Sin(phi) * radial);
                targets.Add((q, PlanetarySurface.EvaluateAppearanceField(descriptor, q)));
            }
            var selectedTargets = new[]
            {
                (
                Label: "target-high-gradient",
                Probe: targets.MaxBy(x => x.Sample.Edge),
                Score: targets.Max(x => x.Sample.Edge)
                ),
                (
                Label: "target-coast",
                Probe: targets.MinBy(x => Math.Abs(x.Sample.Land)),
                Score: targets.Min(x => Math.Abs(x.Sample.Land))
                ),
                (
                Label: "target-crater",
                Probe: targets.MaxBy(x => Math.Abs(x.Sample.Craters)),
                Score: targets.Max(x => Math.Abs(x.Sample.Craters))
                ),
            };
            foreach (var target in selectedTargets)
            {
                queries.Add(new(Pack(descriptor), target.Probe.Direction));
                labels.Add($"{target.Label}({target.Score:R})"); sourceExpectations.Add(null);
            }
            var batch = queries.ToArray();
            var gpu = renderer.QuerySurfaceGpu(batch);
            sampleTotal += gpu.Length;
            var reverseQueries = batch.Reverse().ToArray();
            var reversed = renderer.QuerySurfaceGpu(reverseQueries);
            var repeated = renderer.QuerySurfaceGpu(batch.AsSpan(0, Math.Min(batch.Length, 16)));
            for (int i = 0; i < repeated.Length; i++) repeatedDeterministic &= gpu[i].Sample.Equals(repeated[i].Sample);
            for (int i = 0; i < reversed.Length; i++) reversedBatchStable &= reversed[i].Sample.Equals(gpu[gpu.Length - i - 1].Sample);
            foreach (int boundaryCount in new[] { 1, 63, 64, 65 })
            {
                var edgeBatch = renderer.QuerySurfaceGpu(batch.AsSpan(0, boundaryCount));
                for (int i = 0; i < edgeBatch.Length; i++) bufferBoundariesStable &= edgeBatch[i].Sample.Equals(gpu[i].Sample);
            }

            for (int i = 0; i < batch.Length; i++)
            {
                var cpu = PlanetarySurface.EvaluateAppearanceField(descriptor, batch[i].Direction, batch[i].Season);
                var actual = gpu[i].Sample;
                double[] a = GpuValues(actual), c = Values(cpu);
                if (!bodyElevationErrors.TryGetValue(bodyId, out var bodyElevations)) bodyElevationErrors[bodyId] = bodyElevations = [];
                bodyElevations.Add(Math.Abs(actual.ElevationM - cpu.ElevationM));
                string[] names = GetFieldNames();
                for (int f = 0; f < names.Length; f++)
                {
                    double error = Math.Abs(a[f] - c[f]);
                    if (!fieldStats.TryGetValue(names[f], out var list)) fieldStats[names[f]] = list = [];
                    list.Add(error);
                    if (!worstCases.TryGetValue(names[f], out var previousWorst) || error > previousWorst.Error)
                        worstCases[names[f]] = (error, new { body = bodyId, inputSeed = seed, normalizedSeed = descriptor.Seed, radiusM = descriptor.RadiusM, point = labels[i], direction = batch[i].Direction, season = batch[i].Season, cpu = c[f], gpu = a[f] });
                    double fieldTolerance = names[f] == "elevationM" ? descriptor.RadiusM * tolerances["height"] : tolerances[names[f]];
                    if (error > fieldTolerance)
                    {
                        toleranceFailures++;
                        if (failures.Count < 25) failures.Add(new { body = bodyId, seed, point = labels[i], field = names[f], error, tolerance = fieldTolerance, cpu = c[f], gpu = a[f], cpuHeight = cpu.HeightFraction, gpuHeight = actual.HeightFraction, cpuBase = cpu.BaseHeight, gpuBase = actual.BaseHeight, cpuCraters = cpu.Craters, gpuCraters = actual.Craters, cpuEdge = cpu.Edge, gpuEdge = actual.Edge, cpuLand = cpu.Land, gpuLand = actual.Land, cpuContinental = cpu.Continental, gpuContinental = actual.Continental, cpuUpland = cpu.Upland, gpuUpland = actual.Upland, cpuMountain = cpu.Mountain, gpuMountain = actual.Mountain, cpuDrainage = cpu.Drainage, gpuDrainage = actual.Drainage, cpuRidge = cpu.Ridge, gpuRidge = actual.Ridge, cpuFine = cpu.Fine, gpuFine = actual.Fine, direction = batch[i].Direction });
                    }
                    if (sourceExpectations[i] is { } expected && i < row.GetProperty("samples").GetArrayLength())
                    {
                        string sourceName = names[f] switch { "warpX" => "warpX", "warpY" => "warpY", "warpZ" => "warpZ", "edge" => "edge", "land" => "land", "continental" => "continental", "upland" => "upland", "mountain" => "mountain", "drainage" => "drainage", "ridge" => "ridge", "fine" => "fine", "province" => "province", "coastNoise" => "coastNoise", "base" => "base", "craters" => "craters", "height" => "height", "temperatureK" => "temperature", "oceanMask" => "ocean", _ => "" };
                        if (sourceName.Length != 0)
                        {
                            double sourceError = Math.Abs(a[f] - expected.GetProperty(sourceName).GetDouble());
                            if (!sourceStats.TryGetValue(names[f], out var sourceList)) sourceStats[names[f]] = sourceList = [];
                            sourceList.Add(sourceError);
                            if (sourceError > fieldTolerance) sourceToleranceFailures++;
                        }
                    }
                }
                if ((cpu.OceanMask > 0) != (actual.OceanMask > 0)) discreteMismatches++;
            }
            cases.Add(new
            {
                body = bodyId, inputSeed = seed, normalizedSeed = descriptor.Seed, radiusM = descriptor.RadiusM,
                gasAppearance = descriptor.IsGasBody, directions = gpu.Length,
                targetedSamples = selectedTargets.Select(t => new { t.Label, t.Score, direction = t.Probe.Direction }),
            });
        }

        // Reuse the archived inputs, but evaluate the independently versioned v2 field.
        foreach (var row in fixtureRows)
        {
            var b = row.GetProperty("body"); var visual = row.GetProperty("visual");
            var d = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(new StableId(3500), b.GetProperty("seed").GetInt32(),
                b.GetProperty("kind").GetString() == "gas", b.GetProperty("massEarth").GetDouble(), b.GetProperty("gasFraction").GetDouble(),
                b.GetProperty("iceFraction").GetDouble(), b.GetProperty("radiusKm").GetDouble()*1000, b.GetProperty("temperatureK").GetDouble(),
                b.GetProperty("rotationHours").GetDouble(), b.GetProperty("tiltDegrees").GetDouble()*Math.PI/180, visual.GetProperty("climateLocked").GetDouble()!=0));
            var probes = row.GetProperty("samples").EnumerateArray().Select(x => x.GetProperty("point").GetProperty("q"))
                .Select(q => new Vector3d(q[0].GetDouble(),q[1].GetDouble(),q[2].GetDouble())).ToList();
            for (int i=0;i<512;i++) { double y=1-2*(i+.5)/512,r=Math.Sqrt(1-y*y),a=i*Math.PI*(3-Math.Sqrt(5)); probes.Add(new(r*Math.Cos(a),y,r*Math.Sin(a))); }
            var batch=probes.Select(q=>new VulkanRenderer.SurfaceGpuQuery(Pack(d),q)).ToArray();
            var result=renderer.QuerySurfaceGpu(batch);
            for(int i=0;i<batch.Length;i++) {
                var cpu=PlanetarySurface.EvaluateAppearanceField(d,batch[i].Direction); var c=Values(cpu);var g=GpuValues(result[i].Sample);var names=GetFieldNames();
                for(int f=0;f<names.Length;f++) { double error=Math.Abs(c[f]-g[f]); double tol=names[f]=="elevationM"?d.RadiusM*2e-5:tolerances[names[f]];
                    if(error>tol) { toleranceFailures++; if(failures.Count<25) failures.Add(new { version=2,seed=d.Seed,body=b.GetProperty("id").GetString(),direction=batch[i].Direction,field=names[f],error,tolerance=tol,cpu=c[f],gpu=g[f] }); }
                }
                if((cpu.OceanMask>0)!=(result[i].Sample.OceanMask>0)) discreteMismatches++;
            }
            sampleTotal+=batch.Length;
            cases.Add(new { version=2,body=b.GetProperty("id").GetString(),seed=d.Seed,directions=batch.Length });
        }

        // Exercise signed 32-bit hash seed boundaries in addition to the archived
        // normalization cases (-1, 99999 and 100000 -> 0).
        foreach (int boundarySeed in new[] { int.MinValue, int.MaxValue })
        {
            var descriptor = SurfaceDescriptor.Create(new StableId(unchecked((ulong)(long)boundarySeed)), 42,
                false, 6_000_000, 288, .2, .2, .2, .2, .2, .2, .2, 65, 42, 6.5, .7, 100, .4, false) with { Seed = boundarySeed };
            var queries = new VulkanRenderer.SurfaceGpuQuery[256];
            var labels = new string[queries.Length];
            for (int i = 0; i < queries.Length; i++)
            {
                double y = 1 - 2 * (i + 0.5) / queries.Length, radial = Math.Sqrt(1 - y * y), phi = i * Math.PI * (3 - Math.Sqrt(5));
                queries[i] = new(Pack(descriptor), new(Math.Cos(phi) * radial, y, Math.Sin(phi) * radial)); labels[i] = $"seed-boundary-{i:D3}";
            }
            var output = renderer.QuerySurfaceGpu(queries);
            var reversed = renderer.QuerySurfaceGpu(queries.Reverse().ToArray());
            var repeated = renderer.QuerySurfaceGpu(queries.AsSpan(0, 16));
            for (int i = 0; i < repeated.Length; i++) repeatedDeterministic &= output[i].Sample.Equals(repeated[i].Sample);
            for (int i = 0; i < reversed.Length; i++) reversedBatchStable &= reversed[i].Sample.Equals(output[output.Length - i - 1].Sample);
            sampleTotal += output.Length;
            for (int i = 0; i < output.Length; i++)
            {
                var cpu = PlanetarySurface.Query(descriptor, queries[i].Direction);
                double[] expected = Values(cpu), actual = GpuValues(output[i].Sample); string[] names = GetFieldNames();
                bodyElevationErrors.TryAdd($"seed-boundary-{boundarySeed}", []);
                bodyElevationErrors[$"seed-boundary-{boundarySeed}"].Add(Math.Abs(cpu.ElevationM - output[i].Sample.ElevationM));
                for (int f = 0; f < names.Length; f++)
                {
                    double error = Math.Abs(expected[f] - actual[f]);
                    if (!fieldStats.TryGetValue(names[f], out var list)) fieldStats[names[f]] = list = [];
                    list.Add(error);
                    if (!worstCases.TryGetValue(names[f], out var previousWorst) || error > previousWorst.Error)
                        worstCases[names[f]] = (error, new { body = $"seed-boundary-{boundarySeed}", inputSeed = boundarySeed, normalizedSeed = descriptor.Seed % 100000, radiusM = descriptor.RadiusM, point = labels[i], direction = queries[i].Direction, season = 0, cpu = expected[f], gpu = actual[f] });
                    double tol = names[f] == "elevationM" ? descriptor.RadiusM * tolerances["height"] : tolerances[names[f]];
                    if (error > tol) toleranceFailures++;
                }
                if ((cpu.OceanMask > 0) != (output[i].Sample.OceanMask > 0)) discreteMismatches++;
            }
            cases.Add(new { body = $"seed-boundary-{boundarySeed}", inputSeed = boundarySeed, normalizedSeed = descriptor.Seed % 100000, radiusM = descriptor.RadiusM, gasAppearance = false, directions = output.Length });
        }

        // Rejection paths and the hard device buffer bound are checked before any Vulkan allocation.
        var invalidDescriptor = SurfaceDescriptor.Create(new StableId(77), 42, false, 6e6, 288, .2, .2, .2, .2, .2, .2, .2, 65, 42, 6.5, .7, 100, .4, false);
        bool rejectedZero = false, rejectedNonFinite = false, rejectedNonFiniteSeason = false,
            rejectedDescriptor = false, rejectedVersion = false, rejectedOversize = false;
        bool emptyBatchAccepted = renderer.QuerySurfaceGpu([]).Length == 0;
        var invalidGpuDescriptor = Pack(invalidDescriptor);
        try { renderer.QuerySurfaceGpu([new(invalidGpuDescriptor, default)]); } catch (ArgumentOutOfRangeException) { rejectedZero = true; }
        try { renderer.QuerySurfaceGpu([new(invalidGpuDescriptor, new(double.NaN, 0, 1))]); } catch (ArgumentOutOfRangeException) { rejectedNonFinite = true; }
        try { renderer.QuerySurfaceGpu([new(invalidGpuDescriptor, new(0, 1, 0), double.NaN)]); } catch (ArgumentOutOfRangeException) { rejectedNonFiniteSeason = true; }
        try { renderer.QuerySurfaceGpu([new(invalidGpuDescriptor with { Water = double.NaN }, new(0, 1, 0))]); } catch (ArgumentOutOfRangeException) { rejectedDescriptor = true; }
        try { renderer.QuerySurfaceGpu([new(invalidGpuDescriptor with { FieldVersion = 99 }, new(0, 1, 0))]); } catch (NotSupportedException) { rejectedVersion = true; }
        try { renderer.QuerySurfaceGpu(new VulkanRenderer.SurfaceGpuQuery[65537]); } catch (ArgumentOutOfRangeException) { rejectedOversize = true; }

        var stressDescriptor = invalidDescriptor;
        var stressGpuDescriptor = Pack(stressDescriptor);
        var stress = new VulkanRenderer.SurfaceGpuQuery[stressCount];
        var stressDirections = new Vector3d[stressCount];
        for (int i = 0; i < stressCount; i++)
        {
            double y = 1 - 2 * (i + 0.5) / stressCount, radial = Math.Sqrt(1 - y * y), phi = i * Math.PI * (3 - Math.Sqrt(5));
            stressDirections[i] = new(Math.Cos(phi) * radial, y, Math.Sin(phi) * radial);
            stress[i] = new(stressGpuDescriptor, stressDirections[i]);
        }
        for (int i = 0; i < 2; i++) _ = renderer.QuerySurfaceGpu(stress);
        var timings = new List<(double Gpu, double EndToEnd)>();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            var result = renderer.QuerySurfaceGpu(stress);
            timings.Add((result[0].DispatchMilliseconds, result[0].EndToEndMilliseconds));
        }
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        var cpuWatch = Stopwatch.StartNew();
        foreach (var direction in stressDirections) _ = PlanetarySurface.Query(stressDescriptor, direction);
        double cpuMs = cpuWatch.Elapsed.TotalMilliseconds;
        double[] gpuTimes = timings.Select(x => x.Gpu).Order().ToArray(), e2eTimes = timings.Select(x => x.EndToEnd).Order().ToArray();
        using var process = Process.GetCurrentProcess();

        object Summarize(Dictionary<string, List<double>> stats) => stats.OrderBy(x => x.Key).ToDictionary(x => x.Key, x =>
        {
            double[] values = x.Value.Order().ToArray();
            return new { mean = values.Average(), p95 = Percentile(values, .95), p99 = Percentile(values, .99), max = values[^1], tolerance = x.Key == "elevationM" ? "2e-5 * body radius in metres" : tolerances[x.Key].ToString("G", CultureInfo.InvariantCulture) };
        });
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            run = "N3.2 Vulkan surface query parity", device = renderer.DeviceName, driver = renderer.DriverVersion,
            validationLayer = "unavailable; compute dispatch executed without validation layer",
            fieldVersion = SurfaceDescriptor.CurrentFieldVersion, bodyCases = cases, paritySamples = sampleTotal,
            cpuGpuErrors = Summarize(fieldStats), gpuArchivedSourceErrors = Summarize(sourceStats),
            elevationErrorsByBody = bodyElevationErrors.ToDictionary(x => x.Key, x =>
            {
                double[] values = x.Value.Order().ToArray();
                return new { mean = values.Average(), p95 = Percentile(values, .95), p99 = Percentile(values, .99), max = values[^1] };
            }),
            cpuGpuWorstCases = worstCases.ToDictionary(x => x.Key, x => x.Value.Probe),
            toleranceFailures, sourceToleranceFailures, discreteOceanPresenceMismatches = discreteMismatches,
            toleranceFailureExamples = failures,
            repeatedDispatchDeterministic = repeatedDeterministic, batchOrderStable = reversedBatchStable,
            bufferBoundariesStable, bufferBoundaryCounts = new[] { 0, 1, 63, 64, 65, 526 },
            inputChecks = new { rejectedZero, rejectedNonFinite, rejectedNonFiniteSeason, rejectedDescriptor, rejectedVersion, rejectedOversize, emptyBatchAccepted },
            stressBatch = new
            {
                count = stressCount, warmupDispatches = 2, measuredDispatches = timings.Count,
                dispatchMilliseconds = new { p50 = Percentile(gpuTimes, .50), p95 = Percentile(gpuTimes, .95), p99 = Percentile(gpuTimes, .99) },
                endToEndReadbackMilliseconds = new { p50 = Percentile(e2eTimes, .50), p95 = Percentile(e2eTimes, .95), p99 = Percentile(e2eTimes, .99) },
                gpuQueriesPerSecond = stressCount / (Percentile(gpuTimes, .50) / 1000),
                endToEndQueriesPerSecond = stressCount / (Percentile(e2eTimes, .50) / 1000), cpuBatchMilliseconds = cpuMs,
                serializedQueueDepth = 1, managedBytesPerDispatch = allocatedBytes / timings.Count,
                managedBytesPerQuery = allocatedBytes / (double)(stressCount * timings.Count),
                managedHeapBytes = GC.GetTotalMemory(false), workingSetBytes = process.WorkingSet64,
                privateBytes = process.PrivateMemorySize64, deviceLocalHeapUsageBytes = renderer.ReadDeviceLocalHeapUsageBytes(),
            },
        }, new JsonSerializerOptions { WriteIndented = true }));
        if (toleranceFailures != 0 || sourceToleranceFailures != 0 || discreteMismatches != 0 || !repeatedDeterministic || !reversedBatchStable || !bufferBoundariesStable || !rejectedZero || !rejectedNonFinite || !rejectedNonFiniteSeason || !rejectedDescriptor || !rejectedVersion || !rejectedOversize || !emptyBatchAccepted)
            throw new InvalidOperationException("N3.2 GPU parity acceptance failed; see field error and validation report above.");

        static VulkanRenderer.SurfaceGpuDescriptor Pack(SurfaceDescriptor d) => new(d.BodyId.Value, d.FieldVersion, d.Seed,
            d.IsGasBody, d.RadiusM, d.SurfaceTemperatureK, d.Water, d.Air, d.Geo, d.Age, d.Morph, d.Erosion,
            d.Volcanic, d.LatitudeCoolingK, d.SeasonAmplitudeK, d.LapseRateKPerKm, d.HeatTransport,
            d.TidalContrastK, d.ClimateTilt, d.ClimateLocked, d.ContinentRelief, d.CoastRoughness,
            d.MountainRelief, d.ValleyDepth, d.IceFraction);
        static double[] Values(SurfaceSample s) => [s.WarpX, s.WarpY, s.WarpZ, s.Edge, s.Land, s.Continental, s.Upland, s.Mountain, s.Drainage, s.Ridge, s.Fine, s.Province, s.CoastNoise, s.BaseHeight, s.Craters, s.HeightFraction, s.ElevationM, s.TemperatureK, s.OceanMask, s.MacroRelief, s.BasinRelief, s.ChainRelief];
        static double[] GpuValues(VulkanRenderer.SurfaceGpuSample s) => [s.WarpX, s.WarpY, s.WarpZ, s.Edge, s.Land, s.Continental, s.Upland, s.Mountain, s.Drainage, s.Ridge, s.Fine, s.Province, s.CoastNoise, s.BaseHeight, s.Craters, s.HeightFraction, s.ElevationM, s.TemperatureK, s.OceanMask, s.MacroRelief, s.BasinRelief, s.ChainRelief];
        static string[] GetFieldNames() => ["warpX", "warpY", "warpZ", "edge", "land", "continental", "upland", "mountain", "drainage", "ridge", "fine", "province", "coastNoise", "base", "craters", "height", "elevationM", "temperatureK", "oceanMask", "macroRelief", "basinRelief", "chainRelief"];
        static double Percentile(double[] values, double percentile) => values[Math.Clamp((int)Math.Ceiling(percentile * values.Length) - 1, 0, values.Length - 1)];
    }

    private static SurfaceDescriptor CreateSurfaceDescriptor(SurfaceRenderDescriptor d) => SurfaceDescriptor.Create(
        d.BodyId, d.Seed, d.IsGasBody, d.SeedRadiusTempWater.Y, d.SeedRadiusTempWater.Z, d.SeedRadiusTempWater.W,
        d.AirGeoAgeMorph.X, d.AirGeoAgeMorph.Y, d.AirGeoAgeMorph.Z, d.AirGeoAgeMorph.W,
        d.ErosionVolcanicLatitudeSeason.X, d.ErosionVolcanicLatitudeSeason.Y,
        d.ErosionVolcanicLatitudeSeason.Z, d.ErosionVolcanicLatitudeSeason.W,
        d.LapseHeatTidalTilt.X, d.LapseHeatTidalTilt.Y, d.LapseHeatTidalTilt.Z,
        d.LapseHeatTidalTilt.W, d.Locked != 0, d.ReliefCoastMountainValley.X,
        d.ReliefCoastMountainValley.Y, d.ReliefCoastMountainValley.Z, d.ReliefCoastMountainValley.W) with { IceFraction=d.IceFraction };

    private static string DescribeSelectedBody(OverviewBody body, OverviewConfiguration configuration, string device)
    {
        string kind = body.IsStar ? "stellar body" : body.Surface?.IsGasBody == true ? "gas body" : "solid body";
        string surface = body.Surface is { } d
            ? FormattableString.Invariant($"field seed {d.SeedRadiusTempWater.X:G0}, water {d.SeedRadiusTempWater.W:G4}, air {d.AirGeoAgeMorph.X:G4}, geo {d.AirGeoAgeMorph.Y:G4}, age {d.AirGeoAgeMorph.Z:G4}, morph {d.AirGeoAgeMorph.W:G4}")
            : "surface descriptor unavailable";
        return FormattableString.Invariant($"System seed {configuration.Seed}; mass {configuration.StellarMassSolar:G4} solar, [Fe/H] {configuration.MetallicityDex:G3}, disk {configuration.DiskPercent:G3}% / {configuration.DiskLifetimeMyr:G3} Myr · selected {body.Key} [{body.Id.Value:X16}] {body.Label} ({kind}) · mass {body.MassKg:G6} kg · radius {body.RadiusM:G6} m · temperature {body.TemperatureK:G5} K · orbit {body.OrbitM:G6} m · fixed frame {body.BodyFixedToWorld} · {surface} · {device}");
    }

    private static VulkanRenderer.SurfaceGpuDescriptor PackSurfaceDescriptor(SurfaceDescriptor d) => new(
        d.BodyId.Value, d.FieldVersion, d.Seed, d.IsGasBody, d.RadiusM, d.SurfaceTemperatureK, d.Water, d.Air,
        d.Geo, d.Age, d.Morph, d.Erosion, d.Volcanic, d.LatitudeCoolingK, d.SeasonAmplitudeK,
        d.LapseRateKPerKm, d.HeatTransport, d.TidalContrastK, d.ClimateTilt, d.ClimateLocked,
        d.ContinentRelief, d.CoastRoughness, d.MountainRelief, d.ValleyDepth, d.IceFraction);
}
