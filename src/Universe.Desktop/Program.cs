using System.Diagnostics;
using System.Globalization;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Universe.Generation;
using Universe.Rendering;
using Universe.Rendering.Vulkan;

namespace Universe.Desktop;

internal static class Program
{
    private const string Usage = "Usage: Universe.Desktop [--seed <integer>] [--mass <solar>] [--metallicity <dex>] [--disk-percent <percent>] [--lifetime <Myr>] [--population <procedural|manual>] [--view <overview|physical>] [--validate] [--smoke | --benchmark | --benchmark-scene]";

    private static int Main(string[] args)
    {
        if (args.Contains("--help"))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        bool smoke = false, benchmark = false, benchmarkScene = false, validation = false;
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
                case "--validate": validation = true; break;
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
        if ((smoke && (benchmark || benchmarkScene)) || (benchmark && benchmarkScene))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var input = new StellarGenerationInput(seed, automatic, massSolar * StellarUnits.SolarMassKg,
                metallicity, diskPercent, lifetimeMyr * StellarUnits.MyrSeconds);
            var overview = benchmark ? null : OverviewScene.Create(input);
            return Run(smoke, benchmark || benchmarkScene, smoke || validation, overview, scaleMode);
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
        OverviewScaleMode scaleMode)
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
        FrameBenchmark? measurements = benchmark ? new() : null;
        bool completed = false;
        int presentedFrames = 0;
        int resizedFrames = 0;
        (uint Width, uint Height) initialExtent = default;
        var deadline = Stopwatch.StartNew();

        window.Load += () =>
        {
            renderer = new VulkanRenderer(window.VkSurface ?? throw new InvalidOperationException("GLFW did not create a Vulkan surface."),
                validation, overview is not null);
            Console.WriteLine($"Vulkan device: {renderer.DeviceName}. Validation enabled: {validation}.");
            if (overview is not null)
            {
                controls = new OverviewControls(window, overview, scaleMode);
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
            Vector2D<int> size = window.FramebufferSize;
            FrameTiming? timing = backend.Render((uint)Math.Max(0, size.X), (uint)Math.Max(0, size.Y), controls?.Frame);
            if (timing is not { } frame)
                return;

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
            finally { renderer?.Dispose(); }
        }

        if (renderer is null || !renderer.ShutdownSucceeded || ((smoke || benchmark) && !completed) || renderer.ValidationMessages != 0)
        {
            Console.Error.WriteLine($"Vulkan run failed. Validation warnings/errors: {renderer?.ValidationMessages ?? 0}.");
            return 1;
        }

        Console.WriteLine($"Clean Vulkan shutdown. Validation warnings/errors: {renderer.ValidationMessages}.");
        return 0;
    }
}
