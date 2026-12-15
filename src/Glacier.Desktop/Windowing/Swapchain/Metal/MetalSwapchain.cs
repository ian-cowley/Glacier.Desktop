namespace Glacier.Desktop.Windowing.Swapchain.Metal;

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Glacier.Desktop.Windowing.Platform.Mac;
using Glacier.Desktop.Windowing.Platform.Win32;

/// <summary>
/// Apple Metal presentation swapchain acquiring <c>MTLDevice</c> + <c>MTLCommandQueue</c>,
/// configuring <c>CAMetalLayer</c>, acquiring real <c>CAMetalDrawable</c> targets,
/// and committing <c>MTLCommandBuffer</c> presentation. Hardware-gated to macOS and iOS.
/// </summary>
public sealed unsafe partial class MetalSwapchain : IGpuSwapchain
{
    public const int MTLPixelFormatBGRA8Unorm = 80;
    public const int MTLPixelFormatRGBA16Float = 115;

    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";

    [LibraryImport(MetalFramework)]
    private static partial IntPtr MTLCreateSystemDefaultDevice();

    private readonly SwapchainDescription _description;
    private readonly IntPtr _metalLayer;
    private IntPtr _mtlDevice;
    private IntPtr _commandQueue;
    private int _width;
    private int _height;
    private int _currentDrawableIndex;
    private readonly IntPtr[] _stagingBuffers;
    private IntPtr _bgraScratch;
    private nuint _bufferByteSize;
    private readonly int _pixelFormatCode;
    private readonly SwapchainPixelFormat _pixelFormat;
    private readonly SwapchainColorSpace _colorSpace;
    private IntPtr _acquiredDrawable;
    private IntPtr _acquiredTexture;
    private bool _nativeTargetAcquired;
    private bool _disposed;
    private ulong _presentCount;

    public static bool IsSupported => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    public int Width => _width;
    public int Height => _height;
    public int BufferCount => _stagingBuffers.Length;
    public nuint BufferByteSize => _bufferByteSize;
    public int PixelFormatCode => _pixelFormatCode;
    public IntPtr DeviceHandle => _mtlDevice;
    public ulong PresentCount => _presentCount;

    public SwapchainBackend BackendKind => SwapchainBackend.Metal;
    public SwapchainColorSpace ColorSpace => _colorSpace;
    public SwapchainPixelFormat PixelFormat => _pixelFormat;
    public float DpiScale => _description.DpiScale;
    public IntPtr NativeDevice => _mtlDevice;
    public IntPtr NativePhysicalDevice => IntPtr.Zero;
    public IntPtr NativeQueue => _commandQueue;
    public bool IsNativeTargetAcquired => _nativeTargetAcquired;

