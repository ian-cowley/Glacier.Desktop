namespace Glacier.Desktop.Windowing.Swapchain.Vulkan;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class VulkanInterop
{
    public const int VK_SUCCESS = 0;
    public const int VK_NOT_READY = 1;
    public const int VK_TIMEOUT = 2;
    public const int VK_SUBOPTIMAL_KHR = 1000001003;
    public const int VK_ERROR_OUT_OF_DATE_KHR = -1000001004;

    public const int VK_STRUCTURE_TYPE_APPLICATION_INFO = 0;
    public const int VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO = 1;
    public const int VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO = 2;
    public const int VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO = 3;
    public const int VK_STRUCTURE_TYPE_SUBMIT_INFO = 4;
    public const int VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO = 5;
    public const int VK_STRUCTURE_TYPE_FENCE_CREATE_INFO = 8;
    public const int VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO = 9;
    public const int VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO = 12;
    public const int VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO = 15;
    public const int VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO = 39;
    public const int VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO = 40;
    public const int VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO = 42;
    public const int VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER = 45;
    public const int VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR = 1000001000;
    public const int VK_STRUCTURE_TYPE_PRESENT_INFO_KHR = 1000001001;
    public const int VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR = 1000004000;
    public const int VK_STRUCTURE_TYPE_WAYLAND_SURFACE_CREATE_INFO_KHR = 1000006000;
    public const int VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR = 1000008000;
    public const int VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR = 1000009000;
    public const int VK_STRUCTURE_TYPE_HDR_METADATA_EXT = 1000105000;

    public const int VK_FORMAT_R8G8B8A8_UNORM = 37;
    public const int VK_FORMAT_B8G8R8A8_UNORM = 44;
    public const int VK_FORMAT_A2B10G10R10_UNORM_PACK32 = 64;
    public const int VK_FORMAT_R16G16B16A16_SFLOAT = 97;

    public const int VK_COLOR_SPACE_SRGB_NONLINEAR_KHR = 0;
    public const int VK_COLOR_SPACE_EXTENDED_SRGB_LINEAR_EXT = 1000104000;
    public const int VK_COLOR_SPACE_HDR10_ST2084_EXT = 1000104008;

    public const int VK_PRESENT_MODE_IMMEDIATE_KHR = 0;
    public const int VK_PRESENT_MODE_MAILBOX_KHR = 1;
    public const int VK_PRESENT_MODE_FIFO_KHR = 2;
    public const int VK_PRESENT_MODE_FIFO_RELAXED_KHR = 3;

    public const uint VK_QUEUE_GRAPHICS_BIT = 0x00000001;
    public const uint VK_QUEUE_TRANSFER_BIT = 0x00000004;

    public const uint VK_BUFFER_USAGE_TRANSFER_SRC_BIT = 0x00000001;
    public const uint VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT = 0x00000002;
    public const uint VK_MEMORY_PROPERTY_HOST_COHERENT_BIT = 0x00000004;

    public const uint VK_IMAGE_USAGE_TRANSFER_DST_BIT = 0x00000002;
    public const uint VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT = 0x00000010;
    public const uint VK_IMAGE_ASPECT_COLOR_BIT = 0x00000001;

    public const int VK_IMAGE_LAYOUT_UNDEFINED = 0;
    public const int VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL = 7;
    public const int VK_IMAGE_LAYOUT_PRESENT_SRC_KHR = 1000001002;

    public const int VK_IMAGE_VIEW_TYPE_2D = 1;
    public const int VK_SHARING_MODE_EXCLUSIVE = 0;
    public const int VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR = 0x00000001;
    public const int VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR = 0x00000001;

    public const uint VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT = 0x00000002;
    public const int VK_COMMAND_BUFFER_LEVEL_PRIMARY = 0;
    public const uint VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT = 0x00000001;
    public const uint VK_FENCE_CREATE_SIGNALED_BIT = 0x00000001;

    public const uint VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT = 0x00000001;
    public const uint VK_PIPELINE_STAGE_TRANSFER_BIT = 0x00001000;
    public const uint VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT = 0x00000400;
    public const uint VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT = 0x00002000;

    public const uint VK_ACCESS_TRANSFER_WRITE_BIT = 0x00001000;
    public const uint VK_QUEUE_FAMILY_IGNORED = ~0u;
    public const ulong VK_WHOLE_SIZE = ~0UL;

    [StructLayout(LayoutKind.Sequential)]
    public struct VkApplicationInfo
    {
        public int sType;
        public IntPtr pNext;
        public byte* pApplicationName;
        public uint applicationVersion;
        public byte* pEngineName;
        public uint engineVersion;
        public uint apiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkInstanceCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public VkApplicationInfo* pApplicationInfo;
        public uint enabledLayerCount;
        public byte** ppEnabledLayerNames;
        public uint enabledExtensionCount;
        public byte** ppEnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkExtensionProperties
    {
        public fixed byte extensionName[256];
        public uint specVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkExtent2D
    {
        public uint width;
        public uint height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkExtent3D
    {
        public uint width;
        public uint height;
        public uint depth;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkOffset3D
    {
        public int x;
        public int y;
        public int z;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkWin32SurfaceCreateInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public IntPtr hinstance;
        public IntPtr hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkXlibSurfaceCreateInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public IntPtr dpy;
        public IntPtr window;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkWaylandSurfaceCreateInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public IntPtr display;
        public IntPtr surface;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkAndroidSurfaceCreateInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public IntPtr window;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkQueueFamilyProperties
    {
        public uint queueFlags;
        public uint queueCount;
        public uint timestampValidBits;
        public VkExtent3D minImageTransferGranularity;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkDeviceQueueCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public uint queueFamilyIndex;
        public uint queueCount;
        public float* pQueuePriorities;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkDeviceCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public uint queueCreateInfoCount;
        public VkDeviceQueueCreateInfo* pQueueCreateInfos;
        public uint enabledLayerCount;
        public byte** ppEnabledLayerNames;
        public uint enabledExtensionCount;
        public byte** ppEnabledExtensionNames;
        public IntPtr pEnabledFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkSurfaceCapabilitiesKHR
    {
        public uint minImageCount;
        public uint maxImageCount;
        public VkExtent2D currentExtent;
        public VkExtent2D minImageExtent;
        public VkExtent2D maxImageExtent;
        public uint maxImageArrayLayers;
        public uint supportedTransforms;
        public int currentTransform;
        public uint supportedCompositeAlpha;
        public uint supportedUsageFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkSurfaceFormatKHR
    {
        public int format;
        public int colorSpace;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkSwapchainCreateInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public ulong surface;
        public uint minImageCount;
        public int imageFormat;
        public int imageColorSpace;
        public VkExtent2D imageExtent;
        public uint imageArrayLayers;
        public uint imageUsage;
        public int imageSharingMode;
        public uint queueFamilyIndexCount;
        public uint* pQueueFamilyIndices;
        public int preTransform;
        public int compositeAlpha;
        public int presentMode;
        public uint clipped;
        public ulong oldSwapchain;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkComponentMapping
    {
        public int r, g, b, a;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkImageSubresourceRange
    {
        public uint aspectMask;
        public uint baseMipLevel;
        public uint levelCount;
        public uint baseArrayLayer;
        public uint layerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkImageViewCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public ulong image;
        public int viewType;
        public int format;
        public VkComponentMapping components;
        public VkImageSubresourceRange subresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkBufferCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public ulong size;
        public uint usage;
        public int sharingMode;
        public uint queueFamilyIndexCount;
        public uint* pQueueFamilyIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkMemoryRequirements
    {
        public ulong size;
        public ulong alignment;
        public uint memoryTypeBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkMemoryAllocateInfo
    {
        public int sType;
        public IntPtr pNext;
        public ulong allocationSize;
        public uint memoryTypeIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkMemoryType
    {
        public uint propertyFlags;
        public uint heapIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkMemoryHeap
    {
        public ulong size;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkPhysicalDeviceMemoryProperties
    {
        public uint memoryTypeCount;
        public VkMemoryType memoryTypes0, memoryTypes1, memoryTypes2, memoryTypes3,
            memoryTypes4, memoryTypes5, memoryTypes6, memoryTypes7,
            memoryTypes8, memoryTypes9, memoryTypes10, memoryTypes11,
            memoryTypes12, memoryTypes13, memoryTypes14, memoryTypes15,
            memoryTypes16, memoryTypes17, memoryTypes18, memoryTypes19,
            memoryTypes20, memoryTypes21, memoryTypes22, memoryTypes23,
            memoryTypes24, memoryTypes25, memoryTypes26, memoryTypes27,
            memoryTypes28, memoryTypes29, memoryTypes30, memoryTypes31;
        public uint memoryHeapCount;
        public VkMemoryHeap memoryHeaps0, memoryHeaps1, memoryHeaps2, memoryHeaps3,
            memoryHeaps4, memoryHeaps5, memoryHeaps6, memoryHeaps7,
            memoryHeaps8, memoryHeaps9, memoryHeaps10, memoryHeaps11,
            memoryHeaps12, memoryHeaps13, memoryHeaps14, memoryHeaps15;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkCommandPoolCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public uint queueFamilyIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkCommandBufferAllocateInfo
    {
        public int sType;
        public IntPtr pNext;
        public ulong commandPool;
        public int level;
        public uint commandBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkCommandBufferBeginInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
        public IntPtr pInheritanceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkSemaphoreCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkFenceCreateInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkImageMemoryBarrier
    {
        public int sType;
        public IntPtr pNext;
        public uint srcAccessMask;
        public uint dstAccessMask;
        public int oldLayout;
        public int newLayout;
        public uint srcQueueFamilyIndex;
        public uint dstQueueFamilyIndex;
        public ulong image;
        public VkImageSubresourceRange subresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkImageSubresourceLayers
    {
        public uint aspectMask;
        public uint mipLevel;
        public uint baseArrayLayer;
        public uint layerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkBufferImageCopy
    {
        public ulong bufferOffset;
        public uint bufferRowLength;
        public uint bufferImageHeight;
        public VkImageSubresourceLayers imageSubresource;
        public VkOffset3D imageOffset;
        public VkExtent3D imageExtent;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkSubmitInfo
    {
        public int sType;
        public IntPtr pNext;
        public uint waitSemaphoreCount;
        public ulong* pWaitSemaphores;
        public uint* pWaitDstStageMask;
        public uint commandBufferCount;
        public IntPtr* pCommandBuffers;
        public uint signalSemaphoreCount;
        public ulong* pSignalSemaphores;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkPresentInfoKHR
    {
        public int sType;
        public IntPtr pNext;
        public uint waitSemaphoreCount;
        public ulong* pWaitSemaphores;
        public uint swapchainCount;
        public ulong* pSwapchains;
        public uint* pImageIndices;
        public int* pResults;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkXYColorEXT
    {
        public float x;
        public float y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VkHdrMetadataEXT
    {
        public int sType;
        public IntPtr pNext;
        public VkXYColorEXT displayPrimaryRed;
        public VkXYColorEXT displayPrimaryGreen;
        public VkXYColorEXT displayPrimaryBlue;
        public VkXYColorEXT whitePoint;
        public float maxLuminance;
        public float minLuminance;
        public float maxContentLightLevel;
        public float maxFrameAverageLightLevel;
    }

    public static bool TryLoadVulkanLoader(out IntPtr libraryHandle)
    {
        ReadOnlySpan<string> candidates = OperatingSystem.IsWindows()
            ? ["vulkan-1.dll"]
            : OperatingSystem.IsMacOS()
                ? ["libvulkan.1.dylib", "libMoltenVK.dylib"]
                : ["libvulkan.so.1", "libvulkan.so"];

        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], out libraryHandle))
            {
                return true;
            }
        }

        libraryHandle = IntPtr.Zero;
        return false;
    }
}
