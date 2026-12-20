using Universe.Core;
using Universe.Rendering;
using Universe.Terrain;

namespace Universe.Diagnostics;

/// <summary>Inspection is valid only for its exact effective rendering context.</summary>
public sealed class SurfaceInspectionState
{
    private OverviewConfiguration? _configuration;
    private StableId _body;
    public SurfaceDescriptor? Descriptor { get; private set; }
    public SurfaceInspection? Sample { get; set; }
    public IReadOnlyList<DiagnosticField> Fields { get; set; } = [];

    public bool UpdateContext(OverviewConfiguration configuration, StableId body, SurfaceDescriptor? descriptor)
    {
        if (_configuration == configuration && _body == body && Descriptor == descriptor) return false;
        _configuration = configuration; _body = body; Descriptor = descriptor;
        Sample = null; Fields = [];
        return true;
    }
}
