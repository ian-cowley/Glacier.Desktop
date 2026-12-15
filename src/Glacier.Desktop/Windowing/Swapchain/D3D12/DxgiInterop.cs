namespace Glacier.Desktop.Windowing.Swapchain.D3D12;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class DxgiInterop
{
    private const string DxgiDll = "dxgi.dll";

    public const uint DXGI_CREATE_FACTORY_DEBUG = 0x01;
    public const uint DXGI_MWA_NO_ALT_ENTER = 1 << 1;

    public const uint DXGI_USAGE_RENDER_TARGET_OUTPUT = 0x00000020;

    public const uint DXGI_SWAP_EFFECT_DISCARD = 0;
    public const uint DXGI_SWAP_EFFECT_SEQUENTIAL = 1;
    public const uint DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL = 3;
    public const uint DXGI_SWAP_EFFECT_FLIP_DISCARD = 4;

    public const uint DXGI_SWAP_CHAIN_FLAG_NONPREROTATED = 1;
    public const uint DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH = 2;
    public const uint DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT = 64;
    public const uint DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING = 2048;

    public const uint DXGI_SCALING_STRETCH = 0;
    public const uint DXGI_SCALING_NONE = 1;
    public const uint DXGI_SCALING_ASPECT_RATIO_STRETCH = 2;

    public const uint DXGI_ALPHA_MODE_UNSPECIFIED = 0;
    public const uint DXGI_ALPHA_MODE_PREMULTIPLIED = 1;
    public const uint DXGI_ALPHA_MODE_STRAIGHT = 2;
    public const uint DXGI_ALPHA_MODE_IGNORE = 3;

    public const uint DXGI_PRESENT_ALLOW_TEARING = 0x00000200;
    public const uint DXGI_PRESENT_DO_NOT_WAIT = 0x00000008;

    public const uint DXGI_FEATURE_PRESENT_ALLOW_TEARING = 0;
    public const uint DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE = 2;

    public const int DXGI_FORMAT_R8G8B8A8_UNORM = 28;
    public const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    public const int DXGI_FORMAT_R10G10B10A2_UNORM = 24;
    public const int DXGI_FORMAT_R16G16B16A16_FLOAT = 10;

    public const int DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709 = 0;
    public const int DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709 = 1;
    public const int DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 = 12;

    public const int DXGI_HDR_METADATA_TYPE_HDR10 = 1;

    public const uint DXGI_SWAP_CHAIN_COLOR_SPACE_SUPPORT_FLAG_PRESENT = 0x1;

    public static readonly Guid IID_IDXGIAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");
    public static readonly Guid IID_IDXGIFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    public static readonly Guid IID_IDXGIFactory5 = new("7632e1f5-ee65-4dca-87fd-84cd75f8838d");
    public static readonly Guid IID_IDXGIFactory6 = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
    public static readonly Guid IID_IDXGISwapChain1 = new("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
    public static readonly Guid IID_IDXGISwapChain3 = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    public static readonly Guid IID_IDXGISwapChain4 = new("3D585D5A-BD4A-489E-B1F4-3DBCB6452FFB");
    public static readonly Guid IID_ID3D12Device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    public static readonly Guid IID_ID3D12CommandQueue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    public static readonly Guid IID_ID3D12CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    public static readonly Guid IID_ID3D12GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    public static readonly Guid IID_ID3D12DescriptorHeap = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    public static readonly Guid IID_ID3D12Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
    public static readonly Guid IID_ID3D12Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_RATIONAL
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SAMPLE_DESC
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SWAP_CHAIN_DESC1
    {
        public uint Width;
        public uint Height;
        public int Format;
        public int Stereo;
        public DXGI_SAMPLE_DESC SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public uint Scaling;
        public uint SwapEffect;
        public uint AlphaMode;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_SWAP_CHAIN_FULLSCREEN_DESC
    {
        public DXGI_RATIONAL RefreshRate;
        public uint ScanlineOrdering;
        public uint Scaling;
        public int Windowed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_PRESENT_PARAMETERS
    {
        public uint DirtyRectsCount;
        public RECT* pDirtyRects;
        public RECT* pScrollRect;
        public POINT* pScrollOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_HDR_METADATA_HDR10
    {
        public ushort RedPrimary0;
        public ushort RedPrimary1;
        public ushort GreenPrimary0;
        public ushort GreenPrimary1;
        public ushort BluePrimary0;
        public ushort BluePrimary1;
        public ushort WhitePoint0;
        public ushort WhitePoint1;
        public uint MaxMasteringLuminance;
        public uint MinMasteringLuminance;
        public ushort MaxContentLightLevel;
        public ushort MaxFrameAverageLightLevel;
    }

    [LibraryImport(DxgiDll)]
    public static partial int CreateDXGIFactory2(uint Flags, in Guid riid, out IntPtr ppFactory);

    public static int QueryInterface(IntPtr unk, in Guid iid, out IntPtr obj)
    {
        void** vtbl = *(void***)unk;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtbl[0];
        fixed (Guid* pIid = &iid)
        fixed (IntPtr* pOut = &obj)
        {
            return fn(unk, pIid, pOut);
        }
    }

    public static uint Release(IntPtr unk)
    {
        if (unk == IntPtr.Zero) return 0;
        void** vtbl = *(void***)unk;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
        return fn(unk);
    }
}
