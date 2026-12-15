namespace Glacier.Desktop.Tests;

using System;
using System.Runtime.InteropServices;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Win32;
using Glacier.Desktop.Windowing.Swapchain;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Metal;
using Xunit;

public sealed class GpuSwapchainAndDpiHardwareTests
{
    [Fact]
    public unsafe void D3D12Interop_StructSizes_MatchWindowsSdkAbi()
    {
        Assert.Equal(32, sizeof(D3D12Interop.D3D12_RESOURCE_BARRIER));
        Assert.Equal(48, sizeof(D3D12Interop.D3D12_TEXTURE_COPY_LOCATION));
        Assert.Equal(48, sizeof(DxgiInterop.DXGI_SWAP_CHAIN_DESC1));
    }

    [Fact]
    public unsafe void D3D12Swapchain_DirectComposition_NativeTarget_And_NonAlignedWidth_WorkOnHardware()
    {
        if (!OperatingSystem.IsWindows()) return;

        // 1. DirectComposition + Native Target + PresentNativeTarget with dirty rects
        using (var dcompWin = new Win32Window(new WindowOptions
        {
            Title = "DCompProbe",
            Width = 320,
            Height = 200,
            IsVisible = false,
            EnableRawInput = false,
            UseDirectComposition = true
        }))
        {
            var desc = new SwapchainDescription(320, 200, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: true, UseDirectComposition: true, DpiScale: dcompWin.DpiScale);
            using var swapchain = (D3D12Swapchain)dcompWin.CreateSwapchain(desc);

            Assert.True(swapchain.IsDirectCompositionEnabled);
            Assert.True(swapchain.IsHardwareDeviceAvailable);
            Assert.NotEqual(IntPtr.Zero, swapchain.NativeDevice);
            Assert.NotEqual(IntPtr.Zero, swapchain.NativeQueue);
            Assert.NotEqual(IntPtr.Zero, swapchain.SwapChainHandle);
            Assert.NotEqual(IntPtr.Zero, swapchain.WaitableObject);

            Assert.True(swapchain.AcquireNativeTarget(out SwapchainNativeTarget target0));
            Assert.Equal(SwapchainBackend.Direct3D12, target0.Backend);
            Assert.NotEqual(IntPtr.Zero, target0.ResourceHandle);
            Assert.NotEqual(IntPtr.Zero, target0.ViewOrLayoutHandle);
            Assert.Throws<InvalidOperationException>(() => swapchain.AcquireNativeTarget(out _));
            swapchain.PresentNativeTarget(vsync: false); // First flip present (full-frame per DXGI Flip-Model contract)

            // Second frame: dirty-rectangle partial Present1
            Assert.True(swapchain.AcquireNativeTarget(out _));
            Span<RectI> dirty = [new RectI(10, 10, 64, 32)];
            swapchain.PresentNativeTarget(vsync: false, dirtyRects: dirty);
            Assert.False(swapchain.IsNativeTargetAcquired);
            Assert.Equal(2UL, swapchain.PresentCount);

            swapchain.Resize(400, 240);
            Assert.Equal(400, swapchain.Width);
            Assert.Equal(240, swapchain.Height);
        }

        // 2. Non-256-aligned width (100px * 4bpp = 400B != multiple of 256) upload-heap copy path
        using (var win = new Win32Window(new WindowOptions { Width = 100, Height = 80, IsVisible = false, EnableRawInput = false }))
        {
            using var sc = new D3D12Swapchain(win.NativeHandle, new SwapchainDescription(100, 80, BufferCount: 2));
            Span<byte> buf = new((void*)sc.CurrentBackBuffer, (int)sc.BufferByteSize);
            buf.Fill(0x42);
            sc.Present(vsync: false);
            Assert.Equal(1UL, sc.PresentCount);
        }
    }

    [Fact]
    public void Win32Window_DpiAwareness_TextInput_And_MetalHonestGate()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            Assert.Throws<PlatformNotSupportedException>(() => new MetalSwapchain(new IntPtr(1), new SwapchainDescription(64, 64)));
        }

        if (!OperatingSystem.IsWindows()) return;

        using var win = new Win32Window(new WindowOptions { Width = 400, Height = 300, IsVisible = false, EnableRawInput = false });
        Assert.True(win.DpiScale >= 0.5f && win.DpiScale <= 4.0f);
        Assert.True(win.PhysicalSize.Width >= 200);

        float? observedDpi = null;
        win.DpiChanged += s => observedDpi = s;

        var tb = new TextBox { Width = 200f, Height = 30f };
        win.RootVisual = tb;
        win.InputRouter.SetFocus(tb);

        // Send WM_DPICHANGED (144 DPI = 1.5x fractional scaling) and post WM_CHAR ('G')
        User32.SendMessageW(win.NativeHandle, User32.WM_DPICHANGED, (IntPtr)((144 << 16) | 144), IntPtr.Zero);
        User32.PostMessageW(win.NativeHandle, User32.WM_CHAR, (IntPtr)'G', IntPtr.Zero);
        win.PollEvents();

        Assert.NotNull(observedDpi);
        Assert.Equal(1.5f, observedDpi.Value, 3);
        Assert.Equal("G", tb.Text);
    }
}
