namespace Glacier.Desktop.Automation.Windows;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Pure .NET 10 Native AOT Windows screen capturer using zero-reflection COM vtable function pointers
/// for <c>DXGI 1.2 Desktop Duplication</c> (<c>IDXGIOutputDuplication</c>) with automatic clean fallback
/// to GDI <c>BitBlt</c>/<c>GetDIBits</c> when DXGI is unavailable, locked, timed out, or headless.
/// </summary>
public sealed unsafe partial class Win32ScreenCapturer : IScreenCapturer
{
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint D3D11_USAGE_STAGING = 3;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;
    private const uint D3D11_MAP_READ = 1;
    private const uint D3D_DRIVER_TYPE_UNKNOWN = 0;
    private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
    private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
    private const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint CAPTUREBLT = 0x40000000;
    private const uint DIB_RGB_COLORS = 0;
    private const uint BI_RGB = 0;

    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IID_IDXGIOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private nint _device;
    private nint _context;
    private nint _duplication;
    private nint _staging;
    private int _width;
    private int _height;
    private int _stagingFormat = DXGI_FORMAT_B8G8R8A8_UNORM;
    private bool _dxgiReady;
    private bool _preferDxgi;
    private bool _disposed;
    private string _backendName = "Uninitialized";
    private byte[]? _lastDxgiFrame;

    public string BackendName => _backendName;
    public int Width => _width;
    public int Height => _height;
    public bool IsUsingDxgi => _dxgiReady;

    public Win32ScreenCapturer(bool preferDxgi = true)
    {
        _preferDxgi = preferDxgi;
        if (!OperatingSystem.IsWindows())
        {
            _backendName = "Win32-Unavailable";
            return;
        }

        _width = Math.Max(0, GetSystemMetrics(SM_CXSCREEN));
        _height = Math.Max(0, GetSystemMetrics(SM_CYSCREEN));

        if (_preferDxgi && TryInitDxgi())
        {
            _backendName = "Win32-DXGI-Duplication";
        }
        else
        {
            _backendName = "Win32-GDI-BitBlt";
        }
    }

    public bool CaptureBgra32(Span<byte> destination, out int width, out int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        width = 0;
        height = 0;

        if (!OperatingSystem.IsWindows())
            return false;

        if (_dxgiReady)
        {
            DxgiResult res = TryCaptureDxgi(destination, out width, out height);
            if (res == DxgiResult.Captured)
            {
                _backendName = "Win32-DXGI-Duplication";
                return true;
            }
            if (res == DxgiResult.Timeout && _lastDxgiFrame is not null && _width > 0 && _height > 0)
            {
                int needed = checked(_width * _height * 4);
                if (destination.Length >= needed && _lastDxgiFrame.Length >= needed)
                {
                    _lastDxgiFrame.AsSpan(0, needed).CopyTo(destination);
                    width = _width;
                    height = _height;
                    _backendName = "Win32-DXGI-Duplication";
                    return true;
                }
            }
            if (res == DxgiResult.AccessLost)
            {
                ReleaseDxgi();
                if (_preferDxgi)
                    TryInitDxgi();
            }
        }

        // Seamless fallback to GDI BitBlt / GetDIBits (handles static desktop, RDP, UAC, headless, or Session 0).
        if (TryCaptureGdi(destination, out width, out height))
        {
            _backendName = _dxgiReady ? "Win32-GDI-BitBlt(Fallback)" : "Win32-GDI-BitBlt";
            return true;
        }

        return false;
    }

    private enum DxgiResult : byte
    {
        Captured = 0,
        Timeout = 1,
        AccessLost = 2,
        Failed = 3,
    }

    private bool TryInitDxgi()
    {
        ReleaseDxgi();
        nint factory = 0;
        nint adapter = 0;
        nint output = 0;
        nint output1 = 0;

        try
        {
            Guid facGuid = IID_IDXGIFactory1;
            if (CreateDXGIFactory1(&facGuid, &factory) < 0 || factory == 0)
                return false;

            // IDXGIFactory1::EnumAdapters1 (slot 12)
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)GetVtbl(factory, 12);
            if (enumAdapters1(factory, 0, &adapter) < 0 || adapter == 0)
                return false;

            int* featureLevels = stackalloc int[] { 0xB100, 0xB000, 0xA100, 0xA000 };
            int chosen = 0;
            nint device = 0;
            nint context = 0;

            if (D3D11CreateDevice(
                    adapter,
                    D3D_DRIVER_TYPE_UNKNOWN,
                    0,
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    featureLevels,
                    4,
                    D3D11_SDK_VERSION,
                    &device,
                    &chosen,
                    &context) < 0 || device == 0 || context == 0)
            {
                if (context != 0) ReleaseCom(context);
                if (device != 0) ReleaseCom(device);
                return false;
            }

            _device = device;
            _context = context;

            // IDXGIAdapter1::EnumOutputs (slot 7)
            var enumOutputs = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)GetVtbl(adapter, 7);
            if (enumOutputs(adapter, 0, &output) < 0 || output == 0)
            {
                ReleaseDxgi();
                return false;
            }

