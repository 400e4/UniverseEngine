using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Shaderc;
using Silk.NET.Vulkan;
using Universe.Core;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private ShaderModule _surfaceComputeShader;
    private Pipeline _surfaceComputePipeline;
    private PipelineLayout _surfaceComputeLayout;
    private DescriptorSetLayout _surfaceSetLayout;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct GpuQuery
    {
        public Vector4 DirectionSeason, SeedRadiusTempWater, AirGeoAgeMorph;
        public Vector4 ErosionVolcanicLatitudeSeason, LapseHeatTidalTilt, ReliefCoastMountainValley;
        public Vector4 SourceRockColor, SourceAccentColor, SourceGasColor, SourceIceTint;
        public Vector4 SourceLiquidAbsorption, SourceLiquidScatter;
        public int Locked, Flag1, Flag2, Flag3;
        public fixed float Sites[87 * 4];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct GpuResult
    {
        public Vector4 WarpEdge, Masks, Relief, Climate, Elevation, Morphology, Material, MaterialWeights0, MaterialWeights1;
    }

    public readonly record struct SurfaceGpuDescriptor(
        ulong BodyId, int FieldVersion, int Seed, bool IsGasBody, double RadiusM, double SurfaceTemperatureK,
        double Water, double Air, double Geo, double Age, double Morph, double Erosion, double Volcanic,
        double LatitudeCoolingK, double SeasonAmplitudeK, double LapseRateKPerKm, double HeatTransport,
        double TidalContrastK, double ClimateTilt, bool ClimateLocked, double ContinentRelief,
        double CoastRoughness, double MountainRelief, double ValleyDepth, double IceFraction = 0,
        Vector3d SourceRockColor = default, Vector3d SourceAccentColor = default,
        Vector3d SourceGasColor = default, Vector3d SourceIceTint = default,
        Vector3d SourceLiquidAbsorption = default, Vector3d SourceLiquidScatter = default, double SourceIceCover = 0);
    public readonly record struct SurfaceGpuQuery(SurfaceGpuDescriptor Descriptor, Vector3d Direction, double Season = 0);
    public readonly record struct SurfaceGpuSample(
        double WarpX, double WarpY, double WarpZ, double Edge, double Land, double Continental, double Upland,
        double Mountain, double Drainage, double Ridge, double Fine, double Province, double CoastNoise,
        double BaseHeight, double Craters, double HeightFraction, double ElevationM, double TemperatureK, double OceanMask,
        double MacroRelief = 0, double BasinRelief = 0, double ChainRelief = 0,
        double AlbedoR = 0, double AlbedoG = 0, double AlbedoB = 0, double Roughness = 0,
        double RockWeight = 0, double IronProxyWeight = 0, double BasaltWeight = 0,
        double SedimentWeight = 0, double RegolithWeight = 0, double IceWeight = 0);
    public readonly record struct SurfaceGpuResult(SurfaceGpuSample Sample, double DispatchMilliseconds, double EndToEndMilliseconds);

    private void CreateSurfaceComputeShader()
    {
        using var shaderc = Shaderc.GetApi();
        Compiler* compiler = shaderc.CompilerInitialize();
        if (compiler == null) throw new InvalidOperationException("Could not initialize shaderc for the surface query kernel.");
        try { _surfaceComputeShader = CompileShader(shaderc, compiler, "surface_query.comp", ShaderKind.ComputeShader); }
        finally { shaderc.CompilerRelease(compiler); }

        var bindings = stackalloc DescriptorSetLayoutBinding[2];
        bindings[0] = new() { Binding = 0, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
        bindings[1] = new() { Binding = 1, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
        var setInfo = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 2, PBindings = bindings };
        Check(_vk.CreateDescriptorSetLayout(_device, &setInfo, null, out _surfaceSetLayout), "create surface descriptor layout");
        var setLayout = _surfaceSetLayout;
        var push = new PushConstantRange(ShaderStageFlags.ComputeBit, 0, sizeof(uint));
        var layoutInfo = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &setLayout, PushConstantRangeCount = 1, PPushConstantRanges = &push };
        Check(_vk.CreatePipelineLayout(_device, &layoutInfo, null, out _surfaceComputeLayout), "create surface pipeline layout");
        fixed (byte* main = "main\0"u8)
        {
            var stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = _surfaceComputeShader, PName = main };
            var pipelineInfo = new ComputePipelineCreateInfo { SType = StructureType.ComputePipelineCreateInfo, Stage = stage, Layout = _surfaceComputeLayout };
            Check(_vk.CreateComputePipelines(_device, default, 1, &pipelineInfo, null, out _surfaceComputePipeline), "create surface compute pipeline");
        }
    }

    /// <summary>Dispatches an ordered batch of independent body-fixed directions. Storage buffers are bounded by maxStorageBufferRange.</summary>
    public SurfaceGpuResult[] QuerySurfaceGpu(ReadOnlySpan<SurfaceGpuQuery> queries)
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_surfaceComputeEnabled || _surfaceComputePipeline.Handle == 0)
            throw new InvalidOperationException("Surface compute was not enabled when this renderer was created.");
        if (queries.IsEmpty) return [];
        if (queries.Length > 65536) throw new ArgumentOutOfRangeException(nameof(queries), "A batch is limited to 65,536 directions.");

        var sw = Stopwatch.StartNew();
        var input = new GpuQuery[queries.Length];
        var siteCache = new Dictionary<int, float[]>();
        for (int i = 0; i < queries.Length; i++)
        {
            var q = queries[i]; var d = q.Descriptor;
            if (d.FieldVersion is not (1 or 2)) throw new NotSupportedException($"Unsupported surface field version {d.FieldVersion}.");
            ValidateDescriptor(d, i);
            double magnitude = Math.Sqrt(q.Direction.X * q.Direction.X + q.Direction.Y * q.Direction.Y + q.Direction.Z * q.Direction.Z);
            if (!double.IsFinite(q.Season) || !double.IsFinite(q.Direction.X) || !double.IsFinite(q.Direction.Y) || !double.IsFinite(q.Direction.Z) || magnitude == 0 || !double.IsFinite(magnitude))
                throw new ArgumentOutOfRangeException(nameof(queries), $"Invalid direction or season at index {i}.");
            input[i] = new GpuQuery
            {
                // Match the CPU contract: normalize in double, then convert to float32 once.
                DirectionSeason = new((float)(q.Direction.X / magnitude), (float)(q.Direction.Y / magnitude), (float)(q.Direction.Z / magnitude), (float)q.Season),
                SeedRadiusTempWater = new(d.Seed % 100000, (float)d.RadiusM, (float)d.SurfaceTemperatureK, (float)d.Water),
                AirGeoAgeMorph = new((float)d.Air, (float)d.Geo, (float)d.Age, (float)d.Morph),
                ErosionVolcanicLatitudeSeason = new((float)d.Erosion, (float)d.Volcanic, (float)d.LatitudeCoolingK, (float)d.SeasonAmplitudeK),
                LapseHeatTidalTilt = new((float)d.LapseRateKPerKm, (float)d.HeatTransport, (float)d.TidalContrastK, (float)d.ClimateTilt),
                ReliefCoastMountainValley = new((float)d.ContinentRelief, (float)d.CoastRoughness, (float)d.MountainRelief, (float)d.ValleyDepth),
                SourceRockColor = new((float)d.SourceRockColor.X, (float)d.SourceRockColor.Y, (float)d.SourceRockColor.Z, 1),
                SourceAccentColor = new((float)d.SourceAccentColor.X, (float)d.SourceAccentColor.Y, (float)d.SourceAccentColor.Z, 1),
                SourceGasColor = new((float)d.SourceGasColor.X, (float)d.SourceGasColor.Y, (float)d.SourceGasColor.Z, 1),
                SourceIceTint = new((float)d.SourceIceTint.X, (float)d.SourceIceTint.Y, (float)d.SourceIceTint.Z, (float)d.SourceIceCover),
                SourceLiquidAbsorption = new((float)d.SourceLiquidAbsorption.X, (float)d.SourceLiquidAbsorption.Y, (float)d.SourceLiquidAbsorption.Z, 0),
                SourceLiquidScatter = new((float)d.SourceLiquidScatter.X, (float)d.SourceLiquidScatter.Y, (float)d.SourceLiquidScatter.Z, 0),
                Locked = d.ClimateLocked ? 1 : 0, Flag1 = d.FieldVersion, Flag2 = d.IsGasBody ? 1 : 0, Flag3=BitConverter.SingleToInt32Bits((float)d.IceFraction),
            };
            int normalizedSeed = d.Seed % 100000;
            if (!siteCache.TryGetValue(normalizedSeed, out var sites)) siteCache[normalizedSeed] = sites = CreateSiteTable(normalizedSeed);
            fixed (float* destination = input[i].Sites) sites.CopyTo(new Span<float>(destination, sites.Length));
        }

        ulong inBytes = (ulong)(input.Length * sizeof(GpuQuery)), outBytes = (ulong)(input.Length * sizeof(GpuResult));
        _vk.GetPhysicalDeviceProperties(_physicalDevice, out var deviceProperties);
        if (inBytes > deviceProperties.Limits.MaxStorageBufferRange || outBytes > deviceProperties.Limits.MaxStorageBufferRange)
            throw new ArgumentOutOfRangeException(nameof(queries), "Batch exceeds this device's maxStorageBufferRange.");

        Silk.NET.Vulkan.Buffer inBuffer = default, outBuffer = default; DeviceMemory inMemory = default, outMemory = default;
        DescriptorPool pool = default; CommandPool commandPool = default; Fence fence = default; QueryPool timestampPool = default;
        DescriptorSet set = default; CommandBuffer command = default;
        try
        {
            CreateHostStorageBuffer(inBytes, out inBuffer, out inMemory);
            CreateHostStorageBuffer(outBytes, out outBuffer, out outMemory);
            void* mapped = null;
            Check(_vk.MapMemory(_device, inMemory, 0, inBytes, 0, &mapped), "map surface input buffer");
            fixed (GpuQuery* src = input) System.Buffer.MemoryCopy(src, mapped, (long)inBytes, (long)inBytes);
            _vk.UnmapMemory(_device, inMemory);

            var poolSize = new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 2 };
            var poolInfo = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &poolSize };
            Check(_vk.CreateDescriptorPool(_device, &poolInfo, null, out pool), "create surface descriptor pool");
            var layout = _surfaceSetLayout;
            var alloc = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &layout };
            Check(_vk.AllocateDescriptorSets(_device, &alloc, out set), "allocate surface descriptor set");
            var infos = stackalloc DescriptorBufferInfo[2] { new() { Buffer = inBuffer, Range = inBytes }, new() { Buffer = outBuffer, Range = outBytes } };
            var writes = stackalloc WriteDescriptorSet[2];
            for (uint i = 0; i < 2; i++) writes[i] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = i, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &infos[i] };
            _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);

            var cpInfo = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = _queueFamily, Flags = CommandPoolCreateFlags.TransientBit };
            Check(_vk.CreateCommandPool(_device, &cpInfo, null, out commandPool), "create surface command pool");
            var cbInfo = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = commandPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            Check(_vk.AllocateCommandBuffers(_device, &cbInfo, out command), "allocate surface command buffer");
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
            Check(_vk.BeginCommandBuffer(command, &begin), "begin surface commands");
            var timestampInfo = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = 2 };
            Check(_vk.CreateQueryPool(_device, &timestampInfo, null, out timestampPool), "create surface timestamp pool");
            _vk.CmdResetQueryPool(command, timestampPool, 0, 2);
            _vk.CmdBindPipeline(command, PipelineBindPoint.Compute, _surfaceComputePipeline);
            _vk.CmdBindDescriptorSets(command, PipelineBindPoint.Compute, _surfaceComputeLayout, 0, 1, &set, 0, null);
            uint count = (uint)input.Length;
            _vk.CmdPushConstants(command, _surfaceComputeLayout, ShaderStageFlags.ComputeBit, 0, sizeof(uint), &count);
            _vk.CmdWriteTimestamp(command, PipelineStageFlags.ComputeShaderBit, timestampPool, 0);
            _vk.CmdDispatch(command, (count + 63) / 64, 1, 1);
            _vk.CmdWriteTimestamp(command, PipelineStageFlags.ComputeShaderBit, timestampPool, 1);
            var barrier = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.HostReadBit };
            _vk.CmdPipelineBarrier(command, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.HostBit, 0, 1, &barrier, 0, null, 0, null);
            Check(_vk.EndCommandBuffer(command), "end surface commands");
            var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(_vk.CreateFence(_device, &fenceInfo, null, out fence), "create surface dispatch fence");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
            Check(_vk.QueueSubmit(_queue, 1, &submit, fence), "submit surface dispatch");
            Check(_vk.WaitForFences(_device, 1, &fence, true, WaitNanoseconds), "wait for surface dispatch");
            ulong* timestamps = stackalloc ulong[2];
            Check(_vk.GetQueryPoolResults(_device, timestampPool, 0, 2, 2 * sizeof(ulong), timestamps, sizeof(ulong), QueryResultFlags.Result64Bit), "read surface timestamps");
            ulong mask = _timestampBits == 64 ? ulong.MaxValue : ulong.MaxValue >> (64 - (int)_timestampBits);
            double dispatchMs = unchecked(timestamps[1] - timestamps[0]) & mask;
            dispatchMs *= _timestampPeriod / 1_000_000.0;
            var gpu = new GpuResult[input.Length];
            Check(_vk.MapMemory(_device, outMemory, 0, outBytes, 0, &mapped), "map surface output buffer");
            fixed (GpuResult* dst = gpu) System.Buffer.MemoryCopy(mapped, dst, (long)outBytes, (long)outBytes);
            _vk.UnmapMemory(_device, outMemory);
            double endToEndMs = sw.Elapsed.TotalMilliseconds;
            var results = new SurfaceGpuResult[input.Length];
            for (int i = 0; i < results.Length; i++)
            {
                var g = gpu[i];
                var s = new SurfaceGpuSample(g.WarpEdge.X, g.WarpEdge.Y, g.WarpEdge.Z, g.WarpEdge.W,
                    g.Masks.X, g.Masks.Y, g.Masks.Z, g.Masks.W, g.Relief.X, g.Relief.Y, g.Relief.Z, g.Relief.W,
                    g.Climate.X, g.Climate.Y, g.Climate.Z, g.Elevation.X, g.Elevation.Y, g.Elevation.Z, g.Elevation.W,
                    g.Morphology.X, g.Morphology.Y, g.Morphology.Z, g.Material.X, g.Material.Y, g.Material.Z,
                    g.Material.W, g.MaterialWeights0.X, g.MaterialWeights0.Y, g.MaterialWeights0.Z,
                    g.MaterialWeights0.W, g.MaterialWeights1.X, g.MaterialWeights1.Y);
                results[i] = new(s, dispatchMs, endToEndMs);
            }
            return results;
        }
        finally
        {
            if (fence.Handle != 0) _vk.DestroyFence(_device, fence, null);
            if (timestampPool.Handle != 0) _vk.DestroyQueryPool(_device, timestampPool, null);
            if (commandPool.Handle != 0) _vk.DestroyCommandPool(_device, commandPool, null);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
            if (inBuffer.Handle != 0) _vk.DestroyBuffer(_device, inBuffer, null);
            if (outBuffer.Handle != 0) _vk.DestroyBuffer(_device, outBuffer, null);
            if (inMemory.Handle != 0) _vk.FreeMemory(_device, inMemory, null);
            if (outMemory.Handle != 0) _vk.FreeMemory(_device, outMemory, null);
        }
    }

    private void CreateHostStorageBuffer(ulong size, out Silk.NET.Vulkan.Buffer buffer, out DeviceMemory memory)
    {
        var info = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = size, Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive };
        Check(_vk.CreateBuffer(_device, &info, null, out buffer), "create surface storage buffer");
        _vk.GetBufferMemoryRequirements(_device, buffer, out var requirements);
        _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice, out var properties);
        for (uint i = 0; i < properties.MemoryTypeCount; i++)
        {
            if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0) continue;
            var flags = properties.MemoryTypes[(int)i].PropertyFlags;
            if (!flags.HasFlag(MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)) continue;
            var alloc = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = i };
            Check(_vk.AllocateMemory(_device, &alloc, null, out memory), "allocate surface host buffer");
            Check(_vk.BindBufferMemory(_device, buffer, memory, 0), "bind surface host buffer");
            return;
        }
        _vk.DestroyBuffer(_device, buffer, null); buffer = default; memory = default;
        throw new InvalidOperationException("No host-visible coherent memory type supports surface storage buffers.");
    }

    private static void ValidateDescriptor(SurfaceGpuDescriptor d, int index)
    {
        if (d.BodyId == 0 || !double.IsFinite(d.RadiusM) || d.RadiusM <= 0 || !double.IsFinite(d.SurfaceTemperatureK) || d.SurfaceTemperatureK <= 0)
            throw new ArgumentOutOfRangeException(nameof(d), $"Invalid body identity, radius or temperature at query index {index}.");
        Span<double> values = stackalloc double[]
        {
            d.IceFraction, d.Water, d.Air, d.Geo, d.Age, d.Morph, d.Erosion, d.Volcanic, d.LatitudeCoolingK,
            d.SeasonAmplitudeK, d.LapseRateKPerKm, d.HeatTransport, d.TidalContrastK, d.ClimateTilt,
            d.ContinentRelief, d.CoastRoughness, d.MountainRelief, d.ValleyDepth,
        };
        for (int i = 0; i < values.Length; i++)
            if (!double.IsFinite(values[i]) || !float.IsFinite((float)values[i]))
                throw new ArgumentOutOfRangeException(nameof(d), $"Non-finite or out-of-float-range body parameter at query index {index}.");
        if (d.IceFraction is < 0 or > 1 || d.Water is < 0 or > 1 || d.Air is < 0 or > 1 || d.Geo is < 0 or > 1 || d.Age is < 0 or > 1 ||
            d.Morph is < 0 or > 1 || d.Erosion is < 0 or > 1 || d.Volcanic is < 0 or > 1 || d.HeatTransport is < 0 or > 1 ||
            d.LatitudeCoolingK <= 0 || d.SeasonAmplitudeK <= 0 || d.LapseRateKPerKm <= 0 || d.TidalContrastK <= 0 ||
            d.ContinentRelief <= 0 || d.CoastRoughness <= 0 || d.MountainRelief <= 0 || d.ValleyDepth <= 0)
            throw new ArgumentOutOfRangeException(nameof(d), $"Body parameter is outside the version 1 descriptor contract at query index {index}.");
    }

    private static float[] CreateSiteTable(int seed)
    {
        static uint Hash24(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ (uint)z * 0xcb1ab31fu;
                h = (h ^ (h >> 16)) * 0x7feb352du;
                h = (h ^ (h >> 15)) * 0x846ca68bu;
                return (h ^ (h >> 16)) >> 8;
            }
        }
        static double Rand(int x, int y, int z) => Hash24(x, y, z) / 16777216.0;
        var table = new float[87 * 4];
        for (int i = 0; i < 87; i++)
        {
            float z = (float)(Rand(i, seed, 3) * 2 - 1);
            float angle = (float)(Rand(i, seed, 8) * (float)6.283185f);
            float r = (float)Math.Sqrt((float)(1 - (float)(z * z)));
            table[i * 4] = (float)((float)Math.Cos(angle) * r);
            table[i * 4 + 1] = z;
            table[i * 4 + 2] = (float)((float)Math.Sin(angle) * r);
            table[i * 4 + 3] = i is >= 80 and <= 86 ? (float)(0.43 + 0.48 * Rand(i, seed, 9)) : 0;
        }
        return table;
    }

    private void DestroySurfaceCompute()
    {
        if (_surfaceComputePipeline.Handle != 0) _vk.DestroyPipeline(_device, _surfaceComputePipeline, null);
        if (_surfaceComputeLayout.Handle != 0) _vk.DestroyPipelineLayout(_device, _surfaceComputeLayout, null);
        if (_surfaceSetLayout.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _surfaceSetLayout, null);
        if (_surfaceComputeShader.Handle != 0) _vk.DestroyShaderModule(_device, _surfaceComputeShader, null);
    }
}
