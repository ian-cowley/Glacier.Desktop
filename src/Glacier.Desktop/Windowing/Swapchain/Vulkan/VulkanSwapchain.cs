namespace Glacier.Desktop.Windowing.Swapchain.Vulkan;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Desktop.Windowing.Platform.Linux;
using Glacier.Desktop.Windowing.Platform.Win32;

/// <summary>
/// Real Vulkan WSI presentation swapchain creating a <c>VkInstance</c>, <c>VkSurfaceKHR</c>
/// (Win32/Xlib/Wayland/Android), <c>VkPhysicalDevice</c>, <c>VkDevice</c>, <c>VkQueue</c>,
/// <c>VkSwapchainKHR</c>, per-frame semaphores/fences, and host-visible coherent staging buffers
/// for <see cref="CurrentBackBuffer"/> while exposing <see cref="AcquireNativeTarget"/> /
/// <see cref="PresentNativeTarget"/> for zero-copy GPU rendering.
/// </summary>
public sealed unsafe class VulkanSwapchain : IGpuSwapchain
{
    private const int MaxFramesInFlight = 2;

    private readonly SwapchainDescription _description;
    private readonly IntPtr _windowHandle;
    private readonly IntPtr _displayHandle;

    private IntPtr _vulkanLib;
    private delegate* unmanaged<IntPtr, byte*, IntPtr> _vkGetInstanceProcAddr;
    private delegate* unmanaged<IntPtr, byte*, IntPtr> _vkGetDeviceProcAddr;

    private IntPtr _vkInstance;
    private ulong _vkSurface;
    private IntPtr _vkPhysicalDevice;
    private IntPtr _vkDevice;
    private IntPtr _vkQueue;
    private uint _queueFamilyIndex;
    private ulong _vkSwapchain;

    private ulong[] _swapchainImages = [];
    private ulong[] _swapchainImageViews = [];
    private ulong _vkCommandPool;
    private readonly IntPtr[] _cmdBuffers = new IntPtr[MaxFramesInFlight];
    private readonly ulong[] _imageAvailableSemaphores = new ulong[MaxFramesInFlight];
    private readonly ulong[] _renderFinishedSemaphores = new ulong[MaxFramesInFlight];
    private readonly ulong[] _inFlightFences = new ulong[MaxFramesInFlight];
    private readonly ulong[] _stagingBuffers = new ulong[MaxFramesInFlight];
    private readonly ulong[] _stagingMemories = new ulong[MaxFramesInFlight];
    private readonly IntPtr[] _stagingMappedPtrs = new IntPtr[MaxFramesInFlight];

    private int _width;
    private int _height;
    private nuint _bufferByteSize;
    private int _vkFormat;
    private int _vkColorSpace;
    private SwapchainPixelFormat _pixelFormat;
    private SwapchainColorSpace _colorSpace;
    private int _presentMode;
    private bool _hdrMetadataExtEnabled;
    private int _frameSlot;
    private uint _acquiredImageIndex;
    private bool _nativeTargetAcquired;
    private bool _disposed;
    private ulong _presentCount;

    // Instance & Device function pointers resolved via vkGetInstanceProcAddr / vkGetDeviceProcAddr
    private delegate* unmanaged<IntPtr, IntPtr, void> _vkDestroyInstance;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroySurfaceKHR;
    private delegate* unmanaged<IntPtr, uint*, IntPtr*, int> _vkEnumeratePhysicalDevices;
    private delegate* unmanaged<IntPtr, uint*, VulkanInterop.VkQueueFamilyProperties*, void> _vkGetPhysicalDeviceQueueFamilyProperties;
    private delegate* unmanaged<IntPtr, void*, void> _vkGetPhysicalDeviceMemoryProperties;
    private delegate* unmanaged<IntPtr, uint, ulong, uint*, int> _vkGetPhysicalDeviceSurfaceSupportKHR;
    private delegate* unmanaged<IntPtr, ulong, VulkanInterop.VkSurfaceCapabilitiesKHR*, int> _vkGetPhysicalDeviceSurfaceCapabilitiesKHR;
    private delegate* unmanaged<IntPtr, ulong, uint*, VulkanInterop.VkSurfaceFormatKHR*, int> _vkGetPhysicalDeviceSurfaceFormatsKHR;
    private delegate* unmanaged<IntPtr, ulong, uint*, int*, int> _vkGetPhysicalDeviceSurfacePresentModesKHR;
    private delegate* unmanaged<IntPtr, byte*, uint*, VulkanInterop.VkExtensionProperties*, int> _vkEnumerateDeviceExtensionProperties;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkDeviceCreateInfo*, IntPtr, out IntPtr, int> _vkCreateDevice;
    private delegate* unmanaged<IntPtr, IntPtr, void> _vkDestroyDevice;
    private delegate* unmanaged<IntPtr, uint, uint, out IntPtr, void> _vkGetDeviceQueue;
    private delegate* unmanaged<IntPtr, int> _vkDeviceWaitIdle;

    private delegate* unmanaged<IntPtr, VulkanInterop.VkSwapchainCreateInfoKHR*, IntPtr, out ulong, int> _vkCreateSwapchainKHR;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroySwapchainKHR;
    private delegate* unmanaged<IntPtr, ulong, uint*, ulong*, int> _vkGetSwapchainImagesKHR;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, ulong, out uint, int> _vkAcquireNextImageKHR;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkPresentInfoKHR*, int> _vkQueuePresentKHR;

    private delegate* unmanaged<IntPtr, VulkanInterop.VkImageViewCreateInfo*, IntPtr, out ulong, int> _vkCreateImageView;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyImageView;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkBufferCreateInfo*, IntPtr, out ulong, int> _vkCreateBuffer;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyBuffer;
    private delegate* unmanaged<IntPtr, ulong, out VulkanInterop.VkMemoryRequirements, void> _vkGetBufferMemoryRequirements;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkMemoryAllocateInfo*, IntPtr, out ulong, int> _vkAllocateMemory;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkFreeMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _vkBindBufferMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int> _vkMapMemory;
    private delegate* unmanaged<IntPtr, ulong, void> _vkUnmapMemory;

    private delegate* unmanaged<IntPtr, VulkanInterop.VkCommandPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateCommandPool;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyCommandPool;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkCommandBufferAllocateInfo*, IntPtr*, int> _vkAllocateCommandBuffers;
    private delegate* unmanaged<IntPtr, uint, int> _vkResetCommandBuffer;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkCommandBufferBeginInfo*, int> _vkBeginCommandBuffer;
    private delegate* unmanaged<IntPtr, int> _vkEndCommandBuffer;
    private delegate* unmanaged<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VulkanInterop.VkImageMemoryBarrier*, void> _vkCmdPipelineBarrier;
    private delegate* unmanaged<IntPtr, ulong, ulong, int, uint, VulkanInterop.VkBufferImageCopy*, void> _vkCmdCopyBufferToImage;

    private delegate* unmanaged<IntPtr, VulkanInterop.VkSemaphoreCreateInfo*, IntPtr, out ulong, int> _vkCreateSemaphore;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroySemaphore;
    private delegate* unmanaged<IntPtr, VulkanInterop.VkFenceCreateInfo*, IntPtr, out ulong, int> _vkCreateFence;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyFence;
    private delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int> _vkWaitForFences;
    private delegate* unmanaged<IntPtr, uint, ulong*, int> _vkResetFences;
    private delegate* unmanaged<IntPtr, uint, VulkanInterop.VkSubmitInfo*, ulong, int> _vkQueueSubmit;
    private delegate* unmanaged<IntPtr, uint, ulong*, VulkanInterop.VkHdrMetadataEXT*, void> _vkSetHdrMetadataEXT;

