namespace Glacier.Desktop.Windowing.Swapchain.D3D12;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Desktop.Windowing.Platform.Win32;

/// <summary>
/// Windows Direct3D 12 / DXGI 1.6 Flip-Model hardware presentation swapchain.
/// Binds a real <c>ID3D12Device</c>, <c>ID3D12CommandQueue</c>, <c>IDXGISwapChain4</c> (<c>DXGI_SWAP_EFFECT_FLIP_DISCARD</c>),
/// optional DirectComposition visual tree (<c>CreateSwapChainForComposition</c>), OS-owned <c>GetFrameLatencyWaitableObject</c>,
/// <c>scRGB FP16</c> / <c>HDR10</c> color spaces, and dirty-rectangle <c>Present1</c>.
/// Preserves <see cref="CurrentBackBuffer"/> via persistently mapped <c>D3D12_HEAP_TYPE_UPLOAD</c> staging buffers
/// while exposing <see cref="AcquireNativeTarget"/> / <see cref="PresentNativeTarget"/> for zero-copy GPU rendering.
/// </summary>
public sealed unsafe class D3D12Swapchain : IGpuSwapchain
{
    private readonly SwapchainDescription _description;
    private readonly IntPtr _hwnd;
    private readonly bool _useDirectComposition;
    private readonly uint _swapEffect;

    private int _width;
    private int _height;
    private uint _currentBufferIndex;
    private readonly int _bufferCount;
    private readonly int _dxgiFormat;
    private readonly SwapchainPixelFormat _pixelFormat;
    private readonly SwapchainColorSpace _colorSpace;
    private readonly uint _bytesPerPixel;
    private uint _uploadRowPitch;
    private nuint _bufferByteSize;

    private IntPtr _dxgiFactory;
    private IntPtr _dxgiAdapter;
    private IntPtr _d3d12Device;
    private IntPtr _commandQueue;
    private IntPtr _rtvHeap;
    private uint _rtvStride;
    private IntPtr _cmdList;
    private IntPtr _fence;
    private IntPtr _fenceEvent;
    private readonly IntPtr[] _cmdAllocators;
    private readonly IntPtr[] _backBuffers;
    private readonly nuint[] _rtvHandles;
    private readonly IntPtr[] _uploadResources;
    private readonly IntPtr[] _uploadMappedPtrs;
    private readonly IntPtr[] _cpuStagingBuffers;
    private readonly bool[] _cpuBufferIsSeparate;
    private readonly ulong[] _fenceValues;
    private ulong _nextFenceValue;

    private IntPtr _swapChain; // IDXGISwapChain3 / IDXGISwapChain4
    private bool _hasSwapChain4;
    private IntPtr _dcompDevice;
    private IntPtr _dcompTarget;
    private IntPtr _dcompVisual;

    private bool _tearingSupported;
    private bool _hasPresentedSinceResize;
    private IntPtr _waitableObject;
    private bool _nativeTargetAcquired;
    private bool _disposed;
    private ulong _presentCount;

    public static bool IsSupported => OperatingSystem.IsWindows();

    public int Width => _width;
    public int Height => _height;
    public int BufferCount => _bufferCount;
    public nuint BufferByteSize => _bufferByteSize;
    public bool IsHdrEnabled => _description.EnableHdr;
    public bool IsDirectCompositionEnabled => _useDirectComposition;
    public bool IsTearingSupported => _tearingSupported;
    public bool IsHardwareDeviceAvailable => _d3d12Device != IntPtr.Zero;
    public IntPtr WaitableObject => _waitableObject;
    public ulong PresentCount => _presentCount;

    public SwapchainBackend BackendKind => SwapchainBackend.Direct3D12;
    public SwapchainColorSpace ColorSpace => _colorSpace;
    public SwapchainPixelFormat PixelFormat => _pixelFormat;
    public float DpiScale => _description.DpiScale;
    public IntPtr NativeDevice => _d3d12Device;
    public IntPtr NativePhysicalDevice => _dxgiAdapter;
    public IntPtr NativeQueue => _commandQueue;
    public IntPtr SwapChainHandle => _swapChain;
    public bool IsNativeTargetAcquired => _nativeTargetAcquired;

