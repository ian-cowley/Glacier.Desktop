namespace Glacier.Desktop.Windowing.Swapchain;

using System;
using Glacier.Desktop.Windowing.Platform.Mac;
using Glacier.Desktop.Windowing.Platform.Mobile;

/// <summary>
/// Factory for selecting and constructing presentation swapchains matching the target platform and window.
/// </summary>
public static class SwapchainFactory
{
    /// <summary>
    /// Diagnostic reason from the most recent <see cref="SwapchainBackend.Auto"/> fallback to <see cref="Software.SoftwareSwapchain"/>, if any.
    /// </summary>
    public static string? LastFallbackReason { get; private set; }

    /// <summary>
    /// Creates a swapchain bound to the specified window.
    /// When <paramref name="backend"/> is <see cref="SwapchainBackend.Auto"/>, attempts the platform's primary GPU swapchain
    /// and cleanly falls back to <see cref="Software.SoftwareSwapchain"/> in headless or non-accelerated environments,
    /// recording <see cref="LastFallbackReason"/>. Explicit GPU backend selections throw on failure without silent fallback.
    /// </summary>
    public static ISwapchain Create(IWindow window, SwapchainDescription desc, SwapchainBackend backend = SwapchainBackend.Auto)
    {
        ArgumentNullException.ThrowIfNull(window);
        LastFallbackReason = null;

        if (backend == SwapchainBackend.Software)
        {
            return new Software.SoftwareSwapchain(desc, window);
        }

        switch (backend)
        {
            case SwapchainBackend.Direct3D12:
                return new D3D12.D3D12Swapchain(window.NativeHandle, desc);

            case SwapchainBackend.Vulkan:
                return new Vulkan.VulkanSwapchain(window, desc);

            case SwapchainBackend.Metal:
                IntPtr metalTarget = window switch
                {
                    CocoaWindow cw when cw.MetalLayer != IntPtr.Zero => cw.MetalLayer,
                    IosUiWindow iw when iw.MetalLayer != IntPtr.Zero => iw.MetalLayer,
                    _ => window.NativeHandle
                };
                return new Metal.MetalSwapchain(metalTarget, desc);

            case SwapchainBackend.Auto:
            default:
                if (window is Platform.Headless.HeadlessWindow || window.NativeHandle == IntPtr.Zero)
                {
                    LastFallbackReason = "Headless window or null native handle.";
                    return new Software.SoftwareSwapchain(desc, window);
                }

                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        return new D3D12.D3D12Swapchain(window.NativeHandle, desc);
                    }
                    catch (Exception ex)
                    {
                        LastFallbackReason = $"D3D12Swapchain unavailable: {ex.Message}";
                        System.Diagnostics.Trace.TraceWarning($"[SwapchainFactory] {LastFallbackReason}");
                        return new Software.SoftwareSwapchain(desc, window);
                    }
                }

                if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
                {
                    try
                    {
                        IntPtr layer = window switch
                        {
                            CocoaWindow cw when cw.MetalLayer != IntPtr.Zero => cw.MetalLayer,
                            IosUiWindow iw when iw.MetalLayer != IntPtr.Zero => iw.MetalLayer,
                            _ => window.NativeHandle
                        };
                        if (layer != IntPtr.Zero)
                        {
                            return new Metal.MetalSwapchain(layer, desc);
                        }
                        LastFallbackReason = "CAMetalLayer is not attached.";
                    }
                    catch (Exception ex)
                    {
                        LastFallbackReason = $"MetalSwapchain unavailable: {ex.Message}";
                        System.Diagnostics.Trace.TraceWarning($"[SwapchainFactory] {LastFallbackReason}");
                    }
                    return new Software.SoftwareSwapchain(desc, window);
                }

                if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
                {
                    try
                    {
                        return new Vulkan.VulkanSwapchain(window, desc);
                    }
                    catch (Exception ex)
                    {
                        LastFallbackReason = $"VulkanSwapchain unavailable: {ex.Message}";
                        System.Diagnostics.Trace.TraceWarning($"[SwapchainFactory] {LastFallbackReason}");
                        return new Software.SoftwareSwapchain(desc, window);
                    }
                }

                LastFallbackReason = "Unsupported platform for hardware GPU swapchain.";
                return new Software.SoftwareSwapchain(desc, window);
        }
    }
}