    public IntPtr CurrentBackBuffer
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _stagingBuffers[_currentDrawableIndex];
        }
    }

    public MetalSwapchain(IntPtr metalLayer, SwapchainDescription desc)
    {
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("MetalSwapchain is only supported on macOS and iOS.");
        }
        if (metalLayer == IntPtr.Zero)
        {
            throw new ArgumentException("Invalid CAMetalLayer handle.", nameof(metalLayer));
        }
        if (desc.Width <= 0 || desc.Height <= 0)
        {
            throw new ArgumentException("Swapchain dimensions must be positive non-zero.", nameof(desc));
        }

        _mtlDevice = MTLCreateSystemDefaultDevice();
        if (_mtlDevice == IntPtr.Zero)
        {
            throw new InvalidOperationException("No Apple Metal GPU device is available on this host.");
        }

        IntPtr newQueueSel = LibObjC.sel_registerName("newCommandQueue");
        _commandQueue = LibObjC.objc_msgSend(_mtlDevice, newQueueSel);
        if (_commandQueue == IntPtr.Zero)
        {
            IntPtr releaseSel = LibObjC.sel_registerName("release");
            LibObjC.objc_msgSend(_mtlDevice, releaseSel);
            _mtlDevice = IntPtr.Zero;
            throw new InvalidOperationException("Failed to create MTLCommandQueue from system MTLDevice.");
        }

        _metalLayer = metalLayer;
        _description = desc;
        _width = desc.Width;
        _height = desc.Height;
        if (desc.EnableHdr)
        {
            _pixelFormatCode = MTLPixelFormatRGBA16Float;
            _pixelFormat = SwapchainPixelFormat.Rgba16Float;
            _colorSpace = SwapchainColorSpace.ScRgbFp16;
        }
        else
        {
            _pixelFormatCode = MTLPixelFormatBGRA8Unorm;
            _pixelFormat = SwapchainPixelFormat.Bgra8Unorm;
            _colorSpace = SwapchainColorSpace.Srgb8;
        }

        ConfigureMetalLayer();

        int bufferCount = Math.Max(2, desc.BufferCount);
        _stagingBuffers = new IntPtr[bufferCount];
        AllocateStagingBuffers(_width, _height);
    }

    private void ConfigureMetalLayer()
    {
        LibObjC.objc_msgSend(_metalLayer, LibObjC.sel_registerName("setDevice:"), _mtlDevice);
        LibObjC.objc_msgSend(_metalLayer, LibObjC.sel_registerName("setPixelFormat:"), (nuint)_pixelFormatCode);
        LibObjC.objc_msgSend_CGSize(_metalLayer, LibObjC.sel_registerName("setDrawableSize:"), new LibObjC.CGSize { Width = _width, Height = _height });
        LibObjC.objc_msgSend(_metalLayer, LibObjC.sel_registerName("setFramebufferOnly:"), (byte)0);
    }

    private void AllocateStagingBuffers(int width, int height)
    {
        nuint bytesPerPixel = _pixelFormatCode == MTLPixelFormatRGBA16Float ? 8u : 4u;
        nuint byteSize = checked((nuint)width * (nuint)height * bytesPerPixel);
        _bufferByteSize = byteSize;

        for (int i = 0; i < _stagingBuffers.Length; i++)
        {
            if (_stagingBuffers[i] != IntPtr.Zero)
            {
                NativeMemory.AlignedFree((void*)_stagingBuffers[i]);
            }
            void* ptr = NativeMemory.AlignedAlloc(byteSize, 64);
            NativeMemory.Clear(ptr, byteSize);
            _stagingBuffers[i] = (IntPtr)ptr;
        }

        if (_bgraScratch != IntPtr.Zero)
        {
            NativeMemory.AlignedFree((void*)_bgraScratch);
            _bgraScratch = IntPtr.Zero;
        }
        if (_pixelFormatCode == MTLPixelFormatBGRA8Unorm)
        {
            _bgraScratch = (IntPtr)NativeMemory.AlignedAlloc(byteSize, 64);
        }
    }

    public bool AcquireNativeTarget(out SwapchainNativeTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeTargetAcquired)
        {
            throw new InvalidOperationException("A Metal drawable is already acquired for this frame.");
        }

        _acquiredDrawable = LibObjC.objc_msgSend(_metalLayer, LibObjC.sel_registerName("nextDrawable"));
        if (_acquiredDrawable == IntPtr.Zero)
        {
            target = default;
            return false;
        }

        _acquiredTexture = LibObjC.objc_msgSend(_acquiredDrawable, LibObjC.sel_registerName("texture"));
        _nativeTargetAcquired = true;
        target = new SwapchainNativeTarget(
            Backend: SwapchainBackend.Metal,
            ResourceHandle: _acquiredTexture,
            ViewOrLayoutHandle: _acquiredDrawable,
            BackBufferIndex: (uint)_currentDrawableIndex,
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
        if (!_nativeTargetAcquired || _acquiredDrawable == IntPtr.Zero)
        {
            throw new InvalidOperationException("No Metal drawable is currently acquired.");
        }

        if (OperatingSystem.IsMacOS())
        {
            LibObjC.objc_msgSend(_metalLayer, LibObjC.sel_registerName("setDisplaySyncEnabled:"), (byte)(vsync ? 1 : 0));
        }

        IntPtr cmdBuf = LibObjC.objc_msgSend(_commandQueue, LibObjC.sel_registerName("commandBuffer"));
        if (cmdBuf != IntPtr.Zero)
        {
            LibObjC.objc_msgSend(cmdBuf, LibObjC.sel_registerName("presentDrawable:"), _acquiredDrawable);
            LibObjC.objc_msgSend(cmdBuf, LibObjC.sel_registerName("commit"));
        }

        _acquiredDrawable = IntPtr.Zero;
        _acquiredTexture = IntPtr.Zero;
        _nativeTargetAcquired = false;
        _currentDrawableIndex = (_currentDrawableIndex + 1) % _stagingBuffers.Length;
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

        if (!AcquireNativeTarget(out SwapchainNativeTarget target))
        {
            return;
        }

        IntPtr uploadSrc = _stagingBuffers[_currentDrawableIndex];
        nuint bpp = _pixelFormatCode == MTLPixelFormatRGBA16Float ? 8u : 4u;
        if (_pixelFormatCode == MTLPixelFormatBGRA8Unorm && _bgraScratch != IntPtr.Zero)
        {
            Win32Window.ConvertRgbaToBgra(
                new ReadOnlySpan<byte>((void*)uploadSrc, (int)_bufferByteSize),
                new Span<byte>((void*)_bgraScratch, (int)_bufferByteSize));
            uploadSrc = _bgraScratch;
        }

        var region = new LibObjC.MTLRegion
        {
            Origin = new LibObjC.MTLOrigin { X = 0, Y = 0, Z = 0 },
            Size = new LibObjC.MTLSize { Width = (nuint)_width, Height = (nuint)_height, Depth = 1 }
        };
        LibObjC.objc_msgSend_ReplaceRegion(
            target.ResourceHandle,
            LibObjC.sel_registerName("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"),
            region,
            0,
            uploadSrc,
            (nuint)_width * bpp);

        PresentNativeTarget(vsync);
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Dimensions must be positive.");
        }

        _nativeTargetAcquired = false;
        _acquiredDrawable = IntPtr.Zero;
        _acquiredTexture = IntPtr.Zero;
        _width = width;
        _height = height;
        AllocateStagingBuffers(width, height);

        LibObjC.objc_msgSend_CGSize(_metalLayer, LibObjC.sel_registerName("setDrawableSize:"), new LibObjC.CGSize { Width = width, Height = height });
        _currentDrawableIndex = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        for (int i = 0; i < _stagingBuffers.Length; i++)
        {
            if (_stagingBuffers[i] != IntPtr.Zero)
            {
                NativeMemory.AlignedFree((void*)_stagingBuffers[i]);
                _stagingBuffers[i] = IntPtr.Zero;
            }
        }

        if (_bgraScratch != IntPtr.Zero)
        {
            NativeMemory.AlignedFree((void*)_bgraScratch);
            _bgraScratch = IntPtr.Zero;
        }

        IntPtr releaseSel = LibObjC.sel_registerName("release");
        if (_commandQueue != IntPtr.Zero)
        {
            LibObjC.objc_msgSend(_commandQueue, releaseSel);
            _commandQueue = IntPtr.Zero;
        }
        if (_mtlDevice != IntPtr.Zero)
        {
            LibObjC.objc_msgSend(_mtlDevice, releaseSel);
            _mtlDevice = IntPtr.Zero;
        }

        GC.SuppressFinalize(this);
    }
}