    public static bool IsSupported
    {
        get
        {
            if (!VulkanInterop.TryLoadVulkanLoader(out IntPtr lib))
            {
                return false;
            }
            bool hasCreate = NativeLibrary.TryGetExport(lib, "vkCreateInstance", out _) &&
                             NativeLibrary.TryGetExport(lib, "vkGetInstanceProcAddr", out _);
            NativeLibrary.Free(lib);
            return hasCreate;
        }
    }

    public int Width => _width;
    public int Height => _height;
    public int BufferCount => _swapchainImages.Length;
    public nuint BufferByteSize => _bufferByteSize;
    public int PresentMode => _presentMode;
    public IntPtr InstanceHandle => _vkInstance;
    public ulong SurfaceHandle => _vkSurface;
    public ulong SwapchainHandle => _vkSwapchain;
    public ulong PresentCount => _presentCount;

    public SwapchainBackend BackendKind => SwapchainBackend.Vulkan;
    public SwapchainColorSpace ColorSpace => _colorSpace;
    public SwapchainPixelFormat PixelFormat => _pixelFormat;
    public float DpiScale => _description.DpiScale;
    public IntPtr NativeDevice => _vkDevice;
    public IntPtr NativePhysicalDevice => _vkPhysicalDevice;
    public IntPtr NativeQueue => _vkQueue;
    public bool IsNativeTargetAcquired => _nativeTargetAcquired;

