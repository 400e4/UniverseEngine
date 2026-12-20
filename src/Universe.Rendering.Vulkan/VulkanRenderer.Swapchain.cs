using Silk.NET.Vulkan;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private SwapchainKHR _swapchain;
    private Image[] _images = [];
    private Semaphore[] _presentReady = [];
    private Extent2D _extent;
    private Format _swapchainFormat;
    private bool _recreate = true;
    private (uint Width, uint Height) _requestedSize;
    private OverviewTargets? _overviewTargets;

    private ImageUsageFlags SwapchainUsage => _drawOverview
        ? ImageUsageFlags.ColorAttachmentBit | (_capturePath is null ? 0 : ImageUsageFlags.TransferSrcBit) : ImageUsageFlags.TransferDstBit;

    public uint Width => _extent.Width;
    public uint Height => _extent.Height;
    public int SwapchainGeneration { get; private set; }

    private SurfaceFormatKHR? ChooseSurfaceFormat(PhysicalDevice device)
    {
        uint count = 0;
        Check(_surfaceApi.GetPhysicalDeviceSurfaceFormats(device, _surface, &count, null), "count surface formats");
        var formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* entries = formats)
            Check(_surfaceApi.GetPhysicalDeviceSurfaceFormats(device, _surface, &count, entries), "enumerate surface formats");

        SurfaceFormatKHR? fallback = null;
        foreach (SurfaceFormatKHR format in formats.AsSpan(0, (int)count))
        {
            if (format.Format == Format.Undefined)
                return new SurfaceFormatKHR(Format.B8G8R8A8Unorm, format.ColorSpace);
            if (format.Format is Format.B8G8R8A8Srgb or Format.R8G8B8A8Srgb && _drawOverview)
                return format;
            if (format.Format is Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm or Format.B8G8R8A8Srgb or Format.R8G8B8A8Srgb)
                fallback ??= format;
        }

        return fallback;
    }

    private bool EnsureSwapchain(uint width, uint height)
    {
        if (!_recreate && _requestedSize == (width, height))
            return true;

        Check(_surfaceApi.GetPhysicalDeviceSurfaceCapabilities(_physicalDevice, _surface, out var caps),
            "query swapchain capabilities");
        Extent2D extent = caps.CurrentExtent.Width != uint.MaxValue
            ? caps.CurrentExtent
            : new Extent2D(Math.Clamp(width, caps.MinImageExtent.Width, caps.MaxImageExtent.Width),
                Math.Clamp(height, caps.MinImageExtent.Height, caps.MaxImageExtent.Height));
        if (extent.Width == 0 || extent.Height == 0)
            return false;

        SurfaceFormatKHR format = ChooseSurfaceFormat(_physicalDevice)
            ?? throw new InvalidOperationException("No supported 32-bit surface format.");
        uint imageCount = caps.MinImageCount + 1;
        if (caps.MaxImageCount != 0)
            imageCount = Math.Min(imageCount, caps.MaxImageCount);

        var createInfo = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr,
            Surface = _surface,
            MinImageCount = imageCount,
            ImageFormat = format.Format,
            ImageColorSpace = format.ColorSpace,
            ImageExtent = extent,
            ImageArrayLayers = 1,
            ImageUsage = SwapchainUsage,
            ImageSharingMode = SharingMode.Exclusive,
            PreTransform = caps.CurrentTransform,
            CompositeAlpha = ChooseCompositeAlpha(caps.SupportedCompositeAlpha),
            PresentMode = PresentModeKHR.FifoKhr,
            Clipped = true,
            OldSwapchain = _swapchain,
        };

        // A submit fence cannot certify that presentation released its wait semaphores.
        // Drain only during replacement and shutdown. Ordinary frames use a submit fence.
        if (_swapchain.Handle != 0)
            Check(_vk.DeviceWaitIdle(_device), "drain old swapchain");

        SwapchainKHR replacement = default;
        Semaphore[] semaphores = [];
        OverviewTargets? targets = null;
        try
        {
            Check(_swapchainApi.CreateSwapchain(_device, &createInfo, null, out replacement), "create swapchain");
            imageCount = 0;
            Check(_swapchainApi.GetSwapchainImages(_device, replacement, &imageCount, null), "count swapchain images");
            var images = new Image[imageCount];
            fixed (Image* entries = images)
                Check(_swapchainApi.GetSwapchainImages(_device, replacement, &imageCount, entries), "enumerate swapchain images");

            semaphores = new Semaphore[imageCount];
            for (int i = 0; i < semaphores.Length; i++)
                semaphores[i] = CreateSemaphore();

            if (_drawOverview)
            {
                targets = CreateOverviewTargets(images, format.Format, extent);
                if (_uiEnabled) targets.ImGuiPipeline = CreateImGuiPipeline(targets.Pass);
            }

            DestroySwapchain(_swapchain, _presentReady, _overviewTargets);
            _swapchain = replacement;
            _images = images;
            _presentReady = semaphores;
            _overviewTargets = targets;
            _extent = extent;
            _swapchainFormat = format.Format;
            _requestedSize = (width, height);
            _recreate = false;
            SwapchainGeneration++;
            return true;
        }
        catch
        {
            DestroySwapchain(replacement, semaphores, targets);
            throw;
        }
    }

    private static CompositeAlphaFlagsKHR ChooseCompositeAlpha(CompositeAlphaFlagsKHR supported)
    {
        if (supported.HasFlag(CompositeAlphaFlagsKHR.OpaqueBitKhr))
            return CompositeAlphaFlagsKHR.OpaqueBitKhr;
        if (supported.HasFlag(CompositeAlphaFlagsKHR.PreMultipliedBitKhr))
            return CompositeAlphaFlagsKHR.PreMultipliedBitKhr;
        if (supported.HasFlag(CompositeAlphaFlagsKHR.PostMultipliedBitKhr))
            return CompositeAlphaFlagsKHR.PostMultipliedBitKhr;
        return CompositeAlphaFlagsKHR.InheritBitKhr;
    }

    private void DestroySwapchain(SwapchainKHR swapchain, Semaphore[] semaphores, OverviewTargets? targets)
    {
        if (targets is not null)
            DestroyOverviewTargets(targets);
        foreach (Semaphore semaphore in semaphores)
            if (semaphore.Handle != 0)
                _vk.DestroySemaphore(_device, semaphore, null);

        if (swapchain.Handle != 0)
            _swapchainApi.DestroySwapchain(_device, swapchain, null);
    }
}
