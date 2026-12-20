using Silk.NET.Vulkan;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private const Format OverviewDepthFormat = Format.D32Sfloat;
    public ulong OverviewDepthAllocationBytes => _overviewTargets?.DepthAllocationBytes ?? 0;

    private sealed class OverviewTargets(int count, Format format)
    {
        public readonly ImageView[] Views = new ImageView[count];
        public readonly Framebuffer[] Framebuffers = new Framebuffer[count];
        public readonly bool ManualGamma = format is Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm;
        public Image Depth;
        public DeviceMemory DepthMemory;
        public ulong DepthAllocationBytes;
        public ImageView DepthView;
        public RenderPass Pass;
        public Pipeline Pipeline;
        public Pipeline ImGuiPipeline;
    }

    private OverviewTargets CreateOverviewTargets(Image[] images, Format color, Extent2D extent)
    {
        var targets = new OverviewTargets(images.Length, color);
        try
        {
            targets.Pass = CreateOverviewPass(color);
            targets.Pipeline = CreateOverviewPipeline(targets.Pass);
            CreateOverviewDepth(targets, extent);
            ImageView* attachments = stackalloc ImageView[2];
            attachments[1] = targets.DepthView;
            for (int i = 0; i < images.Length; i++)
            {
                targets.Views[i] = CreateAttachmentView(images[i], color, ImageAspectFlags.ColorBit);
                attachments[0] = targets.Views[i];
                var info = new FramebufferCreateInfo
                {
                    SType = StructureType.FramebufferCreateInfo, RenderPass = targets.Pass,
                    AttachmentCount = 2, PAttachments = attachments, Width = extent.Width, Height = extent.Height, Layers = 1,
                };
                Check(_vk.CreateFramebuffer(_device, &info, null, out targets.Framebuffers[i]), "create overview framebuffer");
            }
            return targets;
        }
        catch
        {
            DestroyOverviewTargets(targets);
            throw;
        }
    }

    private RenderPass CreateOverviewPass(Format color)
    {
        var attachments = stackalloc AttachmentDescription[2]
        {
            new()
            {
                Format = color, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store, StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined,
                FinalLayout = ImageLayout.PresentSrcKhr,
            },
            new()
            {
                Format = OverviewDepthFormat, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.DontCare, StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined,
                FinalLayout = ImageLayout.DepthStencilAttachmentOptimal,
            },
        };
        var colorRef = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var depthRef = new AttachmentReference(1, ImageLayout.DepthStencilAttachmentOptimal);
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &colorRef,
            PDepthStencilAttachment = &depthRef,
        };
        const PipelineStageFlags stages = PipelineStageFlags.ColorAttachmentOutputBit
            | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        var dependency = new SubpassDependency
        {
            SrcSubpass = Vk.SubpassExternal, DstSubpass = 0, SrcStageMask = stages, DstStageMask = stages,
            DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit,
        };
        var info = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo, AttachmentCount = 2, PAttachments = attachments,
            SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 1, PDependencies = &dependency,
        };
        Check(_vk.CreateRenderPass(_device, &info, null, out var pass), "create overview render pass");
        return pass;
    }

    private void CreateOverviewDepth(OverviewTargets targets, Extent2D extent)
    {
        var info = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = OverviewDepthFormat,
            Extent = new(extent.Width, extent.Height, 1), MipLevels = 1, ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal,
            Usage = ImageUsageFlags.DepthStencilAttachmentBit, SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        Check(_vk.CreateImage(_device, &info, null, out targets.Depth), "create overview depth image");
        _vk.GetImageMemoryRequirements(_device, targets.Depth, out var requirements);
        _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice, out var memory);
        for (uint i = 0; i < memory.MemoryTypeCount; i++)
        {
            if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0
                || !memory.MemoryTypes[(int)i].PropertyFlags.HasFlag(MemoryPropertyFlags.DeviceLocalBit))
                continue;
            var allocate = new MemoryAllocateInfo
            {
                SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = i,
            };
            Check(_vk.AllocateMemory(_device, &allocate, null, out targets.DepthMemory), "allocate overview depth memory");
            targets.DepthAllocationBytes = requirements.Size;
            Check(_vk.BindImageMemory(_device, targets.Depth, targets.DepthMemory, 0), "bind overview depth memory");
            targets.DepthView = CreateAttachmentView(targets.Depth, OverviewDepthFormat, ImageAspectFlags.DepthBit);
            return;
        }
        throw new InvalidOperationException("No device-local memory type is available for overview depth.");
    }

    private ImageView CreateAttachmentView(Image image, Format format, ImageAspectFlags aspect)
    {
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo, Image = image, ViewType = ImageViewType.Type2D, Format = format,
            SubresourceRange = new(aspect, 0, 1, 0, 1),
        };
        Check(_vk.CreateImageView(_device, &info, null, out var view), "create overview attachment view");
        return view;
    }

    private void DestroyOverviewTargets(OverviewTargets targets)
    {
        foreach (var framebuffer in targets.Framebuffers)
            if (framebuffer.Handle != 0)
                _vk.DestroyFramebuffer(_device, framebuffer, null);
        foreach (var view in targets.Views)
            if (view.Handle != 0)
                _vk.DestroyImageView(_device, view, null);
        if (targets.DepthView.Handle != 0)
            _vk.DestroyImageView(_device, targets.DepthView, null);
        if (targets.Depth.Handle != 0)
            _vk.DestroyImage(_device, targets.Depth, null);
        if (targets.DepthMemory.Handle != 0)
            _vk.FreeMemory(_device, targets.DepthMemory, null);
        if (targets.Pipeline.Handle != 0)
            _vk.DestroyPipeline(_device, targets.Pipeline, null);
        if (targets.ImGuiPipeline.Handle != 0)
            _vk.DestroyPipeline(_device, targets.ImGuiPipeline, null);
        if (targets.Pass.Handle != 0)
            _vk.DestroyRenderPass(_device, targets.Pass, null);
    }
}