    public IntPtr CurrentBackBuffer
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _stagingMappedPtrs[_frameSlot];
        }
    }

    /// <summary>
    /// Gets the current frame's <c>VkSemaphore</c> (image-available) handle for GPU queue synchronization.
    /// </summary>
    public IntPtr CurrentSemaphore
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return (IntPtr)_imageAvailableSemaphores[_frameSlot];
        }
    }

    public VulkanSwapchain(IWindow window, SwapchainDescription desc)
        : this(
            window?.NativeHandle ?? throw new ArgumentNullException(nameof(window)),
            ExtractDisplayHandle(window),
            desc)
    {
    }

    public VulkanSwapchain(IntPtr surface, SwapchainDescription desc)
        : this(surface, IntPtr.Zero, desc)
    {
    }

    private VulkanSwapchain(IntPtr windowHandle, IntPtr displayHandle, SwapchainDescription desc)
    {
        if (windowHandle == IntPtr.Zero)
        {
            throw new ArgumentException("Invalid native window handle for Vulkan WSI surface.", nameof(windowHandle));
        }
        if (OperatingSystem.IsWindows() && !User32.IsWindow(windowHandle))
        {
            throw new ArgumentException("A valid native Win32 HWND is required to create a VulkanSwapchain.", nameof(windowHandle));
        }
        if (desc.Width <= 0 || desc.Height <= 0)
        {
            throw new ArgumentException("Swapchain dimensions must be positive non-zero.", nameof(desc));
        }

        _windowHandle = windowHandle;
        _displayHandle = displayHandle;
        _description = desc;
        _width = desc.Width;
        _height = desc.Height;

        if (!VulkanInterop.TryLoadVulkanLoader(out _vulkanLib))
        {
            throw new PlatformNotSupportedException("Vulkan runtime loader (vulkan-1.dll / libvulkan.so.1) is not installed on this system.");
        }

        try
        {
            InitializeInstanceAndSurface();
            SelectPhysicalDeviceAndCreateDevice();
            CreateSyncAndCommandResources();
            CreateSwapchainAndViews(vsync: true);
            AllocateStagingBuffers(_width, _height);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static IntPtr ExtractDisplayHandle(IWindow window)
    {
        return window switch
        {
            X11Window x11 => x11.DisplayHandle,
            WaylandWindow wl => wl.DisplayHandle,
            _ => IntPtr.Zero
        };
    }

    private IntPtr GetInstanceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* pName = utf8)
        {
            IntPtr fn = _vkGetInstanceProcAddr(_vkInstance, pName);
            if (fn == IntPtr.Zero)
            {
                throw new PlatformNotSupportedException($"Vulkan entry point '{name}' is unavailable.");
            }
            return fn;
        }
    }

    private IntPtr TryGetInstanceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* pName = utf8)
        {
            return _vkGetInstanceProcAddr(_vkInstance, pName);
        }
    }

    private IntPtr GetDeviceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* pName = utf8)
        {
            IntPtr fn = _vkGetDeviceProcAddr(_vkDevice, pName);
            if (fn == IntPtr.Zero)
            {
                throw new PlatformNotSupportedException($"Vulkan device entry point '{name}' is unavailable.");
            }
            return fn;
        }
    }

    private IntPtr TryGetDeviceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* pName = utf8)
        {
            return _vkGetDeviceProcAddr(_vkDevice, pName);
        }
    }

    private void InitializeInstanceAndSurface()
    {
        if (!NativeLibrary.TryGetExport(_vulkanLib, "vkGetInstanceProcAddr", out IntPtr gipa) ||
            !NativeLibrary.TryGetExport(_vulkanLib, "vkCreateInstance", out IntPtr createFn) ||
            !NativeLibrary.TryGetExport(_vulkanLib, "vkDestroyInstance", out IntPtr destroyFn))
        {
            throw new PlatformNotSupportedException("Vulkan loader is missing required instance entry points.");
        }

        _vkGetInstanceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)gipa;
        var vkCreateInstance = (delegate* unmanaged<VulkanInterop.VkInstanceCreateInfo*, IntPtr, out IntPtr, int>)createFn;
        _vkDestroyInstance = (delegate* unmanaged<IntPtr, IntPtr, void>)destroyFn;

        bool hasColorspaceExt = false;
        if (NativeLibrary.TryGetExport(_vulkanLib, "vkEnumerateInstanceExtensionProperties", out IntPtr enumInstExtFn))
        {
            var enumInstExts = (delegate* unmanaged<byte*, uint*, VulkanInterop.VkExtensionProperties*, int>)enumInstExtFn;
            uint extCount = 0;
            if (enumInstExts(null, &extCount, null) == VulkanInterop.VK_SUCCESS && extCount > 0)
            {
                var exts = new VulkanInterop.VkExtensionProperties[extCount];
                fixed (VulkanInterop.VkExtensionProperties* pExts = exts)
                {
                    if (enumInstExts(null, &extCount, pExts) == VulkanInterop.VK_SUCCESS)
                    {
                        for (int i = 0; i < extCount; i++)
                        {
                            string extName = ReadFixedAscii(pExts[i].extensionName, 256);
                            if (extName == "VK_EXT_swapchain_colorspace")
                            {
                                hasColorspaceExt = true;
                                break;
                            }
                        }
                    }
                }
            }
        }

        ReadOnlySpan<byte> appName = "Glacier.Desktop\0"u8;
        ReadOnlySpan<byte> extSurface = "VK_KHR_surface\0"u8;
        ReadOnlySpan<byte> extPlatformSurface = OperatingSystem.IsWindows()
            ? "VK_KHR_win32_surface\0"u8
            : OperatingSystem.IsAndroid()
                ? "VK_KHR_android_surface\0"u8
                : (_displayHandle != IntPtr.Zero && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && Environment.GetEnvironmentVariable("DISPLAY") == null)
                    ? "VK_KHR_wayland_surface\0"u8
                    : "VK_KHR_xlib_surface\0"u8;
        ReadOnlySpan<byte> extSwapchainCs = "VK_EXT_swapchain_colorspace\0"u8;

        fixed (byte* pAppName = appName)
        fixed (byte* pSurf = extSurface)
        fixed (byte* pPlat = extPlatformSurface)
        fixed (byte* pCs = extSwapchainCs)
        {
            byte** ppExts = stackalloc byte*[3];
            ppExts[0] = pSurf;
            ppExts[1] = pPlat;
            uint extCount = 2;
            if (hasColorspaceExt && _description.EnableHdr)
            {
                ppExts[2] = pCs;
                extCount = 3;
            }

            var appInfo = new VulkanInterop.VkApplicationInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_APPLICATION_INFO,
                pApplicationName = pAppName,
                applicationVersion = (2u << 22),
                pEngineName = pAppName,
                engineVersion = (2u << 22),
                apiVersion = (1u << 22) | (2u << 12) // Vulkan 1.2
            };

            var createInfo = new VulkanInterop.VkInstanceCreateInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
                pApplicationInfo = &appInfo,
                enabledExtensionCount = extCount,
                ppEnabledExtensionNames = ppExts
            };

            int vkRes = vkCreateInstance(&createInfo, IntPtr.Zero, out _vkInstance);
            if (vkRes != VulkanInterop.VK_SUCCESS || _vkInstance == IntPtr.Zero)
            {
                throw new InvalidOperationException($"vkCreateInstance failed with VkResult {vkRes}.");
            }
        }

        _vkDestroySurfaceKHR = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetInstanceProc("vkDestroySurfaceKHR");
        _vkEnumeratePhysicalDevices = (delegate* unmanaged<IntPtr, uint*, IntPtr*, int>)GetInstanceProc("vkEnumeratePhysicalDevices");
        _vkGetPhysicalDeviceQueueFamilyProperties = (delegate* unmanaged<IntPtr, uint*, VulkanInterop.VkQueueFamilyProperties*, void>)GetInstanceProc("vkGetPhysicalDeviceQueueFamilyProperties");
        _vkGetPhysicalDeviceMemoryProperties = (delegate* unmanaged<IntPtr, void*, void>)GetInstanceProc("vkGetPhysicalDeviceMemoryProperties");
        _vkGetPhysicalDeviceSurfaceSupportKHR = (delegate* unmanaged<IntPtr, uint, ulong, uint*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceSupportKHR");
        _vkGetPhysicalDeviceSurfaceCapabilitiesKHR = (delegate* unmanaged<IntPtr, ulong, VulkanInterop.VkSurfaceCapabilitiesKHR*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        _vkGetPhysicalDeviceSurfaceFormatsKHR = (delegate* unmanaged<IntPtr, ulong, uint*, VulkanInterop.VkSurfaceFormatKHR*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceFormatsKHR");
        _vkGetPhysicalDeviceSurfacePresentModesKHR = (delegate* unmanaged<IntPtr, ulong, uint*, int*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfacePresentModesKHR");
        _vkEnumerateDeviceExtensionProperties = (delegate* unmanaged<IntPtr, byte*, uint*, VulkanInterop.VkExtensionProperties*, int>)GetInstanceProc("vkEnumerateDeviceExtensionProperties");
        _vkCreateDevice = (delegate* unmanaged<IntPtr, VulkanInterop.VkDeviceCreateInfo*, IntPtr, out IntPtr, int>)GetInstanceProc("vkCreateDevice");

        if (OperatingSystem.IsWindows())
        {
            var createWin32Surface = (delegate* unmanaged<IntPtr, VulkanInterop.VkWin32SurfaceCreateInfoKHR*, IntPtr, out ulong, int>)GetInstanceProc("vkCreateWin32SurfaceKHR");
            var surfInfo = new VulkanInterop.VkWin32SurfaceCreateInfoKHR
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
                hinstance = Kernel32.GetModuleHandleW(null),
                hwnd = _windowHandle
            };
            ThrowIfVkFailed(createWin32Surface(_vkInstance, &surfInfo, IntPtr.Zero, out _vkSurface), "vkCreateWin32SurfaceKHR");
        }
        else if (OperatingSystem.IsLinux())
        {
            IntPtr waylandFn = TryGetInstanceProc("vkCreateWaylandSurfaceKHR");
            if (_displayHandle != IntPtr.Zero && waylandFn != IntPtr.Zero && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && Environment.GetEnvironmentVariable("DISPLAY") == null)
            {
                var createWlSurface = (delegate* unmanaged<IntPtr, VulkanInterop.VkWaylandSurfaceCreateInfoKHR*, IntPtr, out ulong, int>)waylandFn;
                var surfInfo = new VulkanInterop.VkWaylandSurfaceCreateInfoKHR
                {
                    sType = VulkanInterop.VK_STRUCTURE_TYPE_WAYLAND_SURFACE_CREATE_INFO_KHR,
                    display = _displayHandle,
                    surface = _windowHandle
                };
                ThrowIfVkFailed(createWlSurface(_vkInstance, &surfInfo, IntPtr.Zero, out _vkSurface), "vkCreateWaylandSurfaceKHR");
            }
            else
            {
                IntPtr display = _displayHandle != IntPtr.Zero ? _displayHandle : LibX11.XOpenDisplay(null);
                var createXlibSurface = (delegate* unmanaged<IntPtr, VulkanInterop.VkXlibSurfaceCreateInfoKHR*, IntPtr, out ulong, int>)GetInstanceProc("vkCreateXlibSurfaceKHR");
                var surfInfo = new VulkanInterop.VkXlibSurfaceCreateInfoKHR
                {
                    sType = VulkanInterop.VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR,
                    dpy = display,
                    window = _windowHandle
                };
                ThrowIfVkFailed(createXlibSurface(_vkInstance, &surfInfo, IntPtr.Zero, out _vkSurface), "vkCreateXlibSurfaceKHR");
            }
        }
        else if (OperatingSystem.IsAndroid())
        {
            var createAndroidSurface = (delegate* unmanaged<IntPtr, VulkanInterop.VkAndroidSurfaceCreateInfoKHR*, IntPtr, out ulong, int>)GetInstanceProc("vkCreateAndroidSurfaceKHR");
            var surfInfo = new VulkanInterop.VkAndroidSurfaceCreateInfoKHR
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR,
                window = _windowHandle
            };
            ThrowIfVkFailed(createAndroidSurface(_vkInstance, &surfInfo, IntPtr.Zero, out _vkSurface), "vkCreateAndroidSurfaceKHR");
        }
        else
        {
            throw new PlatformNotSupportedException("VulkanSwapchain surface creation is not supported on this OS.");
        }
    }

    private void SelectPhysicalDeviceAndCreateDevice()
    {
        uint deviceCount = 0;
        ThrowIfVkFailed(_vkEnumeratePhysicalDevices(_vkInstance, &deviceCount, null), "vkEnumeratePhysicalDevices(count)");
        if (deviceCount == 0)
        {
            throw new InvalidOperationException("No Vulkan-capable physical GPU devices were found.");
        }

        IntPtr[] devices = new IntPtr[deviceCount];
        fixed (IntPtr* pDevs = devices)
        {
            ThrowIfVkFailed(_vkEnumeratePhysicalDevices(_vkInstance, &deviceCount, pDevs), "vkEnumeratePhysicalDevices");
        }

        var getProps = (delegate* unmanaged<IntPtr, void*, void>)GetInstanceProc("vkGetPhysicalDeviceProperties");
        IntPtr bestDev = IntPtr.Zero;
        uint bestQueueFamily = 0;
        bool bestHasHdrExt = false;
        int bestScore = -1;

        byte* pPropsBuf = stackalloc byte[1024]; // Safe buffer covering VkPhysicalDeviceProperties across drivers
        for (int d = 0; d < devices.Length; d++)
        {
            IntPtr phys = devices[d];
            if (!DeviceSupportsExtension(phys, "VK_KHR_swapchain")) continue;

            uint qCount = 0;
            _vkGetPhysicalDeviceQueueFamilyProperties(phys, &qCount, null);
            if (qCount == 0) continue;

            var qProps = new VulkanInterop.VkQueueFamilyProperties[qCount];
            fixed (VulkanInterop.VkQueueFamilyProperties* pQProps = qProps)
            {
                _vkGetPhysicalDeviceQueueFamilyProperties(phys, &qCount, pQProps);
            }

            uint chosenFamily = uint.MaxValue;
            for (uint q = 0; q < qCount; q++)
            {
                if ((qProps[q].queueFlags & VulkanInterop.VK_QUEUE_GRAPHICS_BIT) == 0) continue;
                uint supported = 0;
                if (_vkGetPhysicalDeviceSurfaceSupportKHR(phys, q, _vkSurface, &supported) == VulkanInterop.VK_SUCCESS && supported != 0)
                {
                    chosenFamily = q;
                    break;
                }
            }
            if (chosenFamily == uint.MaxValue) continue;

            getProps(phys, pPropsBuf);
            uint deviceType = *(uint*)(pPropsBuf + 16); // offsetof(VkPhysicalDeviceProperties, deviceType) = 16
            int score = deviceType == 2 ? 100 : (deviceType == 1 ? 50 : 10); // Discrete > Integrated > Other
            if (score > bestScore)
            {
                bestScore = score;
                bestDev = phys;
                bestQueueFamily = chosenFamily;
                bestHasHdrExt = DeviceSupportsExtension(phys, "VK_EXT_hdr_metadata");
            }
        }

        if (bestDev == IntPtr.Zero)
        {
            throw new InvalidOperationException("No Vulkan physical device supports VK_KHR_swapchain presentation on this surface.");
        }

        _vkPhysicalDevice = bestDev;
        _queueFamilyIndex = bestQueueFamily;
        _hdrMetadataExtEnabled = _description.EnableHdr && bestHasHdrExt;

        float priority = 1.0f;
        var queueInfo = new VulkanInterop.VkDeviceQueueCreateInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
            queueFamilyIndex = _queueFamilyIndex,
            queueCount = 1,
            pQueuePriorities = &priority
        };

        ReadOnlySpan<byte> swapchainExt = "VK_KHR_swapchain\0"u8;
        ReadOnlySpan<byte> hdrExt = "VK_EXT_hdr_metadata\0"u8;
        fixed (byte* pSwapExt = swapchainExt)
        fixed (byte* pHdrExt = hdrExt)
        {
            byte** ppDevExts = stackalloc byte*[2];
            ppDevExts[0] = pSwapExt;
            uint devExtCount = 1;
            if (_hdrMetadataExtEnabled)
            {
                ppDevExts[1] = pHdrExt;
                devExtCount = 2;
            }

            var devInfo = new VulkanInterop.VkDeviceCreateInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,
                queueCreateInfoCount = 1,
                pQueueCreateInfos = &queueInfo,
                enabledExtensionCount = devExtCount,
                ppEnabledExtensionNames = ppDevExts
            };

            ThrowIfVkFailed(_vkCreateDevice(_vkPhysicalDevice, &devInfo, IntPtr.Zero, out _vkDevice), "vkCreateDevice");
        }

        _vkGetDeviceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)GetInstanceProc("vkGetDeviceProcAddr");
        _vkDestroyDevice = (delegate* unmanaged<IntPtr, IntPtr, void>)GetDeviceProc("vkDestroyDevice");
        _vkGetDeviceQueue = (delegate* unmanaged<IntPtr, uint, uint, out IntPtr, void>)GetDeviceProc("vkGetDeviceQueue");
        _vkDeviceWaitIdle = (delegate* unmanaged<IntPtr, int>)GetDeviceProc("vkDeviceWaitIdle");

        _vkGetDeviceQueue(_vkDevice, _queueFamilyIndex, 0, out _vkQueue);

        _vkCreateSwapchainKHR = (delegate* unmanaged<IntPtr, VulkanInterop.VkSwapchainCreateInfoKHR*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateSwapchainKHR");
        _vkDestroySwapchainKHR = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroySwapchainKHR");
        _vkGetSwapchainImagesKHR = (delegate* unmanaged<IntPtr, ulong, uint*, ulong*, int>)GetDeviceProc("vkGetSwapchainImagesKHR");
        _vkAcquireNextImageKHR = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, ulong, out uint, int>)GetDeviceProc("vkAcquireNextImageKHR");
        _vkQueuePresentKHR = (delegate* unmanaged<IntPtr, VulkanInterop.VkPresentInfoKHR*, int>)GetDeviceProc("vkQueuePresentKHR");

        _vkCreateImageView = (delegate* unmanaged<IntPtr, VulkanInterop.VkImageViewCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateImageView");
        _vkDestroyImageView = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyImageView");
        _vkCreateBuffer = (delegate* unmanaged<IntPtr, VulkanInterop.VkBufferCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateBuffer");
        _vkDestroyBuffer = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyBuffer");
        _vkGetBufferMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, out VulkanInterop.VkMemoryRequirements, void>)GetDeviceProc("vkGetBufferMemoryRequirements");
        _vkAllocateMemory = (delegate* unmanaged<IntPtr, VulkanInterop.VkMemoryAllocateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkAllocateMemory");
        _vkFreeMemory = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkFreeMemory");
        _vkBindBufferMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)GetDeviceProc("vkBindBufferMemory");
        _vkMapMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int>)GetDeviceProc("vkMapMemory");
        _vkUnmapMemory = (delegate* unmanaged<IntPtr, ulong, void>)GetDeviceProc("vkUnmapMemory");

        _vkCreateCommandPool = (delegate* unmanaged<IntPtr, VulkanInterop.VkCommandPoolCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateCommandPool");
        _vkDestroyCommandPool = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyCommandPool");
        _vkAllocateCommandBuffers = (delegate* unmanaged<IntPtr, VulkanInterop.VkCommandBufferAllocateInfo*, IntPtr*, int>)GetDeviceProc("vkAllocateCommandBuffers");
        _vkResetCommandBuffer = (delegate* unmanaged<IntPtr, uint, int>)GetDeviceProc("vkResetCommandBuffer");
        _vkBeginCommandBuffer = (delegate* unmanaged<IntPtr, VulkanInterop.VkCommandBufferBeginInfo*, int>)GetDeviceProc("vkBeginCommandBuffer");
        _vkEndCommandBuffer = (delegate* unmanaged<IntPtr, int>)GetDeviceProc("vkEndCommandBuffer");
        _vkCmdPipelineBarrier = (delegate* unmanaged<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VulkanInterop.VkImageMemoryBarrier*, void>)GetDeviceProc("vkCmdPipelineBarrier");
        _vkCmdCopyBufferToImage = (delegate* unmanaged<IntPtr, ulong, ulong, int, uint, VulkanInterop.VkBufferImageCopy*, void>)GetDeviceProc("vkCmdCopyBufferToImage");

        _vkCreateSemaphore = (delegate* unmanaged<IntPtr, VulkanInterop.VkSemaphoreCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateSemaphore");
        _vkDestroySemaphore = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroySemaphore");
        _vkCreateFence = (delegate* unmanaged<IntPtr, VulkanInterop.VkFenceCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateFence");
        _vkDestroyFence = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyFence");
        _vkWaitForFences = (delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int>)GetDeviceProc("vkWaitForFences");
        _vkResetFences = (delegate* unmanaged<IntPtr, uint, ulong*, int>)GetDeviceProc("vkResetFences");
        _vkQueueSubmit = (delegate* unmanaged<IntPtr, uint, VulkanInterop.VkSubmitInfo*, ulong, int>)GetDeviceProc("vkQueueSubmit");

        if (_hdrMetadataExtEnabled)
        {
            IntPtr hdrFn = TryGetDeviceProc("vkSetHdrMetadataEXT");
            if (hdrFn != IntPtr.Zero)
            {
                _vkSetHdrMetadataEXT = (delegate* unmanaged<IntPtr, uint, ulong*, VulkanInterop.VkHdrMetadataEXT*, void>)hdrFn;
            }
        }
    }

    private bool DeviceSupportsExtension(IntPtr phys, string targetExtension)
    {
        uint count = 0;
        if (_vkEnumerateDeviceExtensionProperties(phys, null, &count, null) != VulkanInterop.VK_SUCCESS || count == 0)
        {
            return false;
        }
        var props = new VulkanInterop.VkExtensionProperties[count];
        fixed (VulkanInterop.VkExtensionProperties* pProps = props)
        {
            if (_vkEnumerateDeviceExtensionProperties(phys, null, &count, pProps) != VulkanInterop.VK_SUCCESS)
            {
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                if (ReadFixedAscii(pProps[i].extensionName, 256) == targetExtension)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string ReadFixedAscii(byte* ptr, int maxLen)
    {
        int len = 0;
        while (len < maxLen && ptr[len] != 0) len++;
        return Encoding.ASCII.GetString(ptr, len);
    }

    private void CreateSyncAndCommandResources()
    {
        var poolInfo = new VulkanInterop.VkCommandPoolCreateInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO,
            flags = VulkanInterop.VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT,
            queueFamilyIndex = _queueFamilyIndex
        };
        ThrowIfVkFailed(_vkCreateCommandPool(_vkDevice, &poolInfo, IntPtr.Zero, out _vkCommandPool), "vkCreateCommandPool");

        var allocInfo = new VulkanInterop.VkCommandBufferAllocateInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO,
            commandPool = _vkCommandPool,
            level = VulkanInterop.VK_COMMAND_BUFFER_LEVEL_PRIMARY,
            commandBufferCount = MaxFramesInFlight
        };
        fixed (IntPtr* pCmds = _cmdBuffers)
        {
            ThrowIfVkFailed(_vkAllocateCommandBuffers(_vkDevice, &allocInfo, pCmds), "vkAllocateCommandBuffers");
        }

        var semInfo = new VulkanInterop.VkSemaphoreCreateInfo { sType = VulkanInterop.VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
        var fenceInfo = new VulkanInterop.VkFenceCreateInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_FENCE_CREATE_INFO,
            flags = VulkanInterop.VK_FENCE_CREATE_SIGNALED_BIT
        };

        for (int i = 0; i < MaxFramesInFlight; i++)
        {
            ThrowIfVkFailed(_vkCreateSemaphore(_vkDevice, &semInfo, IntPtr.Zero, out _imageAvailableSemaphores[i]), "vkCreateSemaphore");
            ThrowIfVkFailed(_vkCreateSemaphore(_vkDevice, &semInfo, IntPtr.Zero, out _renderFinishedSemaphores[i]), "vkCreateSemaphore");
            ThrowIfVkFailed(_vkCreateFence(_vkDevice, &fenceInfo, IntPtr.Zero, out _inFlightFences[i]), "vkCreateFence");
        }
    }

    private void CreateSwapchainAndViews(bool vsync)
    {
        VulkanInterop.VkSurfaceCapabilitiesKHR caps;
        ThrowIfVkFailed(_vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_vkPhysicalDevice, _vkSurface, &caps), "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");

        uint fmtCount = 0;
        ThrowIfVkFailed(_vkGetPhysicalDeviceSurfaceFormatsKHR(_vkPhysicalDevice, _vkSurface, &fmtCount, null), "vkGetPhysicalDeviceSurfaceFormatsKHR(count)");
        var formats = new VulkanInterop.VkSurfaceFormatKHR[Math.Max(1u, fmtCount)];
        fixed (VulkanInterop.VkSurfaceFormatKHR* pFmts = formats)
        {
            ThrowIfVkFailed(_vkGetPhysicalDeviceSurfaceFormatsKHR(_vkPhysicalDevice, _vkSurface, &fmtCount, pFmts), "vkGetPhysicalDeviceSurfaceFormatsKHR");
        }

        (_vkFormat, _vkColorSpace, _pixelFormat, _colorSpace) = ChooseSurfaceFormat(formats.AsSpan(0, (int)fmtCount));

        uint modeCount = 0;
        _vkGetPhysicalDeviceSurfacePresentModesKHR(_vkPhysicalDevice, _vkSurface, &modeCount, null);
        var modes = new int[Math.Max(1u, modeCount)];
        if (modeCount > 0)
        {
            fixed (int* pModes = modes)
            {
                _vkGetPhysicalDeviceSurfacePresentModesKHR(_vkPhysicalDevice, _vkSurface, &modeCount, pModes);
            }
        }
        _presentMode = ChoosePresentMode(modes.AsSpan(0, (int)modeCount), vsync);

        uint minCount = (uint)Math.Clamp(_description.BufferCount, (int)caps.minImageCount, caps.maxImageCount > 0 ? (int)caps.maxImageCount : 8);
        uint extentW = caps.currentExtent.width != uint.MaxValue
            ? caps.currentExtent.width
            : Math.Clamp((uint)_width, caps.minImageExtent.width, caps.maxImageExtent.width);
        uint extentH = caps.currentExtent.height != uint.MaxValue
            ? caps.currentExtent.height
            : Math.Clamp((uint)_height, caps.minImageExtent.height, caps.maxImageExtent.height);

        _width = (int)Math.Max(1u, extentW);
        _height = (int)Math.Max(1u, extentH);

        ulong oldSwapchain = _vkSwapchain;
        var scInfo = new VulkanInterop.VkSwapchainCreateInfoKHR
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
            surface = _vkSurface,
            minImageCount = minCount,
            imageFormat = _vkFormat,
            imageColorSpace = _vkColorSpace,
            imageExtent = new VulkanInterop.VkExtent2D { width = (uint)_width, height = (uint)_height },
            imageArrayLayers = 1,
            imageUsage = VulkanInterop.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VulkanInterop.VK_IMAGE_USAGE_TRANSFER_DST_BIT,
            imageSharingMode = VulkanInterop.VK_SHARING_MODE_EXCLUSIVE,
            preTransform = caps.currentTransform != 0 ? caps.currentTransform : VulkanInterop.VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR,
            compositeAlpha = VulkanInterop.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR,
            presentMode = _presentMode,
            clipped = 1,
            oldSwapchain = oldSwapchain
        };

        ThrowIfVkFailed(_vkCreateSwapchainKHR(_vkDevice, &scInfo, IntPtr.Zero, out ulong newSwapchain), "vkCreateSwapchainKHR");

        if (oldSwapchain != 0)
        {
            DestroyImageViews();
            _vkDestroySwapchainKHR(_vkDevice, oldSwapchain, IntPtr.Zero);
        }
        _vkSwapchain = newSwapchain;

        if (_hdrMetadataExtEnabled && _vkSetHdrMetadataEXT != null)
        {
            var meta = new VulkanInterop.VkHdrMetadataEXT
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_HDR_METADATA_EXT,
                displayPrimaryRed = new VulkanInterop.VkXYColorEXT { x = 0.708f, y = 0.292f },
                displayPrimaryGreen = new VulkanInterop.VkXYColorEXT { x = 0.170f, y = 0.797f },
                displayPrimaryBlue = new VulkanInterop.VkXYColorEXT { x = 0.131f, y = 0.046f },
                whitePoint = new VulkanInterop.VkXYColorEXT { x = 0.3127f, y = 0.3290f },
                maxLuminance = 1000.0f,
                minLuminance = 0.001f,
                maxContentLightLevel = 1000.0f,
                maxFrameAverageLightLevel = 400.0f
            };
            ulong sc = _vkSwapchain;
            _vkSetHdrMetadataEXT(_vkDevice, 1, &sc, &meta);
        }

        uint imgCount = 0;
        ThrowIfVkFailed(_vkGetSwapchainImagesKHR(_vkDevice, _vkSwapchain, &imgCount, null), "vkGetSwapchainImagesKHR(count)");
        _swapchainImages = new ulong[imgCount];
        _swapchainImageViews = new ulong[imgCount];
        fixed (ulong* pImgs = _swapchainImages)
        {
            ThrowIfVkFailed(_vkGetSwapchainImagesKHR(_vkDevice, _vkSwapchain, &imgCount, pImgs), "vkGetSwapchainImagesKHR");
        }

        for (int i = 0; i < _swapchainImages.Length; i++)
        {
            var viewInfo = new VulkanInterop.VkImageViewCreateInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO,
                image = _swapchainImages[i],
                viewType = VulkanInterop.VK_IMAGE_VIEW_TYPE_2D,
                format = _vkFormat,
                components = new VulkanInterop.VkComponentMapping(),
                subresourceRange = new VulkanInterop.VkImageSubresourceRange
                {
                    aspectMask = VulkanInterop.VK_IMAGE_ASPECT_COLOR_BIT,
                    baseMipLevel = 0,
                    levelCount = 1,
                    baseArrayLayer = 0,
                    layerCount = 1
                }
            };
            ThrowIfVkFailed(_vkCreateImageView(_vkDevice, &viewInfo, IntPtr.Zero, out _swapchainImageViews[i]), "vkCreateImageView");
        }
    }

    private (int Format, int ColorSpace, SwapchainPixelFormat PixelFormat, SwapchainColorSpace Cs) ChooseSurfaceFormat(ReadOnlySpan<VulkanInterop.VkSurfaceFormatKHR> formats)
    {
        if (_description.EnableHdr)
        {
            foreach (var f in formats)
            {
                if (f.format == VulkanInterop.VK_FORMAT_R16G16B16A16_SFLOAT && f.colorSpace == VulkanInterop.VK_COLOR_SPACE_EXTENDED_SRGB_LINEAR_EXT)
                    return (f.format, f.colorSpace, SwapchainPixelFormat.Rgba16Float, SwapchainColorSpace.ScRgbFp16);
            }
            foreach (var f in formats)
            {
                if (f.format == VulkanInterop.VK_FORMAT_A2B10G10R10_UNORM_PACK32 && f.colorSpace == VulkanInterop.VK_COLOR_SPACE_HDR10_ST2084_EXT)
                    return (f.format, f.colorSpace, SwapchainPixelFormat.R10G10B10A2Unorm, SwapchainColorSpace.Hdr10Bt2020);
            }
        }

        foreach (var f in formats)
        {
            if (f.format == VulkanInterop.VK_FORMAT_R8G8B8A8_UNORM && f.colorSpace == VulkanInterop.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
                return (f.format, f.colorSpace, SwapchainPixelFormat.Rgba8Unorm, SwapchainColorSpace.Srgb8);
        }
        foreach (var f in formats)
        {
            if (f.format == VulkanInterop.VK_FORMAT_B8G8R8A8_UNORM && f.colorSpace == VulkanInterop.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
                return (f.format, f.colorSpace, SwapchainPixelFormat.Bgra8Unorm, SwapchainColorSpace.Srgb8);
        }

        var first = formats[0];
        return (first.format, first.colorSpace, first.format == VulkanInterop.VK_FORMAT_R16G16B16A16_SFLOAT ? SwapchainPixelFormat.Rgba16Float : SwapchainPixelFormat.Rgba8Unorm, SwapchainColorSpace.Srgb8);
    }

    private static int ChoosePresentMode(ReadOnlySpan<int> modes, bool vsync)
    {
        if (vsync)
        {
            return VulkanInterop.VK_PRESENT_MODE_FIFO_KHR;
        }
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i] == VulkanInterop.VK_PRESENT_MODE_MAILBOX_KHR)
            {
                return VulkanInterop.VK_PRESENT_MODE_MAILBOX_KHR;
            }
        }
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i] == VulkanInterop.VK_PRESENT_MODE_IMMEDIATE_KHR)
            {
                return VulkanInterop.VK_PRESENT_MODE_IMMEDIATE_KHR;
            }
        }
        return VulkanInterop.VK_PRESENT_MODE_FIFO_KHR;
    }

    private uint FindMemoryType(uint typeFilter, uint properties)
    {
        VulkanInterop.VkPhysicalDeviceMemoryProperties memProps;
        _vkGetPhysicalDeviceMemoryProperties(_vkPhysicalDevice, &memProps);
        VulkanInterop.VkMemoryType* types = &memProps.memoryTypes0;
        for (uint i = 0; i < memProps.memoryTypeCount && i < 32; i++)
        {
            if ((typeFilter & (1u << (int)i)) != 0 && (types[i].propertyFlags & properties) == properties)
            {
                return i;
            }
        }
        throw new InvalidOperationException("Failed to locate HOST_VISIBLE | HOST_COHERENT Vulkan memory type.");
    }

    private void AllocateStagingBuffers(int width, int height)
    {
        nuint bytesPerPixel = _pixelFormat == SwapchainPixelFormat.Rgba16Float ? 8u : 4u;
        nuint byteSize = checked((nuint)width * (nuint)height * bytesPerPixel);
        _bufferByteSize = byteSize;

        ReleaseStagingBuffers();

        for (int i = 0; i < MaxFramesInFlight; i++)
        {
            var bufInfo = new VulkanInterop.VkBufferCreateInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO,
                size = byteSize,
                usage = VulkanInterop.VK_BUFFER_USAGE_TRANSFER_SRC_BIT,
                sharingMode = VulkanInterop.VK_SHARING_MODE_EXCLUSIVE
            };
            ThrowIfVkFailed(_vkCreateBuffer(_vkDevice, &bufInfo, IntPtr.Zero, out _stagingBuffers[i]), "vkCreateBuffer(Staging)");

            _vkGetBufferMemoryRequirements(_vkDevice, _stagingBuffers[i], out VulkanInterop.VkMemoryRequirements memReq);
            uint memType = FindMemoryType(memReq.memoryTypeBits, VulkanInterop.VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VulkanInterop.VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);

            var allocInfo = new VulkanInterop.VkMemoryAllocateInfo
            {
                sType = VulkanInterop.VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,
                allocationSize = memReq.size,
                memoryTypeIndex = memType
            };
            ThrowIfVkFailed(_vkAllocateMemory(_vkDevice, &allocInfo, IntPtr.Zero, out _stagingMemories[i]), "vkAllocateMemory(Staging)");
            ThrowIfVkFailed(_vkBindBufferMemory(_vkDevice, _stagingBuffers[i], _stagingMemories[i], 0), "vkBindBufferMemory");
            ThrowIfVkFailed(_vkMapMemory(_vkDevice, _stagingMemories[i], 0, byteSize, 0, out void* mapped), "vkMapMemory");
            NativeMemory.Clear(mapped, byteSize);
            _stagingMappedPtrs[i] = (IntPtr)mapped;
        }
    }

    private void ReleaseStagingBuffers()
    {
        for (int i = 0; i < MaxFramesInFlight; i++)
        {
            if (_stagingMappedPtrs[i] != IntPtr.Zero && _stagingMemories[i] != 0)
            {
                _vkUnmapMemory(_vkDevice, _stagingMemories[i]);
                _stagingMappedPtrs[i] = IntPtr.Zero;
            }
            if (_stagingBuffers[i] != 0)
            {
                _vkDestroyBuffer(_vkDevice, _stagingBuffers[i], IntPtr.Zero);
                _stagingBuffers[i] = 0;
            }
            if (_stagingMemories[i] != 0)
            {
                _vkFreeMemory(_vkDevice, _stagingMemories[i], IntPtr.Zero);
                _stagingMemories[i] = 0;
            }
        }
    }

    private void DestroyImageViews()
    {
        for (int i = 0; i < _swapchainImageViews.Length; i++)
        {
            if (_swapchainImageViews[i] != 0)
            {
                _vkDestroyImageView(_vkDevice, _swapchainImageViews[i], IntPtr.Zero);
                _swapchainImageViews[i] = 0;
            }
        }
    }

    public bool AcquireNativeTarget(out SwapchainNativeTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeTargetAcquired)
        {
            throw new InvalidOperationException("A native Vulkan swapchain image is already acquired.");
        }

        ulong fence = _inFlightFences[_frameSlot];
        ThrowIfVkFailed(_vkWaitForFences(_vkDevice, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        ThrowIfVkFailed(_vkResetFences(_vkDevice, 1, &fence), "vkResetFences");

        int acqRes = _vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, _imageAvailableSemaphores[_frameSlot], 0, out _acquiredImageIndex);
        if (acqRes == VulkanInterop.VK_ERROR_OUT_OF_DATE_KHR)
        {
            _vkDeviceWaitIdle(_vkDevice);
            CreateSwapchainAndViews(_presentMode == VulkanInterop.VK_PRESENT_MODE_FIFO_KHR);
            ThrowIfVkFailed(_vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, _imageAvailableSemaphores[_frameSlot], 0, out _acquiredImageIndex), "vkAcquireNextImageKHR(retry)");
        }
        else if (acqRes != VulkanInterop.VK_SUCCESS && acqRes != VulkanInterop.VK_SUBOPTIMAL_KHR)
        {
            ThrowIfVkFailed(acqRes, "vkAcquireNextImageKHR");
        }

        _nativeTargetAcquired = true;
        target = new SwapchainNativeTarget(
            Backend: SwapchainBackend.Vulkan,
            ResourceHandle: (IntPtr)_swapchainImages[_acquiredImageIndex],
            ViewOrLayoutHandle: (IntPtr)_swapchainImageViews[_acquiredImageIndex],
            BackBufferIndex: _acquiredImageIndex,
            Width: _width,
            Height: _height,
            PixelFormat: _pixelFormat,
            ColorSpace: _colorSpace,
            WaitSemaphore: (IntPtr)_imageAvailableSemaphores[_frameSlot],
            SignalSemaphore: (IntPtr)_renderFinishedSemaphores[_frameSlot]);
        return true;
    }

    public void PresentNativeTarget(bool vsync = true, ReadOnlySpan<RectI> dirtyRects = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_nativeTargetAcquired)
        {
            throw new InvalidOperationException("No native Vulkan target is currently acquired.");
        }
        _nativeTargetAcquired = false;

        ulong signalSem = _renderFinishedSemaphores[_frameSlot];
        ulong swapchain = _vkSwapchain;
        uint imgIdx = _acquiredImageIndex;

        var presentInfo = new VulkanInterop.VkPresentInfoKHR
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
            waitSemaphoreCount = 1,
            pWaitSemaphores = &signalSem,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &imgIdx
        };

        int presRes = _vkQueuePresentKHR(_vkQueue, &presentInfo);
        if (presRes == VulkanInterop.VK_ERROR_OUT_OF_DATE_KHR || presRes == VulkanInterop.VK_SUBOPTIMAL_KHR)
        {
            _vkDeviceWaitIdle(_vkDevice);
            CreateSwapchainAndViews(vsync);
        }
        else if (presRes != VulkanInterop.VK_SUCCESS)
        {
            ThrowIfVkFailed(presRes, "vkQueuePresentKHR");
        }

        // Signal the per-slot in-flight fence so subsequent AcquireNativeTarget calls on this slot
        // do not deadlock on vkWaitForFences (since SwapchainNativeTarget does not expose the fence).
        ulong fence = _inFlightFences[_frameSlot];
        ThrowIfVkFailed(_vkQueueSubmit(_vkQueue, 0, null, fence), "vkQueueSubmit(PresentNativeTarget)");

        _frameSlot = (_frameSlot + 1) % MaxFramesInFlight;
        _presentCount++;
    }

    public void Present(bool vsync = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeTargetAcquired)
        {
            PresentNativeTarget(vsync);
            return;
        }

        int desiredMode = vsync ? VulkanInterop.VK_PRESENT_MODE_FIFO_KHR : VulkanInterop.VK_PRESENT_MODE_MAILBOX_KHR;
        if (desiredMode != _presentMode)
        {
            _vkDeviceWaitIdle(_vkDevice);
            CreateSwapchainAndViews(vsync);
        }

        ulong fence = _inFlightFences[_frameSlot];
        ThrowIfVkFailed(_vkWaitForFences(_vkDevice, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        ThrowIfVkFailed(_vkResetFences(_vkDevice, 1, &fence), "vkResetFences");

        ulong waitSem = _imageAvailableSemaphores[_frameSlot];
        ulong signalSem = _renderFinishedSemaphores[_frameSlot];
        int acqRes = _vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, waitSem, 0, out uint imgIdx);
        if (acqRes == VulkanInterop.VK_ERROR_OUT_OF_DATE_KHR)
        {
            _vkDeviceWaitIdle(_vkDevice);
            CreateSwapchainAndViews(vsync);
            ThrowIfVkFailed(_vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, waitSem, 0, out imgIdx), "vkAcquireNextImageKHR(retry)");
        }
        else if (acqRes != VulkanInterop.VK_SUCCESS && acqRes != VulkanInterop.VK_SUBOPTIMAL_KHR)
        {
            ThrowIfVkFailed(acqRes, "vkAcquireNextImageKHR");
        }

        // Swizzle RGBA -> BGRA in place if surface forced BGRA8_UNORM
        if (_pixelFormat == SwapchainPixelFormat.Bgra8Unorm)
        {
            var span = new Span<byte>((void*)_stagingMappedPtrs[_frameSlot], (int)_bufferByteSize);
            Win32Window.ConvertRgbaToBgra(span, span);
        }

        IntPtr cmd = _cmdBuffers[_frameSlot];
        ThrowIfVkFailed(_vkResetCommandBuffer(cmd, 0), "vkResetCommandBuffer");
        var beginInfo = new VulkanInterop.VkCommandBufferBeginInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO,
            flags = VulkanInterop.VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT
        };
        ThrowIfVkFailed(_vkBeginCommandBuffer(cmd, &beginInfo), "vkBeginCommandBuffer");

        var range = new VulkanInterop.VkImageSubresourceRange
        {
            aspectMask = VulkanInterop.VK_IMAGE_ASPECT_COLOR_BIT,
            baseMipLevel = 0,
            levelCount = 1,
            baseArrayLayer = 0,
            layerCount = 1
        };
        var toTransfer = new VulkanInterop.VkImageMemoryBarrier
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
            srcAccessMask = 0,
            dstAccessMask = VulkanInterop.VK_ACCESS_TRANSFER_WRITE_BIT,
            oldLayout = VulkanInterop.VK_IMAGE_LAYOUT_UNDEFINED,
            newLayout = VulkanInterop.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
            srcQueueFamilyIndex = VulkanInterop.VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VulkanInterop.VK_QUEUE_FAMILY_IGNORED,
            image = _swapchainImages[imgIdx],
            subresourceRange = range
        };
        _vkCmdPipelineBarrier(cmd, VulkanInterop.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, VulkanInterop.VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &toTransfer);

        var copyRegion = new VulkanInterop.VkBufferImageCopy
        {
            bufferOffset = 0,
            bufferRowLength = 0,
            bufferImageHeight = 0,
            imageSubresource = new VulkanInterop.VkImageSubresourceLayers
            {
                aspectMask = VulkanInterop.VK_IMAGE_ASPECT_COLOR_BIT,
                mipLevel = 0,
                baseArrayLayer = 0,
                layerCount = 1
            },
            imageOffset = default,
            imageExtent = new VulkanInterop.VkExtent3D { width = (uint)_width, height = (uint)_height, depth = 1 }
        };
        _vkCmdCopyBufferToImage(cmd, _stagingBuffers[_frameSlot], _swapchainImages[imgIdx], VulkanInterop.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copyRegion);

        var toPresent = new VulkanInterop.VkImageMemoryBarrier
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
            srcAccessMask = VulkanInterop.VK_ACCESS_TRANSFER_WRITE_BIT,
            dstAccessMask = 0,
            oldLayout = VulkanInterop.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
            newLayout = VulkanInterop.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
            srcQueueFamilyIndex = VulkanInterop.VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VulkanInterop.VK_QUEUE_FAMILY_IGNORED,
            image = _swapchainImages[imgIdx],
            subresourceRange = range
        };
        _vkCmdPipelineBarrier(cmd, VulkanInterop.VK_PIPELINE_STAGE_TRANSFER_BIT, VulkanInterop.VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &toPresent);

        ThrowIfVkFailed(_vkEndCommandBuffer(cmd), "vkEndCommandBuffer");

        uint waitStage = VulkanInterop.VK_PIPELINE_STAGE_TRANSFER_BIT;
        var submitInfo = new VulkanInterop.VkSubmitInfo
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_SUBMIT_INFO,
            waitSemaphoreCount = 1,
            pWaitSemaphores = &waitSem,
            pWaitDstStageMask = &waitStage,
            commandBufferCount = 1,
            pCommandBuffers = &cmd,
            signalSemaphoreCount = 1,
            pSignalSemaphores = &signalSem
        };
        ThrowIfVkFailed(_vkQueueSubmit(_vkQueue, 1, &submitInfo, fence), "vkQueueSubmit");

        ulong swapchain = _vkSwapchain;
        var presentInfo = new VulkanInterop.VkPresentInfoKHR
        {
            sType = VulkanInterop.VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
            waitSemaphoreCount = 1,
            pWaitSemaphores = &signalSem,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &imgIdx
        };
        int presRes = _vkQueuePresentKHR(_vkQueue, &presentInfo);
        if (presRes == VulkanInterop.VK_ERROR_OUT_OF_DATE_KHR || presRes == VulkanInterop.VK_SUBOPTIMAL_KHR)
        {
            _vkDeviceWaitIdle(_vkDevice);
            CreateSwapchainAndViews(vsync);
        }
        else if (presRes != VulkanInterop.VK_SUCCESS)
        {
            ThrowIfVkFailed(presRes, "vkQueuePresentKHR");
        }

        _frameSlot = (_frameSlot + 1) % MaxFramesInFlight;
        _presentCount++;
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Dimensions must be positive.");
        }
        if (width == _width && height == _height)
        {
            return;
        }

        _vkDeviceWaitIdle(_vkDevice);
        _nativeTargetAcquired = false;
        _width = width;
        _height = height;
        CreateSwapchainAndViews(_presentMode == VulkanInterop.VK_PRESENT_MODE_FIFO_KHR);
        AllocateStagingBuffers(_width, _height);
        _frameSlot = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ThrowIfVkFailed(int vkResult, string callSite)
    {
        if (vkResult != VulkanInterop.VK_SUCCESS)
        {
            throw new InvalidOperationException($"{callSite} failed with VkResult {vkResult}.");
        }
    }

    ~VulkanSwapchain() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_vkDevice != IntPtr.Zero && _vkDeviceWaitIdle != null)
        {
            try { _vkDeviceWaitIdle(_vkDevice); } catch { }
        }

        ReleaseStagingBuffers();
        DestroyImageViews();

        if (_vkSwapchain != 0 && _vkDestroySwapchainKHR != null)
        {
            _vkDestroySwapchainKHR(_vkDevice, _vkSwapchain, IntPtr.Zero);
            _vkSwapchain = 0;
        }

        for (int i = 0; i < MaxFramesInFlight; i++)
        {
            if (_inFlightFences[i] != 0 && _vkDestroyFence != null) { _vkDestroyFence(_vkDevice, _inFlightFences[i], IntPtr.Zero); _inFlightFences[i] = 0; }
            if (_renderFinishedSemaphores[i] != 0 && _vkDestroySemaphore != null) { _vkDestroySemaphore(_vkDevice, _renderFinishedSemaphores[i], IntPtr.Zero); _renderFinishedSemaphores[i] = 0; }
            if (_imageAvailableSemaphores[i] != 0 && _vkDestroySemaphore != null) { _vkDestroySemaphore(_vkDevice, _imageAvailableSemaphores[i], IntPtr.Zero); _imageAvailableSemaphores[i] = 0; }
        }

        if (_vkCommandPool != 0 && _vkDestroyCommandPool != null)
        {
            _vkDestroyCommandPool(_vkDevice, _vkCommandPool, IntPtr.Zero);
            _vkCommandPool = 0;
        }

        if (_vkDevice != IntPtr.Zero && _vkDestroyDevice != null)
        {
            _vkDestroyDevice(_vkDevice, IntPtr.Zero);
            _vkDevice = IntPtr.Zero;
        }

        if (_vkSurface != 0 && _vkInstance != IntPtr.Zero && _vkDestroySurfaceKHR != null)
        {
            _vkDestroySurfaceKHR(_vkInstance, _vkSurface, IntPtr.Zero);
            _vkSurface = 0;
        }

        if (_vkInstance != IntPtr.Zero && _vkDestroyInstance != null)
        {
            _vkDestroyInstance(_vkInstance, IntPtr.Zero);
            _vkInstance = IntPtr.Zero;
        }

        if (_vulkanLib != IntPtr.Zero)
        {
            NativeLibrary.Free(_vulkanLib);
            _vulkanLib = IntPtr.Zero;
        }

        GC.SuppressFinalize(this);
    }
}
