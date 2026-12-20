using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer : IDisposable
{
    private const string ValidationLayer = "VK_LAYER_KHRONOS_validation";
    private readonly Vk _vk = Vk.GetApi();
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private readonly bool _drawOverview;
    private readonly bool _surfaceComputeEnabled;
    private Instance _instance;
    private ExtDebugUtils? _debugUtils;
    private DebugUtilsMessengerEXT _messenger;
    private DebugUtilsMessengerCallbackFunctionEXT? _debugCallback;
    private KhrSurface _surfaceApi = null!;
    private SurfaceKHR _surface;
    private PhysicalDevice _physicalDevice;
    private Device _device;
    private KhrSwapchain _swapchainApi = null!;
    private Queue _queue;
    private uint _queueFamily;
    private uint _timestampBits;
    private float _timestampPeriod;
    private bool _memoryBudget;
    private bool _disposed;
    private int _validationMessages;

    public string DeviceName { get; private set; } = "";
    public uint DriverVersion { get; private set; }
    public bool ShutdownSucceeded { get; private set; }
    public int ValidationMessages => Volatile.Read(ref _validationMessages);

    public VulkanRenderer(IVkSurface windowSurface, bool validation, bool drawOverview = false, bool surfaceCompute = false)
    {
        _drawOverview = drawOverview;
        _surfaceComputeEnabled = surfaceCompute;
        try
        {
            CreateInstance(windowSurface, validation);
            if (!_vk.TryGetInstanceExtension(_instance, out _surfaceApi))
                throw new InvalidOperationException("VK_KHR_surface is unavailable.");

            _surface = windowSurface.Create<AllocationCallbacks>(new VkHandle(_instance.Handle), null).ToSurface();
            SelectDevice();
            CreateDevice();
            CreateFrameResources();
            if (_surfaceComputeEnabled)
                CreateSurfaceComputeShader();
            if (_drawOverview)
                CreateOverviewShaders();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void CreateInstance(IVkSurface windowSurface, bool validation)
    {
        byte** required = windowSurface.GetRequiredExtensions(out uint requiredCount);
        if (required == null || requiredCount == 0)
            throw new InvalidOperationException("The window platform did not provide Vulkan surface extensions.");

        byte** extensions = stackalloc byte*[(int)requiredCount + 2];
        for (int i = 0; i < requiredCount; i++)
            extensions[i] = required[i];

        var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Vk.Version12 };
        var createInfo = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo,
            PApplicationInfo = &application,
            EnabledExtensionCount = requiredCount,
            PpEnabledExtensionNames = extensions,
        };

        fixed (byte* layerName = "VK_LAYER_KHRONOS_validation\0"u8)
        fixed (byte* debugName = "VK_EXT_debug_utils\0"u8)
        fixed (byte* validationFeaturesName = "VK_EXT_validation_features\0"u8)
        {
            byte* layerPointer = layerName;
            DebugUtilsMessengerCreateInfoEXT debugInfo = default;
            ValidationFeatureEnableEXT sync = ValidationFeatureEnableEXT.SynchronizationValidationExt;
            var validationFeatures = new ValidationFeaturesEXT
            {
                SType = StructureType.ValidationFeaturesExt,
                PNext = &debugInfo,
                EnabledValidationFeatureCount = 1,
                PEnabledValidationFeatures = &sync,
            };
            if (validation)
            {
                if (!HasValidationLayer())
                    throw new InvalidOperationException($"Install the Vulkan SDK or expose {ValidationLayer} with VK_LAYER_PATH.");

                _debugCallback = OnValidationMessage;
                debugInfo = new DebugUtilsMessengerCreateInfoEXT
                {
                    SType = StructureType.DebugUtilsMessengerCreateInfoExt,
                    MessageSeverity = DebugUtilsMessageSeverityFlagsEXT.WarningBitExt |
                        DebugUtilsMessageSeverityFlagsEXT.ErrorBitExt,
                    MessageType = DebugUtilsMessageTypeFlagsEXT.ValidationBitExt |
                        DebugUtilsMessageTypeFlagsEXT.PerformanceBitExt,
                    PfnUserCallback = _debugCallback,
                };
                extensions[requiredCount] = debugName;
                extensions[requiredCount + 1] = validationFeaturesName;
                createInfo.EnabledExtensionCount += 2;
                createInfo.EnabledLayerCount = 1;
                createInfo.PpEnabledLayerNames = &layerPointer;
                createInfo.PNext = &validationFeatures;
            }

            Check(_vk.CreateInstance(&createInfo, null, out _instance), "create Vulkan 1.2 instance");
            _vk.CurrentInstance = _instance;

            if (validation)
            {
                if (!_vk.TryGetInstanceExtension(_instance, out _debugUtils))
                    throw new InvalidOperationException("VK_EXT_debug_utils is required for validation.");
                Check(_debugUtils!.CreateDebugUtilsMessenger(_instance, &debugInfo, null, out _messenger),
                    "create validation messenger");
            }
        }
    }

    private bool HasValidationLayer()
    {
        uint count = 0;
        Check(_vk.EnumerateInstanceLayerProperties(&count, null), "count instance layers");
        var layers = new LayerProperties[count];
        fixed (LayerProperties* entries = layers)
        {
            Check(_vk.EnumerateInstanceLayerProperties(&count, entries), "enumerate instance layers");
            for (int i = 0; i < count; i++)
                if (Marshal.PtrToStringUTF8((nint)entries[i].LayerName) == ValidationLayer)
                    return true;
        }

        return false;
    }

    private uint OnValidationMessage(DebugUtilsMessageSeverityFlagsEXT severity, DebugUtilsMessageTypeFlagsEXT type,
        DebugUtilsMessengerCallbackDataEXT* data, void* userData)
    {
        Interlocked.Increment(ref _validationMessages);
        Console.Error.WriteLine($"Vulkan {severity} ({type}): {Marshal.PtrToStringUTF8((nint)data->PMessage)}");
        return Vk.False;
    }

    private void SelectDevice()
    {
        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, &count, null), "count physical devices");
        var candidates = new PhysicalDevice[count];
        fixed (PhysicalDevice* devices = candidates)
            Check(_vk.EnumeratePhysicalDevices(_instance, &count, devices), "enumerate physical devices");

        int bestRank = -1;
        foreach (PhysicalDevice candidate in candidates.AsSpan(0, (int)count))
        {
            _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            int rank = properties.DeviceType == PhysicalDeviceType.DiscreteGpu ? 1 : 0;
            if (rank <= bestRank || properties.ApiVersion < Vk.Version12)
                continue;

            (bool swapchain, bool memoryBudget) = QueryDeviceExtensions(candidate);
            if (!swapchain)
                continue;

            uint familyCount = 0;
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &familyCount, null);
            var families = new QueueFamilyProperties[familyCount];
            fixed (QueueFamilyProperties* entries = families)
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &familyCount, entries);

            for (uint i = 0; i < familyCount; i++)
            {
                QueueFamilyProperties family = families[i];
                QueueFlags requiredQueues = QueueFlags.GraphicsBit | (_surfaceComputeEnabled ? QueueFlags.ComputeBit : 0);
                if (family.QueueCount == 0 || !family.QueueFlags.HasFlag(requiredQueues) ||
                    family.TimestampValidBits == 0)
                    continue;

                Check(_surfaceApi.GetPhysicalDeviceSurfaceSupport(candidate, i, _surface, out var supported),
                    "query presentation support");
                if (!supported)
                    continue;

                Check(_surfaceApi.GetPhysicalDeviceSurfaceCapabilities(candidate, _surface, out var capabilities),
                    "query surface capabilities");
                if (!capabilities.SupportedUsageFlags.HasFlag(SwapchainUsage) ||
                    ChooseSurfaceFormat(candidate) is null)
                    break;
                if (_drawOverview)
                {
                    _vk.GetPhysicalDeviceFormatProperties(candidate, Format.D32Sfloat, out var depth);
                    if (!depth.OptimalTilingFeatures.HasFlag(FormatFeatureFlags.DepthStencilAttachmentBit))
                        break;
                }

                bestRank = rank;
                _physicalDevice = candidate;
                _memoryBudget = memoryBudget;
                _queueFamily = i;
                _timestampBits = family.TimestampValidBits;
                _timestampPeriod = properties.Limits.TimestampPeriod;
                DeviceName = Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? "Unknown GPU";
                DriverVersion = properties.DriverVersion;
                break;
            }
        }

        if (bestRank < 0)
            throw new InvalidOperationException("No Vulkan 1.2 device supports the required graphics and FIFO surface attachments.");
    }

    private (bool Swapchain, bool MemoryBudget) QueryDeviceExtensions(PhysicalDevice candidate)
    {
        uint count = 0;
        Check(_vk.EnumerateDeviceExtensionProperties(candidate, (byte*)null, &count, null), "count device extensions");
        var extensions = new ExtensionProperties[count];
        bool swapchain = false;
        bool memoryBudget = false;
        fixed (ExtensionProperties* entries = extensions)
        {
            Check(_vk.EnumerateDeviceExtensionProperties(candidate, (byte*)null, &count, entries), "enumerate device extensions");
            for (int i = 0; i < count; i++)
            {
                string? name = Marshal.PtrToStringUTF8((nint)entries[i].ExtensionName);
                swapchain |= name == KhrSwapchain.ExtensionName;
                memoryBudget |= name == "VK_EXT_memory_budget";
            }
        }

        return (swapchain, memoryBudget);
    }

    private void CreateDevice()
    {
        float priority = 1;
        var queueInfo = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo,
            QueueFamilyIndex = _queueFamily,
            QueueCount = 1,
            PQueuePriorities = &priority,
        };

        fixed (byte* swapchainName = "VK_KHR_swapchain\0"u8)
        fixed (byte* memoryBudgetName = "VK_EXT_memory_budget\0"u8)
        {
            byte** extensions = stackalloc byte*[2] { swapchainName, memoryBudgetName };
            var createInfo = new DeviceCreateInfo
            {
                SType = StructureType.DeviceCreateInfo,
                QueueCreateInfoCount = 1,
                PQueueCreateInfos = &queueInfo,
                EnabledExtensionCount = _memoryBudget ? 2u : 1u,
                PpEnabledExtensionNames = extensions,
            };
            Check(_vk.CreateDevice(_physicalDevice, &createInfo, null, out _device), "create Vulkan device");
        }

        _vk.CurrentDevice = _device;
        if (!_vk.TryGetDeviceExtension(_instance, _device, out _swapchainApi))
            throw new InvalidOperationException("VK_KHR_swapchain is unavailable.");
        _vk.GetDeviceQueue(_device, _queueFamily, 0, out _queue);
    }

    public ulong? ReadDeviceLocalHeapUsageBytes()
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_memoryBudget)
            return null;

        var budget = new PhysicalDeviceMemoryBudgetPropertiesEXT
        {
            SType = StructureType.PhysicalDeviceMemoryBudgetPropertiesExt,
        };
        var properties = new PhysicalDeviceMemoryProperties2
        {
            SType = StructureType.PhysicalDeviceMemoryProperties2,
            PNext = &budget,
        };
        _vk.GetPhysicalDeviceMemoryProperties2(_physicalDevice, &properties);

        ulong total = 0;
        for (int i = 0; i < properties.MemoryProperties.MemoryHeapCount; i++)
            if (properties.MemoryProperties.MemoryHeaps[i].Flags.HasFlag(MemoryHeapFlags.DeviceLocalBit))
                total += budget.HeapUsage[i];

        return total;
    }

    public void Dispose()
    {
        AssertOwnerThread();
        if (_disposed)
            return;

        _disposed = true;
        Result drainResult = Result.Success;
        if (_device.Handle != 0)
        {
            // Device loss still permits destruction of the handles.
            drainResult = _vk.DeviceWaitIdle(_device);
            if (drainResult != Result.Success)
                Console.Error.WriteLine($"Vulkan device drain during shutdown: {drainResult}");

            DestroySwapchain(_swapchain, _presentReady, _overviewTargets);
            DestroyCaptureBuffer();
            DestroyFrameResources();
            DestroyOverviewShaders();
            DestroyImGuiResources();
            DestroySurfaceCompute();
            _swapchainApi?.Dispose();
            _vk.DestroyDevice(_device, null);
        }

        if (_surface.Handle != 0)
            _surfaceApi.DestroySurface(_instance, _surface, null);
        _surfaceApi?.Dispose();
        if (_messenger.Handle != 0)
            _debugUtils!.DestroyDebugUtilsMessenger(_instance, _messenger, null);
        _debugUtils?.Dispose();
        if (_instance.Handle != 0)
            _vk.DestroyInstance(_instance, null);
        GC.KeepAlive(_debugCallback);
        _vk.Dispose();
        ShutdownSucceeded = drainResult == Result.Success;
    }

    private void AssertOwnerThread()
    {
        if (_ownerThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Vulkan resources belong to the render thread.");
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success)
            throw new InvalidOperationException($"Failed to {operation}: {result}.");
    }
}
