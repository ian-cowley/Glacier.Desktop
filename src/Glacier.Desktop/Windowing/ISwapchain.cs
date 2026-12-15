namespace Glacier.Desktop.Windowing;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Color space modes supported by hardware presentation swapchains.
/// </summary>
public enum SwapchainColorSpace : byte
{
    Srgb8 = 0,
    Hdr10Bt2020 = 1,
    ScRgbFp16 = 2
}

/// <summary>
/// Native backbuffer pixel format.
/// </summary>
public enum SwapchainPixelFormat : byte
{
    Rgba8Unorm = 0,
    Bgra8Unorm = 1,
    R10G10B10A2Unorm = 2,
    Rgba16Float = 3
}

/// <summary>
/// Integer pixel rectangle used for partial-present dirty damage regions.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RectI(int X, int Y, int Width, int Height);

/// <summary>
/// Native GPU backbuffer target lease returned by <see cref="IGpuSwapchain.AcquireNativeTarget"/>.
/// Allows zero-copy GPU rendering (e.g. Glacier.Game GpuSpriteRenderer or Vello compute compositors)
/// directly onto the hardware swapchain image.
/// </summary>
public readonly record struct SwapchainNativeTarget(
    SwapchainBackend Backend,
    IntPtr ResourceHandle,
    IntPtr ViewOrLayoutHandle,
    uint BackBufferIndex,
    int Width,
    int Height,
    SwapchainPixelFormat PixelFormat,
    SwapchainColorSpace ColorSpace,
    IntPtr WaitSemaphore,
    IntPtr SignalSemaphore);

/// <summary>
/// Defines the contract for a hardware presentation swapchain (Direct3D 12 Flip Model, Vulkan WSI, Apple Metal).
/// Preserves <see cref="CurrentBackBuffer"/> for CPU-upload renderers while supporting <see cref="IGpuSwapchain"/>
/// for zero-copy native GPU rendering.
/// </summary>
public interface ISwapchain : IDisposable
{
    /// <summary>
    /// Gets the current backbuffer width in pixels.
    /// </summary>
    int Width { get; }

    /// <summary>
    /// Gets the current backbuffer height in pixels.
    /// </summary>
    int Height { get; }

    /// <summary>
    /// Gets the pointer to the writable linear RGBA/FP16 staging backbuffer surface for CPU-rendered callers.
    /// </summary>
    IntPtr CurrentBackBuffer { get; }

    /// <summary>
    /// Presents the rendered backbuffer to the display.
    /// </summary>
    /// <param name="vsync">True to synchronize presentation with the vertical blank interval; false for immediate unconstrained presentation (tearing / mailbox).</param>
    void Present(bool vsync = true);

    /// <summary>
    /// Resizes the swapchain backbuffers to match new window dimensions.
    /// </summary>
    /// <param name="width">New width in pixels.</param>
    /// <param name="height">New height in pixels.</param>
    void Resize(int width, int height);
}

/// <summary>
/// Extended hardware swapchain contract exposing native GPU device/queue handles,
/// color space metadata, fractional DPI scale, and zero-copy native target acquisition.
/// </summary>
public interface IGpuSwapchain : ISwapchain
{
    SwapchainBackend BackendKind { get; }
    SwapchainColorSpace ColorSpace { get; }
    SwapchainPixelFormat PixelFormat { get; }
    float DpiScale { get; }

    /// <summary>Native GPU device handle (<c>ID3D12Device*</c>, <c>VkDevice</c>, or <c>id&lt;MTLDevice&gt;</c>).</summary>
    IntPtr NativeDevice { get; }

    /// <summary>Native physical adapter handle (<c>IDXGIAdapter1*</c>, <c>VkPhysicalDevice</c>, or <c>IntPtr.Zero</c>).</summary>
    IntPtr NativePhysicalDevice { get; }

    /// <summary>Native GPU presentation queue handle (<c>ID3D12CommandQueue*</c>, <c>VkQueue</c>, or <c>id&lt;MTLCommandQueue&gt;</c>).</summary>
    IntPtr NativeQueue { get; }

    /// <summary>True when a native GPU target has been acquired for the current frame via <see cref="AcquireNativeTarget"/>.</summary>
    bool IsNativeTargetAcquired { get; }

    /// <summary>
    /// Acquires the next hardware swapchain backbuffer image for direct GPU command recording.
    /// </summary>
    bool AcquireNativeTarget(out SwapchainNativeTarget target);

    /// <summary>
    /// Presents the currently acquired native GPU target, optionally passing dirty damage rectangles.
    /// </summary>
    void PresentNativeTarget(bool vsync = true, ReadOnlySpan<RectI> dirtyRects = default);
}
