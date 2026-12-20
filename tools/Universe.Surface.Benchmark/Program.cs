using System.Diagnostics;
using System.Runtime.InteropServices;
using Universe.Core;
using Universe.Terrain;

if (args.Length==2 && args[0]=="--write-morphology-fixtures")
{
    var cases = new List<object>();
    foreach(int seed in new[]{-1,0,14,31,42,99999,100000})
    foreach(double radius in new[]{250_000d,1_700_000d,6_000_000d})
    {
        var body=new SurfaceBodyProperties(new StableId(35),seed,false,1,0,.02,radius,288,24,.4,false);
        var d=SurfaceDescriptor.FromBody(body);
        Vector3d[] fixtureDirections=[new(0,1,0),new(0,-1,0),new(1,0,1),new(-1,0,-1),new(1,1,1),new(0,0,1)];
        cases.Add(new { body, descriptor=d, samples=fixtureDirections.Select(q=>new { direction=q, sample=PlanetarySurface.Query(d,q) }).ToArray() });
    }
    File.WriteAllText(args[1],System.Text.Json.JsonSerializer.Serialize(new { schemaVersion=1, morphologyVersion=2, cases },new System.Text.Json.JsonSerializerOptions { WriteIndented=true })+"\n");
    return;
}

const int Warmup = 1000, Count = 10000;
var descriptor = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(new StableId(0x2a), 42, false, 1, 0, .02, 6_000_000, 288, 24, 23.4 * Math.PI / 180, false));
var directions = Enumerable.Range(0, Count).Select(i =>
{
    double y = 1 - 2 * (i + .5) / Count, lon = i * 2.399963229728653, r = Math.Sqrt(1 - y * y);
    return new Vector3d(r * Math.Sin(lon), y, r * Math.Cos(lon));
}).ToArray();
var output = new SurfaceSample[Count];
for (int i = 0; i < Warmup; i++) PlanetarySurface.Query(descriptor, directions[i], .25);
var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
var sw = Stopwatch.StartNew();
PlanetarySurface.QueryBatch(descriptor, directions, output, .25);
sw.Stop(); var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
var perQuery = new double[Count];
for (int i = 0; i < Count; i++) { var t = Stopwatch.GetTimestamp(); _ = PlanetarySurface.Query(descriptor, directions[i], .25); perQuery[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
Array.Sort(perQuery);
double Percentile(double p) => perQuery[(int)Math.Clamp(Math.Ceiling(p * Count) - 1, 0, Count - 1)];
using var process = Process.GetCurrentProcess();
process.Refresh();
Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
{
    runtime = RuntimeInformation.FrameworkDescription,
    os = RuntimeInformation.OSDescription,
    architecture = RuntimeInformation.ProcessArchitecture.ToString(),
    processorCount = Environment.ProcessorCount,
    seed = 42,
    body = "rocky descriptor from explicit generated body properties",
    directionSet = "10000 Fibonacci sphere samples",
    warmupQueries = Warmup,
    batchQueries = Count,
    batchElapsedMs = sw.Elapsed.TotalMilliseconds,
    queriesPerSecond = Count / sw.Elapsed.TotalSeconds,
    batchAllocatedBytes = allocated,
    allocatedBytesPerQuery = (double)allocated / Count,
    managedHeapBytes = GC.GetTotalMemory(forceFullCollection: false),
    processWorkingSetBytes = process.WorkingSet64,
    processPrivateBytes = process.PrivateMemorySize64,
    synchronousQueueDepth = 0,
    stageTimings = "end-to-end query only",
    latencyP50Ms = Percentile(.50),
    latencyP95Ms = Percentile(.95),
    latencyP99Ms = Percentile(.99)
}, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
