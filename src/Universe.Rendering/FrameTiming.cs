namespace Universe.Rendering;

public readonly record struct FrameTiming(
    double CpuRecordSubmitPresentMilliseconds,
    double GpuMilliseconds,
    ulong PresentationImagePayloadBytes);