            // IUnknown::QueryInterface (slot 0) -> IDXGIOutput1
            Guid out1Guid = IID_IDXGIOutput1;
            var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)GetVtbl(output, 0);
            if (qi(output, &out1Guid, &output1) < 0 || output1 == 0)
            {
                ReleaseDxgi();
                return false;
            }

            // IDXGIOutput1::DuplicateOutput (slot 22)
            nint duplication = 0;
            var dupOut = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtbl(output1, 22);
            if (dupOut(output1, _device, &duplication) < 0 || duplication == 0)
            {
                ReleaseDxgi();
                return false;
            }
            _duplication = duplication;

            // IDXGIOutputDuplication::GetDesc (slot 7)
            DXGI_OUTDUPL_DESC desc;
            var getDesc = (delegate* unmanaged[Stdcall]<nint, DXGI_OUTDUPL_DESC*, void>)GetVtbl(_duplication, 7);
            getDesc(_duplication, &desc);

            if (desc.ModeDesc.Width == 0 || desc.ModeDesc.Height == 0)
            {
                ReleaseDxgi();
                return false;
            }

            _width = (int)desc.ModeDesc.Width;
            _height = (int)desc.ModeDesc.Height;
            _stagingFormat = desc.ModeDesc.Format != 0 ? desc.ModeDesc.Format : DXGI_FORMAT_B8G8R8A8_UNORM;

            if (!CreateStagingTexture(_width, _height, _stagingFormat))
            {
                ReleaseDxgi();
                return false;
            }

            _dxgiReady = true;
            return true;
        }
        catch
        {
            ReleaseDxgi();
            return false;
        }
        finally
        {
            if (output1 != 0) ReleaseCom(output1);
            if (output != 0) ReleaseCom(output);
            if (adapter != 0) ReleaseCom(adapter);
            if (factory != 0) ReleaseCom(factory);
        }
    }

    private DxgiResult TryCaptureDxgi(Span<byte> destination, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (_duplication == 0 || _staging == 0 || _context == 0)
            return DxgiResult.Failed;

        DXGI_OUTDUPL_FRAME_INFO frameInfo;
        nint desktopRes = 0;

        // IDXGIOutputDuplication::AcquireNextFrame (slot 8)
        var acquire = (delegate* unmanaged[Stdcall]<nint, uint, DXGI_OUTDUPL_FRAME_INFO*, nint*, int>)GetVtbl(_duplication, 8);
        int hr = acquire(_duplication, 16, &frameInfo, &desktopRes);
        if (hr == DXGI_ERROR_WAIT_TIMEOUT)
            return DxgiResult.Timeout;
        if (hr == DXGI_ERROR_ACCESS_LOST)
            return DxgiResult.AccessLost;
        if (hr < 0 || desktopRes == 0)
            return DxgiResult.Failed;

        nint tex = 0;
        try
        {
            // DXGI may return S_OK with AccumulatedFrames == 0 (cursor/metadata only or initial frame before first present).
            if (frameInfo.AccumulatedFrames == 0)
                return DxgiResult.Timeout;

            Guid texGuid = IID_ID3D11Texture2D;
            var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)GetVtbl(desktopRes, 0);
            if (qi(desktopRes, &texGuid, &tex) < 0 || tex == 0)
                return DxgiResult.Failed;

            // ID3D11Texture2D::GetDesc (slot 10)
            D3D11_TEXTURE2D_DESC srcDesc;
            var getTexDesc = (delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, void>)GetVtbl(tex, 10);
            getTexDesc(tex, &srcDesc);

            if ((int)srcDesc.Width != _width || (int)srcDesc.Height != _height || srcDesc.Format != _stagingFormat)
            {
                _width = (int)srcDesc.Width;
                _height = (int)srcDesc.Height;
                _stagingFormat = srcDesc.Format;
                if (!CreateStagingTexture(_width, _height, _stagingFormat))
                    return DxgiResult.Failed;
            }

            int rowBytes = checked(_width * 4);
            int totalBytes = checked(rowBytes * _height);
            if (destination.Length < totalBytes)
                return DxgiResult.Failed;

            // ID3D11DeviceContext::CopyResource (slot 47)
            var copyResource = (delegate* unmanaged[Stdcall]<nint, nint, nint, void>)GetVtbl(_context, 47);
            copyResource(_context, _staging, tex);

            // ID3D11DeviceContext::Map (slot 14)
            D3D11_MAPPED_SUBRESOURCE mapped;
            var map = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)GetVtbl(_context, 14);
            if (map(_context, _staging, 0, D3D11_MAP_READ, 0, &mapped) < 0 || mapped.pData == null)
                return DxgiResult.Failed;

            try
            {
                CopyStrided((byte*)mapped.pData, (int)mapped.RowPitch, destination, rowBytes, _height);
                width = _width;
                height = _height;

                if (_lastDxgiFrame is null || _lastDxgiFrame.Length < totalBytes)
                    _lastDxgiFrame = new byte[totalBytes];
                destination.Slice(0, totalBytes).CopyTo(_lastDxgiFrame);
                return DxgiResult.Captured;
            }
            finally
            {
                // ID3D11DeviceContext::Unmap (slot 15)
                var unmap = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)GetVtbl(_context, 15);
                unmap(_context, _staging, 0);
            }
        }
        finally
        {
            if (tex != 0) ReleaseCom(tex);
            ReleaseCom(desktopRes);
            // IDXGIOutputDuplication::ReleaseFrame (slot 14)
            var releaseFrame = (delegate* unmanaged[Stdcall]<nint, int>)GetVtbl(_duplication, 14);
            releaseFrame(_duplication);
        }
    }

    private bool CreateStagingTexture(int width, int height, int format)
    {
        if (_staging != 0)
        {
            ReleaseCom(_staging);
            _staging = 0;
        }

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = D3D11_USAGE_STAGING,
            BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_READ,
            MiscFlags = 0,
        };

        nint staging = 0;
        // ID3D11Device::CreateTexture2D (slot 5)
        var createTex = (delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, nint, nint*, int>)GetVtbl(_device, 5);
        if (createTex(_device, &desc, 0, &staging) < 0 || staging == 0)
            return false;

        _staging = staging;
        return true;
    }

    private bool TryCaptureGdi(Span<byte> destination, out int width, out int height)
    {
        width = GetSystemMetrics(SM_CXSCREEN);
        height = GetSystemMetrics(SM_CYSCREEN);
        if (width <= 0 || height <= 0)
            return false;

        _width = width;
        _height = height;
        int totalBytes = checked(width * height * 4);
        if (destination.Length < totalBytes)
            return false;

        nint screenDc = GetDC(0);
        if (screenDc == 0)
            return false;

        nint memDc = 0;
        nint bmp = 0;
        nint oldBmp = 0;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == 0)
                return false;

            bmp = CreateCompatibleBitmap(screenDc, width, height);
            if (bmp == 0)
                return false;

            oldBmp = SelectObject(memDc, bmp);
            if (BitBlt(memDc, 0, 0, width, height, screenDc, 0, 0, SRCCOPY | CAPTUREBLT) == 0)
            {
                // Retry without CAPTUREBLT if session blocks layered blit.
                if (BitBlt(memDc, 0, 0, width, height, screenDc, 0, 0, SRCCOPY) == 0)
                    return false;
            }

            var bi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER),
                    biWidth = width,
                    biHeight = -height, // top-down BGRA32
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                }
            };

            fixed (byte* dst = destination)
            {
                int lines = GetDIBits(memDc, bmp, 0, (uint)height, dst, &bi, DIB_RGB_COLORS);
                return lines == height;
            }
        }
        finally
        {
            if (oldBmp != 0 && memDc != 0) SelectObject(memDc, oldBmp);
            if (bmp != 0) DeleteObject(bmp);
            if (memDc != 0) DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    private static void CopyStrided(byte* src, int srcPitch, Span<byte> dst, int rowBytes, int height)
    {
        fixed (byte* pDst = dst)
        {
            if (srcPitch == rowBytes)
            {
                Buffer.MemoryCopy(src, pDst, dst.Length, (long)rowBytes * height);
            }
            else
            {
                for (int y = 0; y < height; y++)
                    Buffer.MemoryCopy(src + (long)y * srcPitch, pDst + (long)y * rowBytes, rowBytes, rowBytes);
            }
        }
    }

    private static nint GetVtbl(nint comObj, int slot) => ((nint*)*(nint*)comObj)[slot];

    private static void ReleaseCom(nint comObj)
    {
        if (comObj == 0) return;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)GetVtbl(comObj, 2);
        release(comObj);
    }

    private void ReleaseDxgi()
    {
        _dxgiReady = false;
        if (_staging != 0) { ReleaseCom(_staging); _staging = 0; }
        if (_duplication != 0) { ReleaseCom(_duplication); _duplication = 0; }
        if (_context != 0) { ReleaseCom(_context); _context = 0; }
        if (_device != 0) { ReleaseCom(_device); _device = 0; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseDxgi();
        _lastDxgiFrame = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_MODE_DESC
    {
        public uint Width;
        public uint Height;
        public DXGI_RATIONAL RefreshRate;
        public int Format;
        public int ScanlineOrdering;
        public int Scaling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_DESC
    {
        public DXGI_MODE_DESC ModeDesc;
        public int Rotation;
        public int DesktopImageInSystemMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_POINTER_POSITION { public POINT Position; public int Visible; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_FRAME_INFO
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced;
        public int ProtectedContentMaskedOut;
        public DXGI_OUTDUPL_POINTER_POSITION PointerPosition;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public int Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public void* pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(Guid* riid, nint* ppFactory);

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint pAdapter,
        uint driverType,
        nint software,
        uint flags,
        int* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        nint* ppDevice,
        int* pFeatureLevel,
        nint* ppImmediateContext);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, void* lpvBits, BITMAPINFO* lpbmi, uint usage);
}
