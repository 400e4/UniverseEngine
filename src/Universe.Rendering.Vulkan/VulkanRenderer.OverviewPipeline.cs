using Silk.NET.Shaderc;
using Silk.NET.Vulkan;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private const ShaderStageFlags OverviewStages = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;
    private ShaderModule _overviewVertex;
    private ShaderModule _overviewFragment;
    private PipelineLayout _overviewLayout;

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

        var range = new PushConstantRange(OverviewStages, 0, (uint)sizeof(OverviewDraw));
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &range,
        };
        Check(_vk.CreatePipelineLayout(_device, &layoutInfo, null, out _overviewLayout), "create overview pipeline layout");
    }

    private ShaderModule CompileShader(Shaderc shaderc, Compiler* compiler, string file, ShaderKind kind)
    {
        using var stream = typeof(VulkanRenderer).Assembly.GetManifestResourceStream(file)
            ?? throw new InvalidOperationException($"Missing embedded shader {file}.");
        using var reader = new StreamReader(stream);
        string source = reader.ReadToEnd();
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
    }
}
