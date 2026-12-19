using System.Diagnostics;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Universe.Rendering;
using Universe.Rendering.Vulkan;

namespace Universe.Desktop;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--help"))
        {
            Console.WriteLine("Usage: Universe.Desktop [--validate] [--smoke | --benchmark]");
            return 0;
        }

        bool smoke = args.Contains("--smoke");
        bool benchmark = args.Contains("--benchmark");
        if ((smoke && benchmark) || args.Any(arg => arg is not ("--smoke" or "--benchmark" or "--validate")))
        {
            Console.Error.WriteLine("Usage: Universe.Desktop [--validate] [--smoke | --benchmark]");
            return 2;
        }

        try
        {
            return Run(smoke, benchmark, smoke || args.Contains("--validate"));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int Run(bool smoke, bool benchmark, bool validation)
    {
        DesktopSettings settings = DesktopSettings.Load();
        var options = WindowOptions.DefaultVulkan;
        options.Title = "UniverseEngine N0";
        options.Size = benchmark ? new(FrameBenchmark.Width, FrameBenchmark.Height) : new(settings.Width, settings.Height);
        options.UpdatesPerSecond = 0;
        options.FramesPerSecond = 0;
        if (benchmark)
            options.WindowBorder = WindowBorder.Hidden;

        using IWindow window = Window.Create(options);
        VulkanRenderer? renderer = null;
        FrameBenchmark? measurements = benchmark ? new() : null;
        bool completed = false;
        int presentedFrames = 0;
        int resizedFrames = 0;
        (uint Width, uint Height) initialExtent = default;
        var deadline = Stopwatch.StartNew();

        window.Load += () =>
        {
            renderer = new VulkanRenderer(window.VkSurface ?? throw new InvalidOperationException("GLFW did not create a Vulkan surface."), validation);
            Console.WriteLine($"Vulkan device: {renderer.DeviceName}. Validation enabled: {validation}.");
        };

        window.Render += _ =>
        {
            if ((smoke || benchmark) && deadline.Elapsed > TimeSpan.FromSeconds(60))
                throw new TimeoutException("Timed out waiting for the Vulkan run to complete.");

            VulkanRenderer backend = renderer!;
            Vector2D<int> size = window.FramebufferSize;
            FrameTiming? timing = backend.Render((uint)Math.Max(0, size.X), (uint)Math.Max(0, size.Y));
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
                measurements.Print(backend.DeviceName, validation, backend.ReadDeviceLocalHeapUsageBytes());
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
                if (window.IsClosing)
                    return;
                window.DoRender();
            });
        }
        finally
        {
            renderer?.Dispose();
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
