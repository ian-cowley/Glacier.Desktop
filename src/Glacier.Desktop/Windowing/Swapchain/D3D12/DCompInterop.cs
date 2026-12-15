namespace Glacier.Desktop.Windowing.Swapchain.D3D12;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class DCompInterop
{
    private const string DCompDll = "dcomp.dll";

    public static readonly Guid IID_IDCompositionDevice = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");

    [LibraryImport(DCompDll)]
    public static partial int DCompositionCreateDevice(
        IntPtr dxgiDevice,
        in Guid iid,
        out IntPtr dcompositionDevice);

    public static int Commit(IntPtr dcompDevice)
    {
        void** vtbl = *(void***)dcompDevice;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[3];
        return fn(dcompDevice);
    }

    public static int CreateTargetForHwnd(IntPtr dcompDevice, IntPtr hwnd, bool topmost, out IntPtr target)
    {
        void** vtbl = *(void***)dcompDevice;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr*, int>)vtbl[6];
        fixed (IntPtr* pTarget = &target)
        {
            return fn(dcompDevice, hwnd, topmost ? 1 : 0, pTarget);
        }
    }

    public static int CreateVisual(IntPtr dcompDevice, out IntPtr visual)
    {
        void** vtbl = *(void***)dcompDevice;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[7];
        fixed (IntPtr* pVisual = &visual)
        {
            return fn(dcompDevice, pVisual);
        }
    }

    public static int TargetSetRoot(IntPtr dcompTarget, IntPtr visual)
    {
        void** vtbl = *(void***)dcompTarget;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[3];
        return fn(dcompTarget, visual);
    }

    public static int VisualSetContent(IntPtr dcompVisual, IntPtr content)
    {
        void** vtbl = *(void***)dcompVisual;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[15];
        return fn(dcompVisual, content);
    }
}
