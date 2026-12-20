namespace Universe.Rendering;

public readonly record struct FrameTiming(
    double CpuRecordSubmitPresentMilliseconds,
    double GpuMilliseconds,
    ulong PresentationImagePayloadBytes)
{
    public double QueuePresentCallMilliseconds { get; init; }
    public double FenceWaitMilliseconds { get; init; }
}
