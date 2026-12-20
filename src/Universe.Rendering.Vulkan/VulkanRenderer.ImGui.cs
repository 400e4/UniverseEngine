using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Universe.Rendering;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private bool _uiEnabled;
    private DiagnosticsUiFrame? _uiFrame;
    private DescriptorSetLayout _uiSetLayout;
    private DescriptorPool _uiDescriptorPool;
    private DescriptorSet _uiDescriptorSet;
    private PipelineLayout _uiPipelineLayout;
    private ShaderModule _uiVertexShader, _uiFragmentShader;
    private Sampler _uiSampler;
    private Image _uiFontImage;
    private DeviceMemory _uiFontMemory;
    private ImageView _uiFontView;
    private Silk.NET.Vulkan.Buffer _uiStagingBuffer;
    private DeviceMemory _uiStagingMemory;
    private void* _uiStagingMapped;
    private ulong _uiFontBytes;
    private bool _uiFontUploadPending;
    private Silk.NET.Vulkan.Buffer _uiVertexBuffer, _uiIndexBuffer;
    private DeviceMemory _uiVertexMemory, _uiIndexMemory;
    private void* _uiVertexMapped, _uiIndexMapped;
    private ulong _uiVertexCapacity, _uiIndexCapacity;
    private readonly List<UiDrawBatch> _uiBatches = [];

    private readonly record struct UiDrawBatch(uint Elements, uint IndexBase, uint FirstIndex, uint VertexBase, Vector4 Clip);

    private void EnsureImGuiResources(DiagnosticsUiFrame frame)
    {
        if (frame.FontWidth <= 0 || frame.FontHeight <= 0
            || frame.FontRgba.Length != checked(frame.FontWidth * frame.FontHeight * 4))
            throw new ArgumentException("Invalid ImGui font atlas.", nameof(frame));
        if (_uiSetLayout.Handle != 0)
        {
            if (_uiFontBytes != (ulong)frame.FontRgba.Length)
                throw new InvalidOperationException("The ImGui font atlas changed after Vulkan upload.");
            return;
        }

        _uiFontBytes = (ulong)frame.FontRgba.Length;
        var binding = new DescriptorSetLayoutBinding
        { Binding = 0, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit };
        var setInfo = new DescriptorSetLayoutCreateInfo
        { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 1, PBindings = &binding };
        Check(_vk.CreateDescriptorSetLayout(_device, &setInfo, null, out _uiSetLayout), "create ImGui descriptor layout");
        var poolSize = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 1);
        var poolInfo = new DescriptorPoolCreateInfo
        { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &poolSize };
        Check(_vk.CreateDescriptorPool(_device, &poolInfo, null, out _uiDescriptorPool), "create ImGui descriptor pool");
        var layout = _uiSetLayout;
        var allocation = new DescriptorSetAllocateInfo
        { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _uiDescriptorPool, DescriptorSetCount = 1, PSetLayouts = &layout };
        Check(_vk.AllocateDescriptorSets(_device, &allocation, out _uiDescriptorSet), "allocate ImGui descriptor set");

        var samplerInfo = new SamplerCreateInfo
        { SType = StructureType.SamplerCreateInfo, MagFilter = Filter.Linear, MinFilter = Filter.Linear,
          MipmapMode = SamplerMipmapMode.Linear, AddressModeU = SamplerAddressMode.ClampToEdge,
          AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge,
          MaxLod = 0, MinLod = 0, MaxAnisotropy = 1 };
        Check(_vk.CreateSampler(_device, &samplerInfo, null, out _uiSampler), "create ImGui font sampler");
        CreateImGuiFontImage(frame.FontWidth, frame.FontHeight);
        CreateImGuiHostBuffer(_uiFontBytes, BufferUsageFlags.TransferSrcBit, out _uiStagingBuffer,
            out _uiStagingMemory, out _uiStagingMapped);
        frame.FontRgba.AsSpan().CopyTo(new Span<byte>(_uiStagingMapped, frame.FontRgba.Length));
        _uiFontUploadPending = true;
        var imageInfo = new DescriptorImageInfo
        { Sampler = _uiSampler, ImageView = _uiFontView, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var write = new WriteDescriptorSet
        { SType = StructureType.WriteDescriptorSet, DstSet = _uiDescriptorSet, DstBinding = 0,
          DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &imageInfo };
        _vk.UpdateDescriptorSets(_device, 1, &write, 0, null);

        using var shaderc = Silk.NET.Shaderc.Shaderc.GetApi();
        var compiler = shaderc.CompilerInitialize();
        if (compiler == null) throw new InvalidOperationException("Could not initialize shaderc for ImGui.");
        try
        {
            _uiVertexShader = CompileShader(shaderc, compiler, "imgui.vert", Silk.NET.Shaderc.ShaderKind.VertexShader);
            _uiFragmentShader = CompileShader(shaderc, compiler, "imgui.frag", Silk.NET.Shaderc.ShaderKind.FragmentShader);
        }
        finally { shaderc.CompilerRelease(compiler); }
        var push = new PushConstantRange(ShaderStageFlags.VertexBit, 0, 8);
        var pipelineLayoutInfo = new PipelineLayoutCreateInfo
        { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &layout,
          PushConstantRangeCount = 1, PPushConstantRanges = &push };
        Check(_vk.CreatePipelineLayout(_device, &pipelineLayoutInfo, null, out _uiPipelineLayout), "create ImGui pipeline layout");
    }

    private void CreateImGuiFontImage(int width, int height)
    {
        var info = new ImageCreateInfo
        { SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = Format.R8G8B8A8Unorm,
          Extent = new((uint)width, (uint)height, 1), MipLevels = 1, ArrayLayers = 1,
          Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal,
          Usage = ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit, SharingMode = SharingMode.Exclusive,
          InitialLayout = ImageLayout.Undefined };
        Check(_vk.CreateImage(_device, &info, null, out _uiFontImage), "create ImGui font image");
        _vk.GetImageMemoryRequirements(_device, _uiFontImage, out var requirements);
        uint type = FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit);
        var allocation = new MemoryAllocateInfo
        { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = type };
        Check(_vk.AllocateMemory(_device, &allocation, null, out _uiFontMemory), "allocate ImGui font image memory");
        Check(_vk.BindImageMemory(_device, _uiFontImage, _uiFontMemory, 0), "bind ImGui font image memory");
        _uiFontView = CreateAttachmentView(_uiFontImage, Format.R8G8B8A8Unorm, ImageAspectFlags.ColorBit);
    }

    private Pipeline CreateImGuiPipeline(RenderPass pass)
    {
        fixed (byte* entry = "main\0"u8)
        {
            var stages = stackalloc PipelineShaderStageCreateInfo[2]
            {
                new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = _uiVertexShader, PName = entry },
                new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = _uiFragmentShader, PName = entry },
            };
            var binding = new VertexInputBindingDescription(0, (uint)sizeof(DiagnosticsUiVertex), VertexInputRate.Vertex);
            var attributes = stackalloc VertexInputAttributeDescription[3]
            {
                new(0,0,Format.R32G32Sfloat,0),
                new(1,0,Format.R32G32Sfloat,8),
                new(2,0,Format.R8G8B8A8Unorm,16),
            };
            var vertex = new PipelineVertexInputStateCreateInfo
            { SType = StructureType.PipelineVertexInputStateCreateInfo, VertexBindingDescriptionCount = 1,
              PVertexBindingDescriptions = &binding, VertexAttributeDescriptionCount = 3, PVertexAttributeDescriptions = attributes };
            var assembly = new PipelineInputAssemblyStateCreateInfo
            { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
            var viewport = new PipelineViewportStateCreateInfo
            { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
            var raster = new PipelineRasterizationStateCreateInfo
            { SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill,
              CullMode = CullModeFlags.None, FrontFace = FrontFace.CounterClockwise, LineWidth = 1 };
            var multisample = new PipelineMultisampleStateCreateInfo
            { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
            var depth = new PipelineDepthStencilStateCreateInfo
            { SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = false, DepthWriteEnable = false };
            var blendAttachment = new PipelineColorBlendAttachmentState
            { BlendEnable = true, SrcColorBlendFactor = BlendFactor.SrcAlpha, DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
              ColorBlendOp = BlendOp.Add, SrcAlphaBlendFactor = BlendFactor.One, DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
              AlphaBlendOp = BlendOp.Add, ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit };
            var blend = new PipelineColorBlendStateCreateInfo
            { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &blendAttachment };
            var dynamicStates = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamic = new PipelineDynamicStateCreateInfo
            { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dynamicStates };
            var info = new GraphicsPipelineCreateInfo
            { SType = StructureType.GraphicsPipelineCreateInfo, StageCount = 2, PStages = stages,
              PVertexInputState = &vertex, PInputAssemblyState = &assembly, PViewportState = &viewport,
              PRasterizationState = &raster, PMultisampleState = &multisample, PDepthStencilState = &depth,
              PColorBlendState = &blend, PDynamicState = &dynamic, Layout = _uiPipelineLayout, RenderPass = pass };
            Check(_vk.CreateGraphicsPipelines(_device, default, 1, &info, null, out var pipeline), "create ImGui graphics pipeline");
            return pipeline;
        }
    }

    private void RecordImGuiTextureUpload(DiagnosticsUiFrame frame)
    {
        if (!_uiFontUploadPending) return;
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var toTransfer = new ImageMemoryBarrier
        { SType = StructureType.ImageMemoryBarrier, SrcAccessMask = 0, DstAccessMask = AccessFlags.TransferWriteBit,
          OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.TransferDstOptimal,
          SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
          Image = _uiFontImage, SubresourceRange = range };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0,
            0, null, 0, null, 1, &toTransfer);
        var copy = new BufferImageCopy
        { ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new((uint)frame.FontWidth, (uint)frame.FontHeight, 1) };
        _vk.CmdCopyBufferToImage(_command, _uiStagingBuffer, _uiFontImage, ImageLayout.TransferDstOptimal, 1, &copy);
        var toShader = new ImageMemoryBarrier
        { SType = StructureType.ImageMemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.ShaderReadBit,
          OldLayout = ImageLayout.TransferDstOptimal, NewLayout = ImageLayout.ShaderReadOnlyOptimal,
          SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
          Image = _uiFontImage, SubresourceRange = range };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0,
            0, null, 0, null, 1, &toShader);
        _uiFontUploadPending = false;
    }

    private void PrepareImGuiBuffers(DiagnosticsUiFrame frame)
    {
        if (frame.Lists.Count == 0) return;
        ulong vertexCount = 0, indexCount = 0;
        foreach (var list in frame.Lists) { vertexCount += (uint)list.Vertices.Length; indexCount += (uint)list.Indices.Length; }
        if (vertexCount == 0 || indexCount == 0) return;
        EnsureImGuiHostBuffer(ref _uiVertexBuffer, ref _uiVertexMemory, ref _uiVertexMapped, ref _uiVertexCapacity,
            vertexCount * (uint)sizeof(DiagnosticsUiVertex), BufferUsageFlags.VertexBufferBit);
        EnsureImGuiHostBuffer(ref _uiIndexBuffer, ref _uiIndexMemory, ref _uiIndexMapped, ref _uiIndexCapacity,
            indexCount * sizeof(ushort), BufferUsageFlags.IndexBufferBit);
        byte* vertexCursor = (byte*)_uiVertexMapped; byte* indexCursor = (byte*)_uiIndexMapped;
        _uiBatches.Clear(); uint vertexBase = 0, indexBase = 0;
        foreach (var list in frame.Lists)
        {
            fixed (DiagnosticsUiVertex* v = list.Vertices)
                System.Buffer.MemoryCopy(v, vertexCursor + (nuint)vertexBase * (uint)sizeof(DiagnosticsUiVertex),
                    (long)_uiVertexCapacity - (long)vertexBase * sizeof(DiagnosticsUiVertex), (long)list.Vertices.Length * sizeof(DiagnosticsUiVertex));
            fixed (ushort* indices = list.Indices)
                System.Buffer.MemoryCopy(indices, indexCursor + (nuint)indexBase * sizeof(ushort),
                    (long)_uiIndexCapacity - (long)indexBase * sizeof(ushort), (long)list.Indices.Length * sizeof(ushort));
            foreach (var command in list.Commands)
                _uiBatches.Add(new(command.ElementCount, indexBase, command.IndexOffset,
                    vertexBase + command.VertexOffset, command.ClipRectangle));
            vertexBase += (uint)list.Vertices.Length; indexBase += (uint)list.Indices.Length;
        }
        var hostBarrier = new MemoryBarrier
        { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.HostWriteBit,
          DstAccessMask = AccessFlags.VertexAttributeReadBit | AccessFlags.IndexReadBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.HostBit, PipelineStageFlags.VertexInputBit, 0,
            1, &hostBarrier, 0, null, 0, null);
    }

    private void DrawImGui(DiagnosticsUiFrame frame)
    {
        if (_overviewTargets!.ImGuiPipeline.Handle == 0 || frame.Lists.Count == 0 || _uiBatches.Count == 0) return;
        var viewport = new Viewport(0, 0, _extent.Width, _extent.Height, 0, 1);
        var fullScissor = new Rect2D(default, _extent);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _overviewTargets.ImGuiPipeline);
        var descriptor = _uiDescriptorSet;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _uiPipelineLayout, 0, 1, &descriptor, 0, null);
        _vk.CmdSetViewport(_command, 0, 1, &viewport);
        Silk.NET.Vulkan.Buffer vertexBuffer = _uiVertexBuffer; ulong vertexOffset = 0;
        _vk.CmdBindVertexBuffers(_command, 0, 1, &vertexBuffer, &vertexOffset);
        _vk.CmdBindIndexBuffer(_command, _uiIndexBuffer, 0, IndexType.Uint16);
        Vector2 display = frame.DisplaySize;
        _vk.CmdPushConstants(_command, _uiPipelineLayout, ShaderStageFlags.VertexBit, 0, 8, &display);
        foreach (var batch in _uiBatches)
        {
            float x0 = (batch.Clip.X - frame.DisplaySize.X * 0) * frame.FramebufferScale.X;
            float y0 = (batch.Clip.Y - frame.DisplaySize.Y * 0) * frame.FramebufferScale.Y;
            float x1 = batch.Clip.Z * frame.FramebufferScale.X, y1 = batch.Clip.W * frame.FramebufferScale.Y;
            int left = Math.Clamp((int)x0, 0, (int)_extent.Width), top = Math.Clamp((int)y0, 0, (int)_extent.Height);
            int right = Math.Clamp((int)x1, 0, (int)_extent.Width), bottom = Math.Clamp((int)y1, 0, (int)_extent.Height);
            if (right <= left || bottom <= top || batch.Elements == 0) continue;
            var scissor = new Rect2D(new(left, top), new((uint)(right-left), (uint)(bottom-top)));
            _vk.CmdSetScissor(_command, 0, 1, &scissor);
            _vk.CmdBindIndexBuffer(_command, _uiIndexBuffer, (ulong)batch.IndexBase * sizeof(ushort), IndexType.Uint16);
            _vk.CmdDrawIndexed(_command, batch.Elements, 1, batch.FirstIndex, (int)batch.VertexBase, 0);
        }
        _vk.CmdSetScissor(_command, 0, 1, &fullScissor);
    }

    private void EnsureImGuiHostBuffer(ref Silk.NET.Vulkan.Buffer buffer, ref DeviceMemory memory,
        ref void* mapped, ref ulong capacity, ulong needed, BufferUsageFlags usage)
    {
        if (capacity >= needed) return;
        DestroyImGuiBuffer(buffer, memory, mapped);
        capacity = Math.Max(4096, BitOperations.RoundUpToPowerOf2(needed));
        CreateImGuiHostBuffer(capacity, usage, out buffer, out memory, out mapped);
    }

    private void CreateImGuiHostBuffer(ulong size, BufferUsageFlags usage, out Silk.NET.Vulkan.Buffer buffer,
        out DeviceMemory memory, out void* mapped)
    {
        var info = new BufferCreateInfo
        { SType = StructureType.BufferCreateInfo, Size = size, Usage = usage, SharingMode = SharingMode.Exclusive };
        Check(_vk.CreateBuffer(_device, &info, null, out buffer), "create ImGui buffer");
        _vk.GetBufferMemoryRequirements(_device, buffer, out var requirements);
        uint type = FindMemoryType(requirements.MemoryTypeBits,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
        var allocation = new MemoryAllocateInfo
        { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = type };
        Check(_vk.AllocateMemory(_device, &allocation, null, out memory), "allocate ImGui buffer memory");
        Check(_vk.BindBufferMemory(_device, buffer, memory, 0), "bind ImGui buffer memory");
        void* mappedLocal = null;
        Check(_vk.MapMemory(_device, memory, 0, size, 0, &mappedLocal), "map ImGui buffer memory");
        mapped = mappedLocal;
    }

    private uint FindMemoryType(uint allowed, MemoryPropertyFlags flags)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice, out var properties);
        for (uint i = 0; i < properties.MemoryTypeCount; i++)
            if ((allowed & (1u << (int)i)) != 0 && properties.MemoryTypes[(int)i].PropertyFlags.HasFlag(flags)) return i;
        throw new InvalidOperationException($"No Vulkan memory type supports {flags}.");
    }

    private void DestroyImGuiBuffer(Silk.NET.Vulkan.Buffer buffer, DeviceMemory memory, void* mapped)
    {
        if (mapped != null && memory.Handle != 0) _vk.UnmapMemory(_device, memory);
        if (buffer.Handle != 0) _vk.DestroyBuffer(_device, buffer, null);
        if (memory.Handle != 0) _vk.FreeMemory(_device, memory, null);
    }

    private void DestroyImGuiResources()
    {
        DestroyImGuiBuffer(_uiVertexBuffer, _uiVertexMemory, _uiVertexMapped);
        DestroyImGuiBuffer(_uiIndexBuffer, _uiIndexMemory, _uiIndexMapped);
        DestroyImGuiBuffer(_uiStagingBuffer, _uiStagingMemory, _uiStagingMapped);
        if (_uiFontView.Handle != 0) _vk.DestroyImageView(_device, _uiFontView, null);
        if (_uiFontImage.Handle != 0) _vk.DestroyImage(_device, _uiFontImage, null);
        if (_uiFontMemory.Handle != 0) _vk.FreeMemory(_device, _uiFontMemory, null);
        if (_uiSampler.Handle != 0) _vk.DestroySampler(_device, _uiSampler, null);
        if (_uiDescriptorPool.Handle != 0) _vk.DestroyDescriptorPool(_device, _uiDescriptorPool, null);
        if (_uiSetLayout.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _uiSetLayout, null);
        if (_uiPipelineLayout.Handle != 0) _vk.DestroyPipelineLayout(_device, _uiPipelineLayout, null);
        if (_uiVertexShader.Handle != 0) _vk.DestroyShaderModule(_device, _uiVertexShader, null);
        if (_uiFragmentShader.Handle != 0) _vk.DestroyShaderModule(_device, _uiFragmentShader, null);
    }
}