    public IntPtr CurrentBackBuffer
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _cpuStagingBuffers[_currentBufferIndex];
        }
    }

    public D3D12Swapchain(IntPtr hwnd, SwapchainDescription desc)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("D3D12Swapchain is only supported on Windows.");
        }
        if (hwnd == IntPtr.Zero || !User32.IsWindow(hwnd))
        {
            throw new ArgumentException("A valid native Win32 HWND is required to create a D3D12Swapchain.", nameof(hwnd));
        }
        if (desc.Width <= 0 || desc.Height <= 0)
        {
            throw new ArgumentException("Swapchain dimensions must be positive non-zero.", nameof(desc));
        }

        _hwnd = hwnd;
        _description = desc;
        _useDirectComposition = desc.UseDirectComposition;
        _swapEffect = _useDirectComposition ? DxgiInterop.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL : DxgiInterop.DXGI_SWAP_EFFECT_FLIP_DISCARD;
        _width = desc.Width;
        _height = desc.Height;
        _bufferCount = Math.Clamp(desc.BufferCount, 2, 4);

        if (desc.EnableHdr)
        {
            _dxgiFormat = DxgiInterop.DXGI_FORMAT_R16G16B16A16_FLOAT;
            _pixelFormat = SwapchainPixelFormat.Rgba16Float;
            _colorSpace = SwapchainColorSpace.ScRgbFp16;
            _bytesPerPixel = 8;
        }
        else
        {
            _dxgiFormat = DxgiInterop.DXGI_FORMAT_R8G8B8A8_UNORM;
            _pixelFormat = SwapchainPixelFormat.Rgba8Unorm;
            _colorSpace = SwapchainColorSpace.Srgb8;
            _bytesPerPixel = 4;
        }

        _cmdAllocators = new IntPtr[_bufferCount];
        _backBuffers = new IntPtr[_bufferCount];
        _rtvHandles = new nuint[_bufferCount];
        _uploadResources = new IntPtr[_bufferCount];
        _uploadMappedPtrs = new IntPtr[_bufferCount];
        _cpuStagingBuffers = new IntPtr[_bufferCount];
        _cpuBufferIsSeparate = new bool[_bufferCount];
        _fenceValues = new ulong[_bufferCount];

        try
        {
            InitializeFactoryAndDevice();
            InitializeCommandInfrastructure();
            CreateSwapChainAndComposition();
            AcquireBackBufferAndUploadResources();
            _currentBufferIndex = GetCurrentBackBufferIndex();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void InitializeFactoryAndDevice()
    {
        int hr = DxgiInterop.CreateDXGIFactory2(0, in DxgiInterop.IID_IDXGIFactory6, out IntPtr factory6);
        if (hr >= 0 && factory6 != IntPtr.Zero)
        {
            _dxgiFactory = factory6;
            // IDXGIFactory6::EnumAdapterByGpuPreference is slot 29
            void** f6Vtbl = *(void***)factory6;
            var enumPref = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, Guid*, IntPtr*, int>)f6Vtbl[29];
            fixed (Guid* pAdapterIid = &DxgiInterop.IID_IDXGIAdapter1)
            fixed (IntPtr* pAdapterOut = &_dxgiAdapter)
            {
                enumPref(factory6, 0, DxgiInterop.DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, pAdapterIid, pAdapterOut);
            }
        }
        else
        {
            hr = DxgiInterop.CreateDXGIFactory2(0, in DxgiInterop.IID_IDXGIFactory4, out _dxgiFactory);
            if (hr < 0 || _dxgiFactory == IntPtr.Zero)
            {
                throw new InvalidOperationException($"DXGI 1.4+ factory creation failed with HRESULT 0x{hr:X8}.");
            }
        }

        if (DxgiInterop.QueryInterface(_dxgiFactory, in DxgiInterop.IID_IDXGIFactory5, out IntPtr factory5) >= 0 && factory5 != IntPtr.Zero)
        {
            try
            {
                void** vtbl = *(void***)factory5;
                var checkFeatureSupport = (delegate* unmanaged[Stdcall]<IntPtr, uint, void*, uint, int>)vtbl[28];
                int allowTearing = 0;
                int hrTear = checkFeatureSupport(factory5, DxgiInterop.DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allowTearing, sizeof(int));
                _tearingSupported = hrTear >= 0 && allowTearing != 0;
            }
            finally
            {
                DxgiInterop.Release(factory5);
            }
        }

        int hrDev = D3D12Interop.D3D12CreateDevice(
            _dxgiAdapter,
            D3D12Interop.D3D_FEATURE_LEVEL_11_0,
            in DxgiInterop.IID_ID3D12Device,
            out _d3d12Device);

        if ((hrDev < 0 || _d3d12Device == IntPtr.Zero) && _dxgiAdapter != IntPtr.Zero)
        {
            DxgiInterop.Release(_dxgiAdapter);
            _dxgiAdapter = IntPtr.Zero;
            hrDev = D3D12Interop.D3D12CreateDevice(
                IntPtr.Zero,
                D3D12Interop.D3D_FEATURE_LEVEL_11_0,
                in DxgiInterop.IID_ID3D12Device,
                out _d3d12Device);
        }

        if (hrDev < 0 || _d3d12Device == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Direct3D 12 hardware device creation failed with HRESULT 0x{hrDev:X8}.");
        }
    }

    private void InitializeCommandInfrastructure()
    {
        void** devVtbl = *(void***)_d3d12Device;

        // [8] CreateCommandQueue
        var queueDesc = new D3D12Interop.D3D12_COMMAND_QUEUE_DESC
        {
            Type = D3D12Interop.D3D12_COMMAND_LIST_TYPE_DIRECT,
            Priority = D3D12Interop.D3D12_COMMAND_QUEUE_PRIORITY_NORMAL,
            Flags = D3D12Interop.D3D12_COMMAND_QUEUE_FLAG_NONE,
            NodeMask = 0
        };
        var createQueue = (delegate* unmanaged[Stdcall]<IntPtr, D3D12Interop.D3D12_COMMAND_QUEUE_DESC*, Guid*, IntPtr*, int>)devVtbl[8];
        fixed (Guid* pQueueIid = &DxgiInterop.IID_ID3D12CommandQueue)
        fixed (IntPtr* pQueue = &_commandQueue)
        {
            int hr = createQueue(_d3d12Device, &queueDesc, pQueueIid, pQueue);
            ThrowIfFailed(hr, "ID3D12Device::CreateCommandQueue");
        }

        // [14] CreateDescriptorHeap (RTV)
        var heapDesc = new D3D12Interop.D3D12_DESCRIPTOR_HEAP_DESC
        {
            Type = D3D12Interop.D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
            NumDescriptors = (uint)_bufferCount,
            Flags = D3D12Interop.D3D12_DESCRIPTOR_HEAP_FLAG_NONE,
            NodeMask = 0
        };
        var createHeap = (delegate* unmanaged[Stdcall]<IntPtr, D3D12Interop.D3D12_DESCRIPTOR_HEAP_DESC*, Guid*, IntPtr*, int>)devVtbl[14];
        fixed (Guid* pHeapIid = &DxgiInterop.IID_ID3D12DescriptorHeap)
        fixed (IntPtr* pHeap = &_rtvHeap)
        {
            int hr = createHeap(_d3d12Device, &heapDesc, pHeapIid, pHeap);
            ThrowIfFailed(hr, "ID3D12Device::CreateDescriptorHeap(RTV)");
        }

        // [15] GetDescriptorHandleIncrementSize
        var getIncSize = (delegate* unmanaged[Stdcall]<IntPtr, int, uint>)devVtbl[15];
        _rtvStride = getIncSize(_d3d12Device, D3D12Interop.D3D12_DESCRIPTOR_HEAP_TYPE_RTV);

        // [9] CreateCommandAllocator
        var createAlloc = (delegate* unmanaged[Stdcall]<IntPtr, int, Guid*, IntPtr*, int>)devVtbl[9];
        fixed (Guid* pAllocIid = &DxgiInterop.IID_ID3D12CommandAllocator)
        {
            for (int i = 0; i < _bufferCount; i++)
            {
                IntPtr alloc = IntPtr.Zero;
                int hr = createAlloc(_d3d12Device, D3D12Interop.D3D12_COMMAND_LIST_TYPE_DIRECT, pAllocIid, &alloc);
                ThrowIfFailed(hr, "ID3D12Device::CreateCommandAllocator");
                _cmdAllocators[i] = alloc;
            }
        }

        // [12] CreateCommandList
        var createList = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, IntPtr, IntPtr, Guid*, IntPtr*, int>)devVtbl[12];
        fixed (Guid* pListIid = &DxgiInterop.IID_ID3D12GraphicsCommandList)
        fixed (IntPtr* pList = &_cmdList)
        {
            int hr = createList(_d3d12Device, 0, D3D12Interop.D3D12_COMMAND_LIST_TYPE_DIRECT, _cmdAllocators[0], IntPtr.Zero, pListIid, pList);
            ThrowIfFailed(hr, "ID3D12Device::CreateCommandList");
        }
        // Close immediately so Reset() works cleanly on first Present
        void** listVtbl = *(void***)_cmdList;
        var closeList = (delegate* unmanaged[Stdcall]<IntPtr, int>)listVtbl[9];
        ThrowIfFailed(closeList(_cmdList), "ID3D12GraphicsCommandList::Close");

        // [36] CreateFence
        var createFence = (delegate* unmanaged[Stdcall]<IntPtr, ulong, int, Guid*, IntPtr*, int>)devVtbl[36];
        fixed (Guid* pFenceIid = &DxgiInterop.IID_ID3D12Fence)
        fixed (IntPtr* pFence = &_fence)
        {
            int hr = createFence(_d3d12Device, 0, 0, pFenceIid, pFence);
            ThrowIfFailed(hr, "ID3D12Device::CreateFence");
        }

        _fenceEvent = Kernel32.CreateEventW(IntPtr.Zero, bManualReset: false, bInitialState: false, lpName: null);
        if (_fenceEvent == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Failed to create D3D12 fence event (Win32 error {Marshal.GetLastWin32Error()}).");
        }
    }

    private void CreateSwapChainAndComposition()
    {
        uint flags = 0;
        if (_description.LowLatencyWaitable)
        {
            flags |= DxgiInterop.DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
        }
        if (!_useDirectComposition && _tearingSupported)
        {
            flags |= DxgiInterop.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;
        }

        var scDesc = new DxgiInterop.DXGI_SWAP_CHAIN_DESC1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = _dxgiFormat,
            Stereo = 0,
            SampleDesc = new DxgiInterop.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            BufferUsage = DxgiInterop.DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = (uint)_bufferCount,
            Scaling = _useDirectComposition ? DxgiInterop.DXGI_SCALING_STRETCH : DxgiInterop.DXGI_SCALING_NONE,
            SwapEffect = _swapEffect,
            AlphaMode = _useDirectComposition ? DxgiInterop.DXGI_ALPHA_MODE_PREMULTIPLIED : DxgiInterop.DXGI_ALPHA_MODE_IGNORE,
            Flags = flags
        };

        void** factoryVtbl = *(void***)_dxgiFactory;
        IntPtr swapChain1 = IntPtr.Zero;

        if (_useDirectComposition)
        {
            // [24] CreateSwapChainForComposition
            var createForComp = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, DxgiInterop.DXGI_SWAP_CHAIN_DESC1*, IntPtr, IntPtr*, int>)factoryVtbl[24];
            int hr = createForComp(_dxgiFactory, _commandQueue, &scDesc, IntPtr.Zero, &swapChain1);
            ThrowIfFailed(hr, "IDXGIFactory2::CreateSwapChainForComposition");
        }
        else
        {
            // [15] CreateSwapChainForHwnd
            var createForHwnd = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, DxgiInterop.DXGI_SWAP_CHAIN_DESC1*, IntPtr, IntPtr, IntPtr*, int>)factoryVtbl[15];
            int hr = createForHwnd(_dxgiFactory, _commandQueue, _hwnd, &scDesc, IntPtr.Zero, IntPtr.Zero, &swapChain1);
            ThrowIfFailed(hr, "IDXGIFactory2::CreateSwapChainForHwnd");

            // [8] MakeWindowAssociation(hwnd, DXGI_MWA_NO_ALT_ENTER)
            var makeAssoc = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)factoryVtbl[8];
            makeAssoc(_dxgiFactory, _hwnd, DxgiInterop.DXGI_MWA_NO_ALT_ENTER);
        }

        try
        {
            if (DxgiInterop.QueryInterface(swapChain1, in DxgiInterop.IID_IDXGISwapChain4, out _swapChain) >= 0 && _swapChain != IntPtr.Zero)
            {
                _hasSwapChain4 = true;
            }
            else
            {
                int hrQi = DxgiInterop.QueryInterface(swapChain1, in DxgiInterop.IID_IDXGISwapChain3, out _swapChain);
                ThrowIfFailed(hrQi, "IDXGISwapChain3 QueryInterface");
            }
        }
        finally
        {
            DxgiInterop.Release(swapChain1);
        }

        if (_description.LowLatencyWaitable)
        {
            void** scVtbl = *(void***)_swapChain;
            // [31] SetMaximumFrameLatency
            var setMaxLat = (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)scVtbl[31];
            setMaxLat(_swapChain, (uint)Math.Min(_bufferCount, 2));

            // [33] GetFrameLatencyWaitableObject
            var getWaitable = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)scVtbl[33];
            _waitableObject = getWaitable(_swapChain);
            if (_waitableObject == IntPtr.Zero)
            {
                throw new InvalidOperationException("IDXGISwapChain2::GetFrameLatencyWaitableObject returned null.");
            }
        }

        if (_description.EnableHdr)
        {
            ConfigureHdrColorSpace();
        }

        if (_useDirectComposition)
        {
            int hrDcomp = DCompInterop.DCompositionCreateDevice(IntPtr.Zero, in DCompInterop.IID_IDCompositionDevice, out _dcompDevice);
            ThrowIfFailed(hrDcomp, "DCompositionCreateDevice");
            ThrowIfFailed(DCompInterop.CreateTargetForHwnd(_dcompDevice, _hwnd, topmost: true, out _dcompTarget), "IDCompositionDevice::CreateTargetForHwnd");
            ThrowIfFailed(DCompInterop.CreateVisual(_dcompDevice, out _dcompVisual), "IDCompositionDevice::CreateVisual");
            ThrowIfFailed(DCompInterop.VisualSetContent(_dcompVisual, _swapChain), "IDCompositionVisual::SetContent");
            ThrowIfFailed(DCompInterop.TargetSetRoot(_dcompTarget, _dcompVisual), "IDCompositionTarget::SetRoot");
            ThrowIfFailed(DCompInterop.Commit(_dcompDevice), "IDCompositionDevice::Commit");
        }
    }

    private void ConfigureHdrColorSpace()
    {
        void** scVtbl = *(void***)_swapChain;
        int dxgiColorSpace = _dxgiFormat == DxgiInterop.DXGI_FORMAT_R16G16B16A16_FLOAT
            ? DxgiInterop.DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709
            : DxgiInterop.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;

        // [37] CheckColorSpaceSupport
        var checkCs = (delegate* unmanaged[Stdcall]<IntPtr, int, uint*, int>)scVtbl[37];
        uint supportFlags = 0;
        int hrCheck = checkCs(_swapChain, dxgiColorSpace, &supportFlags);
        if (hrCheck >= 0 && (supportFlags & DxgiInterop.DXGI_SWAP_CHAIN_COLOR_SPACE_SUPPORT_FLAG_PRESENT) != 0)
        {
            // [38] SetColorSpace1
            var setCs = (delegate* unmanaged[Stdcall]<IntPtr, int, int>)scVtbl[38];
            ThrowIfFailed(setCs(_swapChain, dxgiColorSpace), "IDXGISwapChain3::SetColorSpace1");

            if (_hasSwapChain4 && dxgiColorSpace == DxgiInterop.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)
            {
                // [40] SetHDRMetaData (BT.2020 reference primaries scaled by 50000)
                var meta = new DxgiInterop.DXGI_HDR_METADATA_HDR10
                {
                    RedPrimary0 = 35400,
                    RedPrimary1 = 14600,
                    GreenPrimary0 = 8500,
                    GreenPrimary1 = 39850,
                    BluePrimary0 = 6550,
                    BluePrimary1 = 2300,
                    WhitePoint0 = 15635,
                    WhitePoint1 = 16450,
                    MaxMasteringLuminance = 1000 * 10000,
                    MinMasteringLuminance = 1,
                    MaxContentLightLevel = 1000,
                    MaxFrameAverageLightLevel = 400
                };
                var setHdr = (delegate* unmanaged[Stdcall]<IntPtr, int, uint, void*, int>)scVtbl[40];
                setHdr(_swapChain, DxgiInterop.DXGI_HDR_METADATA_TYPE_HDR10, (uint)sizeof(DxgiInterop.DXGI_HDR_METADATA_HDR10), &meta);
            }
        }
    }

    private void AcquireBackBufferAndUploadResources()
    {
        void** scVtbl = *(void***)_swapChain;
        void** devVtbl = *(void***)_d3d12Device;

        // [9] IDXGISwapChain::GetBuffer
        var getBuffer = (delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, IntPtr*, int>)scVtbl[9];
        // [20] ID3D12Device::CreateRenderTargetView
        var createRtv = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, nuint, void>)devVtbl[20];
        // [27] ID3D12Device::CreateCommittedResource
        var createResource = (delegate* unmanaged[Stdcall]<IntPtr, D3D12Interop.D3D12_HEAP_PROPERTIES*, int, D3D12Interop.D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];

        nuint rtvBase = D3D12Interop.GetCpuDescriptorHandleForHeapStart(_rtvHeap);

        uint tightRowBytes = (uint)_width * _bytesPerPixel;
        uint alignMask = D3D12Interop.D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u;
        _uploadRowPitch = (tightRowBytes + alignMask) & ~alignMask;
        _bufferByteSize = checked((nuint)_width * (nuint)_height * _bytesPerPixel);
        ulong uploadTotalBytes = (ulong)_uploadRowPitch * (ulong)_height;
        bool tightMatchesUpload = _uploadRowPitch == tightRowBytes;

        var uploadHeapProps = new D3D12Interop.D3D12_HEAP_PROPERTIES { Type = D3D12Interop.D3D12_HEAP_TYPE_UPLOAD };
        var uploadDesc = new D3D12Interop.D3D12_RESOURCE_DESC
        {
            Dimension = D3D12Interop.D3D12_RESOURCE_DIMENSION_BUFFER,
            Alignment = 0,
            Width = uploadTotalBytes,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = 0, // DXGI_FORMAT_UNKNOWN for buffers
            SampleDesc = new DxgiInterop.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = D3D12Interop.D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            Flags = 0
        };

        fixed (Guid* pResIid = &DxgiInterop.IID_ID3D12Resource)
        {
            for (int i = 0; i < _bufferCount; i++)
            {
                IntPtr bb = IntPtr.Zero;
                ThrowIfFailed(getBuffer(_swapChain, (uint)i, pResIid, &bb), "IDXGISwapChain::GetBuffer");
                _backBuffers[i] = bb;

                nuint rtvHandle = rtvBase + (nuint)i * _rtvStride;
                _rtvHandles[i] = rtvHandle;
                createRtv(_d3d12Device, bb, IntPtr.Zero, rtvHandle);

                IntPtr uploadRes = IntPtr.Zero;
                ThrowIfFailed(
                    createResource(_d3d12Device, &uploadHeapProps, 0, &uploadDesc, D3D12Interop.D3D12_RESOURCE_STATE_GENERIC_READ, IntPtr.Zero, pResIid, &uploadRes),
                    "ID3D12Device::CreateCommittedResource(UPLOAD)");
                _uploadResources[i] = uploadRes;

                // [8] ID3D12Resource::Map
                void** resVtbl = *(void***)uploadRes;
                var mapFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12Interop.D3D12_RANGE*, void**, int>)resVtbl[8];
                var readRange = new D3D12Interop.D3D12_RANGE { Begin = 0, End = 0 };
                void* mapped = null;
                ThrowIfFailed(mapFn(uploadRes, 0, &readRange, &mapped), "ID3D12Resource::Map(UPLOAD)");
                _uploadMappedPtrs[i] = (IntPtr)mapped;
                NativeMemory.Clear(mapped, (nuint)uploadTotalBytes);

                if (tightMatchesUpload)
                {
                    _cpuStagingBuffers[i] = (IntPtr)mapped;
                    _cpuBufferIsSeparate[i] = false;
                }
                else
                {
                    void* tightBuf = NativeMemory.AlignedAlloc(_bufferByteSize, 64);
                    NativeMemory.Clear(tightBuf, _bufferByteSize);
                    _cpuStagingBuffers[i] = (IntPtr)tightBuf;
                    _cpuBufferIsSeparate[i] = true;
                }
            }
        }
    }

    private void ReleaseBackBufferAndUploadResources()
    {
        if (_backBuffers == null) return;
        for (int i = 0; i < _bufferCount; i++)
        {
            if (_cpuBufferIsSeparate != null && _cpuStagingBuffers != null && _cpuBufferIsSeparate[i] && _cpuStagingBuffers[i] != IntPtr.Zero)
            {
                NativeMemory.AlignedFree((void*)_cpuStagingBuffers[i]);
            }
            if (_cpuStagingBuffers != null) _cpuStagingBuffers[i] = IntPtr.Zero;
            if (_cpuBufferIsSeparate != null) _cpuBufferIsSeparate[i] = false;

            if (_uploadResources != null && _uploadResources[i] != IntPtr.Zero)
            {
                if (_uploadMappedPtrs != null && _uploadMappedPtrs[i] != IntPtr.Zero)
                {
                    void** resVtbl = *(void***)_uploadResources[i];
                    var unmapFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12Interop.D3D12_RANGE*, void>)resVtbl[9];
                    unmapFn(_uploadResources[i], 0, null);
                    _uploadMappedPtrs[i] = IntPtr.Zero;
                }
                DxgiInterop.Release(_uploadResources[i]);
                _uploadResources[i] = IntPtr.Zero;
            }

            if (_backBuffers[i] != IntPtr.Zero)
            {
                DxgiInterop.Release(_backBuffers[i]);
                _backBuffers[i] = IntPtr.Zero;
            }
            if (_rtvHandles != null) _rtvHandles[i] = 0;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint GetCurrentBackBufferIndex()
    {
        void** scVtbl = *(void***)_swapChain;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)scVtbl[36];
        return fn(_swapChain);
    }

    private void WaitForFenceValue(ulong targetValue)
    {
        if (_fence == IntPtr.Zero || targetValue == 0) return;

        void** fenceVtbl = *(void***)_fence;
        var getCompleted = (delegate* unmanaged[Stdcall]<IntPtr, ulong>)fenceVtbl[8];
        if (getCompleted(_fence) < targetValue)
        {
            var setEvent = (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, int>)fenceVtbl[9];
            ThrowIfFailed(setEvent(_fence, targetValue, _fenceEvent), "ID3D12Fence::SetEventOnCompletion");
            Kernel32.WaitForSingleObject(_fenceEvent, Kernel32.INFINITE);
        }
    }

    private void WaitForGpuIdle()
    {
        if (_commandQueue == IntPtr.Zero || _fence == IntPtr.Zero) return;
        ulong signalVal = ++_nextFenceValue;
        void** qVtbl = *(void***)_commandQueue;
        var signalFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)qVtbl[14];
        if (signalFn(_commandQueue, _fence, signalVal) >= 0)
        {
            WaitForFenceValue(signalVal);
        }
    }

    private void WaitForSlotReady(uint bufferIndex)
    {
        if (_waitableObject != IntPtr.Zero)
        {
            Kernel32.WaitForSingleObject(_waitableObject, 1000);
        }
        WaitForFenceValue(_fenceValues[bufferIndex]);
    }

    public bool AcquireNativeTarget(out SwapchainNativeTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeTargetAcquired)
        {
            throw new InvalidOperationException("A native swapchain target is already acquired; call PresentNativeTarget before acquiring again.");
        }

        uint idx = GetCurrentBackBufferIndex();
        _currentBufferIndex = idx;
        WaitForSlotReady(idx);

        _nativeTargetAcquired = true;
        target = new SwapchainNativeTarget(
            Backend: SwapchainBackend.Direct3D12,
            ResourceHandle: _backBuffers[idx],
            ViewOrLayoutHandle: (IntPtr)_rtvHandles[idx],
            BackBufferIndex: idx,
            Width: _width,
            Height: _height,
            PixelFormat: _pixelFormat,
            ColorSpace: _colorSpace,
            WaitSemaphore: IntPtr.Zero,
            SignalSemaphore: IntPtr.Zero);
        return true;
    }

    public void PresentNativeTarget(bool vsync = true, ReadOnlySpan<RectI> dirtyRects = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_nativeTargetAcquired)
        {
            throw new InvalidOperationException("No native swapchain target is currently acquired.");
        }

        _nativeTargetAcquired = false;
        PresentInternal(_currentBufferIndex, vsync, dirtyRects);
    }

    public void Present(bool vsync = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeTargetAcquired)
        {
            PresentNativeTarget(vsync);
            return;
        }

        uint idx = _currentBufferIndex;
        WaitForSlotReady(idx);

        // If width*bpp was not a multiple of 256, copy tightly packed CPU staging rows into 256B-aligned UPLOAD buffer.
        if (_cpuBufferIsSeparate[idx])
        {
            uint tightRow = (uint)_width * _bytesPerPixel;
            byte* src = (byte*)_cpuStagingBuffers[idx];
            byte* dst = (byte*)_uploadMappedPtrs[idx];
            for (int y = 0; y < _height; y++)
            {
                Buffer.MemoryCopy(src + (nuint)y * tightRow, dst + (nuint)y * _uploadRowPitch, _uploadRowPitch, tightRow);
            }
        }

        // Reset allocator and command list to copy upload heap -> swapchain backbuffer
        IntPtr alloc = _cmdAllocators[idx];
        void** allocVtbl = *(void***)alloc;
        var resetAlloc = (delegate* unmanaged[Stdcall]<IntPtr, int>)allocVtbl[8];
        ThrowIfFailed(resetAlloc(alloc), "ID3D12CommandAllocator::Reset");

        void** listVtbl = *(void***)_cmdList;
        var resetList = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)listVtbl[10];
        ThrowIfFailed(resetList(_cmdList, alloc, IntPtr.Zero), "ID3D12GraphicsCommandList::Reset");

        IntPtr bb = _backBuffers[idx];
        var barrierToCopy = D3D12Interop.CreateTransitionBarrier(bb, D3D12Interop.D3D12_RESOURCE_STATE_PRESENT, D3D12Interop.D3D12_RESOURCE_STATE_COPY_DEST);
        var resourceBarrier = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12Interop.D3D12_RESOURCE_BARRIER*, void>)listVtbl[26];
        resourceBarrier(_cmdList, 1, &barrierToCopy);

        var dstLoc = new D3D12Interop.D3D12_TEXTURE_COPY_LOCATION
        {
            pResource = bb,
            Type = D3D12Interop.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
            SubresourceIndex = 0
        };
        var srcLoc = new D3D12Interop.D3D12_TEXTURE_COPY_LOCATION
        {
            pResource = _uploadResources[idx],
            Type = D3D12Interop.D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
            PlacedFootprint = new D3D12Interop.D3D12_PLACED_SUBRESOURCE_FOOTPRINT
            {
                Offset = 0,
                Footprint = new D3D12Interop.D3D12_SUBRESOURCE_FOOTPRINT
                {
                    Format = _dxgiFormat,
                    Width = (uint)_width,
                    Height = (uint)_height,
                    Depth = 1,
                    RowPitch = _uploadRowPitch
                }
            }
        };
        var copyTextureRegion = (delegate* unmanaged[Stdcall]<IntPtr, D3D12Interop.D3D12_TEXTURE_COPY_LOCATION*, uint, uint, uint, D3D12Interop.D3D12_TEXTURE_COPY_LOCATION*, D3D12Interop.D3D12_BOX*, void>)listVtbl[16];
        copyTextureRegion(_cmdList, &dstLoc, 0, 0, 0, &srcLoc, null);

        var barrierToPresent = D3D12Interop.CreateTransitionBarrier(bb, D3D12Interop.D3D12_RESOURCE_STATE_COPY_DEST, D3D12Interop.D3D12_RESOURCE_STATE_PRESENT);
        resourceBarrier(_cmdList, 1, &barrierToPresent);

        var closeList = (delegate* unmanaged[Stdcall]<IntPtr, int>)listVtbl[9];
        ThrowIfFailed(closeList(_cmdList), "ID3D12GraphicsCommandList::Close");

        void** qVtbl = *(void***)_commandQueue;
        var execLists = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)qVtbl[10];
        IntPtr cmdListLocal = _cmdList;
        execLists(_commandQueue, 1, &cmdListLocal);

        PresentInternal(idx, vsync, default);
    }

    private void PresentInternal(uint slotIdx, bool vsync, ReadOnlySpan<RectI> dirtyRects)
    {
        uint syncInterval = vsync ? 1u : 0u;
        uint flags = (!vsync && _tearingSupported && !_useDirectComposition)
            ? DxgiInterop.DXGI_PRESENT_ALLOW_TEARING
            : 0u;

        void** scVtbl = *(void***)_swapChain;
        int hrPresent;
        if (_hasPresentedSinceResize && _swapEffect == DxgiInterop.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL && !dirtyRects.IsEmpty && flags == 0 && dirtyRects.Length <= 64)
        {
            DxgiInterop.RECT* pRects = stackalloc DxgiInterop.RECT[dirtyRects.Length];
            for (int i = 0; i < dirtyRects.Length; i++)
            {
                RectI r = dirtyRects[i];
                int left = Math.Clamp(r.X, 0, _width);
                int top = Math.Clamp(r.Y, 0, _height);
                int right = Math.Clamp(r.X + r.Width, left, _width);
                int bottom = Math.Clamp(r.Y + r.Height, top, _height);
                pRects[i] = new DxgiInterop.RECT { left = left, top = top, right = right, bottom = bottom };
            }
            var presentParams = new DxgiInterop.DXGI_PRESENT_PARAMETERS
            {
                DirtyRectsCount = (uint)dirtyRects.Length,
                pDirtyRects = pRects,
                pScrollRect = null,
                pScrollOffset = null
            };
            // [22] IDXGISwapChain1::Present1
            var present1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, DxgiInterop.DXGI_PRESENT_PARAMETERS*, int>)scVtbl[22];
            hrPresent = present1(_swapChain, syncInterval, flags, &presentParams);
        }
        else
        {
            // [8] IDXGISwapChain::Present
            var present = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)scVtbl[8];
            hrPresent = present(_swapChain, syncInterval, flags);
        }

        ThrowIfFailed(hrPresent, "IDXGISwapChain::Present");
        _hasPresentedSinceResize = true;

        if (_useDirectComposition && _dcompDevice != IntPtr.Zero)
        {
            DCompInterop.Commit(_dcompDevice);
        }

        // Signal GPU fence for this slot
        ulong fenceVal = ++_nextFenceValue;
        void** qVtbl = *(void***)_commandQueue;
        var signalFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)qVtbl[14];
        ThrowIfFailed(signalFn(_commandQueue, _fence, fenceVal), "ID3D12CommandQueue::Signal");
        _fenceValues[slotIdx] = fenceVal;

        _currentBufferIndex = GetCurrentBackBufferIndex();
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

        WaitForGpuIdle();
        _nativeTargetAcquired = false;
        _hasPresentedSinceResize = false;
        ReleaseBackBufferAndUploadResources();

        uint flags = 0;
        if (_description.LowLatencyWaitable)
        {
            flags |= DxgiInterop.DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
        }
        if (!_useDirectComposition && _tearingSupported)
        {
            flags |= DxgiInterop.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;
        }

        void** scVtbl = *(void***)_swapChain;
        // [13] IDXGISwapChain::ResizeBuffers
        var resizeBuffers = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, int, uint, int>)scVtbl[13];
        ThrowIfFailed(resizeBuffers(_swapChain, (uint)_bufferCount, (uint)width, (uint)height, _dxgiFormat, flags), "IDXGISwapChain::ResizeBuffers");

        _width = width;
        _height = height;
        AcquireBackBufferAndUploadResources();
        _currentBufferIndex = GetCurrentBackBufferIndex();

        if (_useDirectComposition && _dcompDevice != IntPtr.Zero)
        {
            DCompInterop.Commit(_dcompDevice);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ThrowIfFailed(int hr, string callSite)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException($"{callSite} failed with HRESULT 0x{hr:X8}.");
        }
    }

    ~D3D12Swapchain() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            WaitForGpuIdle();
        }
        catch
        {
            // Device may already be torn down on shutdown
        }

        ReleaseBackBufferAndUploadResources();

        if (_dcompVisual != IntPtr.Zero) { DxgiInterop.Release(_dcompVisual); _dcompVisual = IntPtr.Zero; }
        if (_dcompTarget != IntPtr.Zero) { DxgiInterop.Release(_dcompTarget); _dcompTarget = IntPtr.Zero; }
        if (_dcompDevice != IntPtr.Zero) { DxgiInterop.Release(_dcompDevice); _dcompDevice = IntPtr.Zero; }

        if (_waitableObject != IntPtr.Zero)
        {
            Kernel32.CloseHandle(_waitableObject);
            _waitableObject = IntPtr.Zero;
        }

        if (_swapChain != IntPtr.Zero) { DxgiInterop.Release(_swapChain); _swapChain = IntPtr.Zero; }
        if (_fenceEvent != IntPtr.Zero) { Kernel32.CloseHandle(_fenceEvent); _fenceEvent = IntPtr.Zero; }
        if (_fence != IntPtr.Zero) { DxgiInterop.Release(_fence); _fence = IntPtr.Zero; }
        if (_cmdList != IntPtr.Zero) { DxgiInterop.Release(_cmdList); _cmdList = IntPtr.Zero; }

        if (_cmdAllocators != null)
        {
            for (int i = 0; i < _cmdAllocators.Length; i++)
            {
                if (_cmdAllocators[i] != IntPtr.Zero)
                {
                    DxgiInterop.Release(_cmdAllocators[i]);
                    _cmdAllocators[i] = IntPtr.Zero;
                }
            }
        }

        if (_rtvHeap != IntPtr.Zero) { DxgiInterop.Release(_rtvHeap); _rtvHeap = IntPtr.Zero; }
        if (_commandQueue != IntPtr.Zero) { DxgiInterop.Release(_commandQueue); _commandQueue = IntPtr.Zero; }
        if (_d3d12Device != IntPtr.Zero) { DxgiInterop.Release(_d3d12Device); _d3d12Device = IntPtr.Zero; }
        if (_dxgiAdapter != IntPtr.Zero) { DxgiInterop.Release(_dxgiAdapter); _dxgiAdapter = IntPtr.Zero; }
        if (_dxgiFactory != IntPtr.Zero) { DxgiInterop.Release(_dxgiFactory); _dxgiFactory = IntPtr.Zero; }

        GC.SuppressFinalize(this);
    }
}
