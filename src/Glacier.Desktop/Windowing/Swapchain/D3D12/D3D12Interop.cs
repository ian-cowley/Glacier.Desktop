namespace Glacier.Desktop.Windowing.Swapchain.D3D12;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class D3D12Interop
{
    private const string D3D12Dll = "d3d12.dll";

    public const uint D3D_FEATURE_LEVEL_11_0 = 0xb000;
    public const uint D3D_FEATURE_LEVEL_12_0 = 0xc000;

    public const int D3D12_COMMAND_LIST_TYPE_DIRECT = 0;
    public const int D3D12_COMMAND_QUEUE_PRIORITY_NORMAL = 0;
    public const int D3D12_COMMAND_QUEUE_FLAG_NONE = 0;

    public const int D3D12_DESCRIPTOR_HEAP_TYPE_RTV = 2;
    public const int D3D12_DESCRIPTOR_HEAP_FLAG_NONE = 0;

    public const int D3D12_HEAP_TYPE_DEFAULT = 1;
    public const int D3D12_HEAP_TYPE_UPLOAD = 2;

    public const int D3D12_RESOURCE_DIMENSION_BUFFER = 1;
    public const int D3D12_RESOURCE_DIMENSION_TEXTURE2D = 3;

    public const int D3D12_TEXTURE_LAYOUT_ROW_MAJOR = 1;

    public const uint D3D12_RESOURCE_STATE_COMMON = 0;
    public const uint D3D12_RESOURCE_STATE_COPY_DEST = 0x400;
    public const uint D3D12_RESOURCE_STATE_GENERIC_READ = 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800;
    public const uint D3D12_RESOURCE_STATE_RENDER_TARGET = 0x4;
    public const uint D3D12_RESOURCE_STATE_PRESENT = 0;

    public const uint D3D12_TEXTURE_DATA_PITCH_ALIGNMENT = 256;
    public const uint D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES = 0xffffffff;

    public const int D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX = 0;
    public const int D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_COMMAND_QUEUE_DESC
    {
        public int Type;
        public int Priority;
        public int Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_DESCRIPTOR_HEAP_DESC
    {
        public int Type;
        public uint NumDescriptors;
        public int Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_HEAP_PROPERTIES
    {
        public int Type;
        public int CPUPageProperty;
        public int MemoryPoolPreference;
        public uint CreationNodeMask;
        public uint VisibleNodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_RESOURCE_DESC
    {
        public int Dimension;
        public ulong Alignment;
        public ulong Width;
        public uint Height;
        public ushort DepthOrArraySize;
        public ushort MipLevels;
        public int Format;
        public DxgiInterop.DXGI_SAMPLE_DESC SampleDesc;
        public int Layout;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_RANGE
    {
        public nuint Begin;
        public nuint End;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_SUBRESOURCE_FOOTPRINT
    {
        public int Format;
        public uint Width;
        public uint Height;
        public uint Depth;
        public uint RowPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_PLACED_SUBRESOURCE_FOOTPRINT
    {
        public ulong Offset;
        public D3D12_SUBRESOURCE_FOOTPRINT Footprint;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    public struct D3D12_TEXTURE_COPY_LOCATION
    {
        [FieldOffset(0)]
        public IntPtr pResource;

        [FieldOffset(8)]
        public int Type;

        [FieldOffset(16)]
        public D3D12_PLACED_SUBRESOURCE_FOOTPRINT PlacedFootprint;

        [FieldOffset(16)]
        public uint SubresourceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_RESOURCE_TRANSITION_BARRIER
    {
        public IntPtr pResource;
        public uint Subresource;
        public uint StateBefore;
        public uint StateAfter;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    public struct D3D12_RESOURCE_BARRIER
    {
        [FieldOffset(0)]
        public int Type; // 0 = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION

        [FieldOffset(4)]
        public int Flags;

        [FieldOffset(8)]
        public D3D12_RESOURCE_TRANSITION_BARRIER Transition;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D12_BOX
    {
        public uint left;
        public uint top;
        public uint front;
        public uint right;
        public uint bottom;
        public uint back;
    }

    [LibraryImport(D3D12Dll)]
    public static partial int D3D12CreateDevice(
        IntPtr pAdapter,
        uint MinimumFeatureLevel,
        in Guid riid,
        out IntPtr ppDevice);

    public static D3D12_RESOURCE_BARRIER CreateTransitionBarrier(IntPtr resource, uint stateBefore, uint stateAfter)
    {
        return new D3D12_RESOURCE_BARRIER
        {
            Type = 0,
            Flags = 0,
            Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
            {
                pResource = resource,
                Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                StateBefore = stateBefore,
                StateAfter = stateAfter
            }
        };
    }

    public static nuint GetCpuDescriptorHandleForHeapStart(IntPtr descriptorHeap)
    {
        void** vtbl = *(void***)descriptorHeap;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, nuint*, nuint*>)vtbl[9];
        nuint handle = 0;
        fn(descriptorHeap, &handle);
        return handle;
    }
}
