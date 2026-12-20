using Silk.NET.Shaderc;
using Silk.NET.Vulkan;
using System.Numerics;
using System.Runtime.InteropServices;
using Universe.Core;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private const ShaderStageFlags OverviewStages = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;
    private ShaderModule _overviewVertex;
    private ShaderModule _overviewFragment;
    private PipelineLayout _overviewLayout;
    private DescriptorSetLayout _overviewSurfaceSetLayout;
    private DescriptorPool _overviewSurfacePool;
    private DescriptorSet _overviewSurfaceSet;
    private Silk.NET.Vulkan.Buffer _overviewSurfaceBuffer;
    private DeviceMemory _overviewSurfaceMemory;
    private void* _overviewSurfaceMapped;
    private Silk.NET.Vulkan.Buffer _overviewPatchBuffer;
    private DeviceMemory _overviewPatchMemory;
    private void* _overviewPatchMapped;
    private Silk.NET.Vulkan.Buffer _overviewTerrainDiagnosticsBuffer;
    private DeviceMemory _overviewTerrainDiagnosticsMemory;
    private void* _overviewTerrainDiagnosticsMapped;
    private const int OverviewSurfaceCapacity = 1024;
    private const int OverviewPatchCapacity = 64;
    private ulong[] _overviewSurfaceIds = [];
    public int TerrainMorphologyVersion { get; set; } = 2;
    private int _uploadedMorphologyVersion;
    private SurfaceRenderDescriptor?[] _overviewSurfaceCache = [];
    private GpuPatch[] _overviewPatchScratch = new GpuPatch[OverviewPatchCapacity];

    private void CreateOverviewShaders()
    {
        using var shaderc = Shaderc.GetApi();
        Compiler* compiler = shaderc.CompilerInitialize();
        if (compiler == null)
            throw new InvalidOperationException("Could not initialize shaderc.");
        try
        {
            _overviewVertex = CompileShader(shaderc, compiler, "overview.vert", ShaderKind.VertexShader);
            _overviewFragment = CompileShader(shaderc, compiler, "overview.frag", ShaderKind.FragmentShader);
        }
        finally
        {
            shaderc.CompilerRelease(compiler);
        }

        CreateOverviewSurfaceResources();
        var setLayout = _overviewSurfaceSetLayout;
        var range = new PushConstantRange(OverviewStages, 0, (uint)sizeof(OverviewDraw));
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1,
            PSetLayouts = &setLayout,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &range,
        };
        Check(_vk.CreatePipelineLayout(_device, &layoutInfo, null, out _overviewLayout), "create overview pipeline layout");
    }

    private void CreateOverviewSurfaceResources()
    {
        ulong bytes = (ulong)(OverviewSurfaceCapacity * sizeof(GpuQuery));
        _vk.GetPhysicalDeviceProperties(_physicalDevice, out PhysicalDeviceProperties properties);
        if (bytes > properties.Limits.MaxStorageBufferRange)
            throw new InvalidOperationException("Overview surface descriptor table exceeds maxStorageBufferRange.");
        var bindings = stackalloc DescriptorSetLayoutBinding[3]
        {
            new() { Binding = 0, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit },
            new() { Binding = 1, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit },
            new() { Binding = 2, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit },
        };
        var layoutInfo = new DescriptorSetLayoutCreateInfo
        { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 3, PBindings = bindings };
        Check(_vk.CreateDescriptorSetLayout(_device, &layoutInfo, null, out _overviewSurfaceSetLayout), "create overview surface layout");
        CreateHostStorageBuffer(bytes, out _overviewSurfaceBuffer, out _overviewSurfaceMemory);
        void* mapped = null;
        Check(_vk.MapMemory(_device, _overviewSurfaceMemory, 0, bytes, 0, &mapped), "map persistent overview surface table");
        _overviewSurfaceMapped = mapped;
        ulong patchBytes=(ulong)(OverviewPatchCapacity*sizeof(GpuPatch));
        CreateHostStorageBuffer(patchBytes,out _overviewPatchBuffer,out _overviewPatchMemory);
        mapped=null;
        Check(_vk.MapMemory(_device,_overviewPatchMemory,0,patchBytes,0,&mapped),"map persistent terrain patch table");
        _overviewPatchMapped=mapped;
        ulong diagnosticsBytes=(ulong)(OverviewPatchCapacity*192*sizeof(TerrainVertexDiagnostic));
        CreateHostStorageBuffer(diagnosticsBytes,out _overviewTerrainDiagnosticsBuffer,out _overviewTerrainDiagnosticsMemory);
        mapped=null;
        Check(_vk.MapMemory(_device,_overviewTerrainDiagnosticsMemory,0,diagnosticsBytes,0,&mapped),"map terrain vertex diagnostics");
        _overviewTerrainDiagnosticsMapped=mapped;
        var poolSize = new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 3 };
        var poolInfo = new DescriptorPoolCreateInfo
        { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &poolSize };
        Check(_vk.CreateDescriptorPool(_device, &poolInfo, null, out _overviewSurfacePool), "create overview surface pool");
        var layout = _overviewSurfaceSetLayout;
        var allocation = new DescriptorSetAllocateInfo
        { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _overviewSurfacePool, DescriptorSetCount = 1, PSetLayouts = &layout };
        Check(_vk.AllocateDescriptorSets(_device, &allocation, out _overviewSurfaceSet), "allocate overview surface set");
        var bufferInfos=stackalloc DescriptorBufferInfo[3]
        { new(){Buffer=_overviewSurfaceBuffer,Range=bytes}, new(){Buffer=_overviewPatchBuffer,Range=patchBytes}, new(){Buffer=_overviewTerrainDiagnosticsBuffer,Range=diagnosticsBytes} };
        var writes=stackalloc WriteDescriptorSet[3];
        for(uint i=0;i<3;i++) writes[i]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_overviewSurfaceSet,
            DstBinding=i,DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&bufferInfos[i]};
        _vk.UpdateDescriptorSets(_device, 3, writes, 0, null);
    }

    private void EnsureOverviewSurfaceData(SystemOverview system)
    {
        AssertOwnerThread();
        if (system.Bodies.Length > OverviewSurfaceCapacity)
            throw new InvalidOperationException($"Overview has {system.Bodies.Length} bodies; surface table limit is {OverviewSurfaceCapacity}.");
        bool changed = system.Bodies.Length != _overviewSurfaceCache.Length || _uploadedMorphologyVersion != TerrainMorphologyVersion;
        if (!changed)
            for (int i = 0; i < system.Bodies.Length; i++)
                if (_overviewSurfaceIds[i] != system.Bodies[i].Id.Value || _overviewSurfaceCache[i] != system.Bodies[i].Surface)
                { changed = true; break; }
        if (!changed) return;
        var records = new GpuQuery[system.Bodies.Length];
        _uploadedMorphologyVersion=TerrainMorphologyVersion;
        for (int i = 0; i < records.Length; i++)
        {
            if (system.Bodies[i].Surface is not { } d) continue;
            records[i] = new GpuQuery
            {
                SeedRadiusTempWater = d.SeedRadiusTempWater,
                AirGeoAgeMorph = d.AirGeoAgeMorph,
                ErosionVolcanicLatitudeSeason = d.ErosionVolcanicLatitudeSeason,
                LapseHeatTidalTilt = d.LapseHeatTidalTilt,
                ReliefCoastMountainValley = d.ReliefCoastMountainValley,
                SourceRockColor = d.SourceRockColor, SourceAccentColor = d.SourceAccentColor,
                SourceGasColor = d.SourceGasColor, SourceIceTint = new(d.SourceIceTint.X,d.SourceIceTint.Y,d.SourceIceTint.Z,d.SourceIceCover),
                SourceLiquidAbsorption = d.SourceLiquidAbsorption, SourceLiquidScatter = d.SourceLiquidScatter,
                Locked = d.Locked, Flag1 = TerrainMorphologyVersion, Flag2 = d.IsGasBody ? 1 : 0, Flag3=BitConverter.SingleToInt32Bits(d.IceFraction),
            };
            float[] sites = CreateSiteTable(d.Seed % 100000);
            fixed (float* destination = records[i].Sites) sites.CopyTo(new Span<float>(destination, sites.Length));
        }
        fixed (GpuQuery* source = records)
            System.Buffer.MemoryCopy(source, _overviewSurfaceMapped,
                (long)(OverviewSurfaceCapacity * sizeof(GpuQuery)), (long)(records.Length * sizeof(GpuQuery)));
        _overviewSurfaceIds = system.Bodies.Select(x => x.Id.Value).ToArray();
        _overviewSurfaceCache = system.Bodies.Select(x => x.Surface).ToArray();
        OverviewSurfaceUploadBytes += (ulong)(records.Length * sizeof(GpuQuery));
    }

    private void EnsureOverviewPatchData(OverviewFrame frame)
    {
        int count=frame.TerrainPatches.IsDefault?0:frame.TerrainPatches.Length;
        if(count>OverviewPatchCapacity) throw new InvalidOperationException($"Terrain patch upload budget exceeded: {count}/{OverviewPatchCapacity}.");
        GpuPatch[] patches=_overviewPatchScratch;
        Array.Clear(patches,0,count);
        if(frame.DrawSelectedTerrain && count>0)
        {
            int bodyIndex=-1;
            for(int i=0;i<frame.System.Bodies.Length;i++) if(frame.System.Bodies[i].Id==frame.SelectedId){bodyIndex=i;break;}
            if(bodyIndex<0) return;
            var body=frame.System.Bodies[bodyIndex];
            Vector3d bodyPosition=body.Position(OverviewScaleMode.Physical);
            var rotation=body.BodyFixedToWorld.Components;
            var quaternion=new Vector4((float)rotation.X,(float)rotation.Y,(float)rotation.Z,(float)rotation.W);
            for(int i=0;i<count;i++)
            {
                var tile=frame.TerrainPatches[i]; var qd=tile.CenterDirection;
                // Anchor in double precision after camera subtraction; patch vertices add only local deltas.
                Vector3d anchor=bodyPosition-frame.Camera.Position+body.BodyFixedToWorld.Apply(body.RadiusM*qd);
                patches[i]=new GpuPatch
                {
                    CenterBodyIndex=new((float)anchor.X,(float)anchor.Y,(float)anchor.Z,bodyIndex),
                    CenterDirection=new((float)qd.X,(float)qd.Y,(float)qd.Z,0),
                    BodyRotation=quaternion,
                    TintRadius=new(body.Color,(float)body.RadiusM),
                    Tile=new(tile.Face,tile.Level,tile.X,tile.Y),
                    EdgeFlags=new(tile.StitchEdges,0,0,0),
                };
            }
        }
        if(count>0)
        {
            fixed(GpuPatch* source=patches)
                System.Buffer.MemoryCopy(source,_overviewPatchMapped,(long)OverviewPatchCapacity*sizeof(GpuPatch),(long)(count*sizeof(GpuPatch)));
            OverviewPatchUploadBytes+=(ulong)(count*sizeof(GpuPatch));
        }
    }

    [StructLayout(LayoutKind.Sequential,Pack=4)]
    private struct GpuPatch { public Vector4 CenterBodyIndex,CenterDirection,BodyRotation,TintRadius,Tile,EdgeFlags; }
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    private struct TerrainVertexDiagnostic { public Vector4 ClipPosition,RelativePosition,Material,Weights0,Weights1,Identity; }

    private void DestroyOverviewSurfaceResources()
    {
        if (_overviewSurfaceMapped != null && _overviewSurfaceMemory.Handle != 0)
            _vk.UnmapMemory(_device, _overviewSurfaceMemory);
        if (_overviewPatchMapped != null && _overviewPatchMemory.Handle != 0)
            _vk.UnmapMemory(_device, _overviewPatchMemory);
        if (_overviewTerrainDiagnosticsMapped != null && _overviewTerrainDiagnosticsMemory.Handle != 0)
            _vk.UnmapMemory(_device, _overviewTerrainDiagnosticsMemory);
        if (_overviewSurfacePool.Handle != 0) _vk.DestroyDescriptorPool(_device, _overviewSurfacePool, null);
        if (_overviewSurfaceBuffer.Handle != 0) _vk.DestroyBuffer(_device, _overviewSurfaceBuffer, null);
        if (_overviewSurfaceMemory.Handle != 0) _vk.FreeMemory(_device, _overviewSurfaceMemory, null);
        if (_overviewPatchBuffer.Handle != 0) _vk.DestroyBuffer(_device,_overviewPatchBuffer,null);
        if (_overviewPatchMemory.Handle != 0) _vk.FreeMemory(_device,_overviewPatchMemory,null);
        if (_overviewTerrainDiagnosticsBuffer.Handle != 0) _vk.DestroyBuffer(_device,_overviewTerrainDiagnosticsBuffer,null);
        if (_overviewTerrainDiagnosticsMemory.Handle != 0) _vk.FreeMemory(_device,_overviewTerrainDiagnosticsMemory,null);
        if (_overviewSurfaceSetLayout.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _overviewSurfaceSetLayout, null);
        _overviewSurfaceMapped = null;
    }

    public ulong OverviewSurfaceUploadBytes { get; private set; }
    public ulong OverviewPatchUploadBytes { get; private set; }

    private ShaderModule CompileShader(Shaderc shaderc, Compiler* compiler, string file, ShaderKind kind)
    {
        using var stream = typeof(VulkanRenderer).Assembly.GetManifestResourceStream(file)
            ?? throw new InvalidOperationException($"Missing embedded shader {file}.");
        using var reader = new StreamReader(stream);
        string source = reader.ReadToEnd();
        if (source.Contains("#include \"surface_field.glsl\"", StringComparison.Ordinal))
        {
            using var fieldStream = typeof(VulkanRenderer).Assembly.GetManifestResourceStream("surface_field.glsl")
                ?? throw new InvalidOperationException("Missing embedded surface field shader.");
            using var fieldReader = new StreamReader(fieldStream);
            source = source.Replace("#include \"surface_field.glsl\"", fieldReader.ReadToEnd(), StringComparison.Ordinal);
        }
        var result = shaderc.CompileIntoSpv(compiler, source, (nuint)System.Text.Encoding.UTF8.GetByteCount(source),
            kind, file, "main", null);
        if (result == null)
            throw new InvalidOperationException($"Shaderc returned no result for {file}.");
        try
        {
            if (shaderc.ResultGetCompilationStatus(result) != CompilationStatus.Success)
                throw new InvalidOperationException($"Could not compile {file}: {shaderc.ResultGetErrorMessageS(result)}");
            var info = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = shaderc.ResultGetLength(result),
                PCode = (uint*)shaderc.ResultGetBytes(result),
            };
            Check(_vk.CreateShaderModule(_device, &info, null, out var module), $"create shader module {file}");
            return module;
        }
        finally
        {
            shaderc.ResultRelease(result);
        }
    }

    private Pipeline CreateOverviewPipeline(RenderPass pass)
    {
        fixed (byte* entry = "main\0"u8)
        {
            var stages = stackalloc PipelineShaderStageCreateInfo[2]
            {
                new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit,
                    Module = _overviewVertex, PName = entry },
                new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit,
                    Module = _overviewFragment, PName = entry },
            };
            var vertex = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo };
            var assembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology = PrimitiveTopology.TriangleList,
            };
            var viewport = new PipelineViewportStateCreateInfo
            {
                SType = StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1,
            };
            var raster = new PipelineRasterizationStateCreateInfo
            {
                SType = StructureType.PipelineRasterizationStateCreateInfo,
                PolygonMode = PolygonMode.Fill,
                CullMode = CullModeFlags.None,
                LineWidth = 1,
            };
            var samples = new PipelineMultisampleStateCreateInfo
            {
                SType = StructureType.PipelineMultisampleStateCreateInfo,
                RasterizationSamples = SampleCountFlags.Count1Bit,
            };
            var depth = new PipelineDepthStencilStateCreateInfo
            {
                SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = true,
                DepthWriteEnable = true,
                DepthCompareOp = CompareOp.Less,
            };
            var color = new PipelineColorBlendAttachmentState
            {
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            };
            var blend = new PipelineColorBlendStateCreateInfo
            {
                SType = StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = 1,
                PAttachments = &color,
            };
            var dynamicStates = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamic = new PipelineDynamicStateCreateInfo
            {
                SType = StructureType.PipelineDynamicStateCreateInfo,
                DynamicStateCount = 2,
                PDynamicStates = dynamicStates,
            };
            var pipeline = new GraphicsPipelineCreateInfo
            {
                SType = StructureType.GraphicsPipelineCreateInfo,
                StageCount = 2,
                PStages = stages,
                PVertexInputState = &vertex,
                PInputAssemblyState = &assembly,
                PViewportState = &viewport,
                PRasterizationState = &raster,
                PMultisampleState = &samples,
                PDepthStencilState = &depth,
                PColorBlendState = &blend,
                PDynamicState = &dynamic,
                Layout = _overviewLayout,
                RenderPass = pass,
            };
            var result = _vk.CreateGraphicsPipelines(_device, default, 1, &pipeline, null, out var handle);
            if (result != Result.Success && handle.Handle != 0)
                _vk.DestroyPipeline(_device, handle, null);
            Check(result, "create overview graphics pipeline");
            return handle;
        }
    }

    private void DestroyOverviewShaders()
    {
        if (_overviewLayout.Handle != 0)
            _vk.DestroyPipelineLayout(_device, _overviewLayout, null);
        if (_overviewFragment.Handle != 0)
            _vk.DestroyShaderModule(_device, _overviewFragment, null);
        if (_overviewVertex.Handle != 0)
            _vk.DestroyShaderModule(_device, _overviewVertex, null);
        DestroyOverviewSurfaceResources();
    }
}
