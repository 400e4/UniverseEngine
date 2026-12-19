using System.Diagnostics;
using System.Globalization;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Universe.Rendering;
using Universe.Rendering.Vulkan;

namespace Universe.Desktop;

internal static class Program
{
    private const string Usage = "Usage: Universe.Desktop [--seed <integer>] [--validate] [--smoke | --benchmark | --benchmark-scene]";

    private static int Main(string[] args)
    {
        if (args.Contains("--help"))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        bool smoke = false, benchmark = false, benchmarkScene = false, validation = false;
        double seed = OverviewScene.DefaultSeed;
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
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        if ((smoke && (benchmark || benchmarkScene)) || (benchmark && benchmarkScene))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var overview = benchmark ? null : OverviewScene.Create(seed);
            return Run(smoke, benchmark || benchmarkScene, smoke || validation, overview);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int Run(bool smoke, bool benchmark, bool validation, SystemOverview? overview)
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
                controls = new OverviewControls(window, overview);
                Console.WriteLine(FormattableString.Invariant(
                    $"Overview seed {overview.Seed:R}: {overview.Bodies.Length - 1} planets, {overview.Bodies.Count(p => p.Ring.HasValue)} rings."));
                Console.WriteLine("Drag left to orbit, right to pan, wheel to zoom. Tab selects, F focuses, Home resets, Esc closes.");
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
                    overview?.Seed, backend.OverviewDepthAllocationBytes);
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
