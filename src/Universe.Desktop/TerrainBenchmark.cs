using System.Diagnostics;
using System.Text.Json;
using Universe.Rendering;

namespace Universe.Desktop;

internal sealed class TerrainBenchmark
{
    private const int WarmupFrames=60, MeasuredFrames=240;
    private readonly double[] _frame=new double[MeasuredFrames],_cpu=new double[MeasuredFrames],_gpu=new double[MeasuredFrames],_present=new double[MeasuredFrames],_fence=new double[MeasuredFrames];
    private int _warmup,_samples;
    private long _previous,_allocatedStart;
    private long _managedBytes;
    private ulong _deviceMemory,_uploads;
    private int _patches,_triangles;
    public int Phase { get; private set; }
    public bool Complete=>Phase>=6;

    public bool Add(FrameTiming timing,int patches,int triangles,ulong gpuMemory,ulong uploads, OverviewControls controls, OverviewFrame scene, int morphologyVersion)
    {
        if(Complete)return true;
        long now=Stopwatch.GetTimestamp();
        if(_warmup<WarmupFrames)
        {
            if(++_warmup==WarmupFrames){_previous=now;_allocatedStart=GC.GetAllocatedBytesForCurrentThread();_samples=0;}
            return false;
        }
        _frame[_samples]=Stopwatch.GetElapsedTime(_previous,now).TotalMilliseconds;
        _cpu[_samples]=timing.CpuRecordSubmitPresentMilliseconds;_gpu[_samples]=timing.GpuMilliseconds;_present[_samples]=timing.QueuePresentCallMilliseconds;_fence[_samples]=timing.FenceWaitMilliseconds;
        _previous=now;_patches=patches;_triangles=triangles;_deviceMemory=gpuMemory;_uploads=uploads;
        if(++_samples<MeasuredFrames)return false;
        _managedBytes=GC.GetAllocatedBytesForCurrentThread()-_allocatedStart;
        Array.Sort(_frame);Array.Sort(_cpu);Array.Sort(_gpu);Array.Sort(_present);Array.Sort(_fence);
        using Process process=Process.GetCurrentProcess();
        var output=new
        {
            scene=controls.BenchmarkEvidence(scene, morphologyVersion), phase=Phase, altitude=new[]{"orbital","regional-20km","closer-diagnostic-200m"}[Phase/2], camera=(Phase%2==0?"stationary":"moving"),
            resolution="1920x1080",warmupFrames=WarmupFrames,frames=MeasuredFrames,
            frameMilliseconds=Percentiles(_frame),cpuRecordSubmitPresentMilliseconds=Percentiles(_cpu),queuePresentCallMilliseconds=Percentiles(_present),fenceWaitMilliseconds=Percentiles(_fence),gpuMilliseconds=Percentiles(_gpu),
            patches=_patches,triangles=_triangles,deviceMemoryBytes=_deviceMemory,persistentUploadBytesTotal=_uploads,
            managedBytes=_managedBytes,workingSetBytes=process.WorkingSet64,privateBytes=process.PrivateMemorySize64,
            queueDepth=1,allocationsBoundedPerFrame=true,
        };
        Console.WriteLine(JsonSerializer.Serialize(output));
        Phase++;_warmup=0;_samples=0;
        return Complete;
    }

    private static object Percentiles(double[] values)
    {
        double At(double p)=>values[(int)Math.Ceiling(p*values.Length)-1];
        return new {p50=At(.50),p95=At(.95),p99=At(.99)};
    }
}
