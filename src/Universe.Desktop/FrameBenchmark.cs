using System.Diagnostics;
using System.Text.Json;
using Universe.Rendering;

namespace Universe.Desktop;

internal sealed class FrameBenchmark
{
    public const int Width = 1920;
    public const int Height = 1080;
    private const int WarmupFrames = 120;
    private const int MeasuredFrames = 600;
    private readonly double[] _frameIntervals = new double[MeasuredFrames];
    private readonly double[] _cpu = new double[MeasuredFrames];
    private readonly double[] _gpu = new double[MeasuredFrames];
    private int _warmup;
    private int _samples;
    private int _swapchainGeneration;
    private long _previousFrame;
    private long _allocatedAtStart;
    private long _measuredManagedBytes;
    private ulong _presentationImagePayloadBytes;

    public bool Add(FrameTiming timing, int generation, uint width, uint height)
    {
        if (width != Width || height != Height)
            throw new InvalidOperationException($"Benchmark requires {Width}x{Height} framebuffer pixels, got {width}x{height}.");

        long now = Stopwatch.GetTimestamp();
        if (_warmup < WarmupFrames)
        {
            if (++_warmup == WarmupFrames)
            {
                _previousFrame = now;
                _allocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
                _swapchainGeneration = generation;
            }

            return false;
        }

        if (generation != _swapchainGeneration)
            throw new InvalidOperationException("The swapchain changed during the measurement.");

        _frameIntervals[_samples] = Stopwatch.GetElapsedTime(_previousFrame, now).TotalMilliseconds;
        _cpu[_samples] = timing.CpuRecordSubmitPresentMilliseconds;
        _gpu[_samples] = timing.GpuMilliseconds;
        _presentationImagePayloadBytes = timing.PresentationImagePayloadBytes;
        _previousFrame = now;
        if (++_samples != MeasuredFrames)
            return false;

        _measuredManagedBytes = GC.GetAllocatedBytesForCurrentThread() - _allocatedAtStart;
        return true;
    }

    public void Print(string device, bool validation, ulong? deviceLocalHeapUsageBytes, double? seed, ulong depthAllocationBytes)
    {
        using Process process = Process.GetCurrentProcess();
        var report = new
        {
            device,
            os = Environment.OSVersion.VersionString,
            runtime = Environment.Version.ToString(),
            width = Width,
            height = Height,
            presentMode = "FIFO",
            validation,
            workload = seed.HasValue ? "system overview" : "transfer clear",
            seed,
            warmupFrames = WarmupFrames,
            frames = MeasuredFrames,
            frameMilliseconds = Percentiles(_frameIntervals),
            cpuRecordSubmitPresentMilliseconds = Percentiles(_cpu),
            gpuMilliseconds = Percentiles(_gpu),
            averageFramesPerSecond = 1000 / _frameIntervals.Average(),
            managedRenderThreadBytes = _measuredManagedBytes,
            managedBytesPerFrame = (double)_measuredManagedBytes / MeasuredFrames,
            managedHeapBytes = GC.GetTotalMemory(false),
            workingSetBytes = process.WorkingSet64,
            privateBytes = process.PrivateMemorySize64,
            deviceLocalHeapUsageBytes,
            presentationImagePayloadBytes = _presentationImagePayloadBytes,
            depthAllocationBytes,
        };
        Console.WriteLine(JsonSerializer.Serialize(report));
    }

    private static object Percentiles(double[] samples)
    {
        Array.Sort(samples);
        return new { p50 = At(0.50), p95 = At(0.95), p99 = At(0.99) };

        double At(double percentile) => samples[(int)Math.Ceiling(percentile * samples.Length) - 1];
    }
}
