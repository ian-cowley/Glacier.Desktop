namespace Glacier.Desktop.Windowing.Platform.Win32;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class Dwmapi
{
    private const string DllName = "dwmapi.dll";

    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    [LibraryImport(DllName)]
    public static partial int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, void* pvAttribute, uint cbAttribute);

    [LibraryImport(DllName)]
    public static partial int DwmFlush();
}

internal static unsafe partial class Kernel32
{
    private const string DllName = "kernel32.dll";

    [LibraryImport(DllName, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr GetModuleHandleW(string? lpModuleName);

    [LibraryImport(DllName)]
    public static partial uint GetCurrentThreadId();

    [LibraryImport(DllName, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr CreateEventW(
        IntPtr lpEventAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bManualReset,
        [MarshalAs(UnmanagedType.Bool)] bool bInitialState,
        string? lpName);

    [LibraryImport(DllName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetEvent(IntPtr hEvent);

    [LibraryImport(DllName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(IntPtr hObject);

    public const uint INFINITE = 0xFFFFFFFF;
    public const uint WAIT_OBJECT_0 = 0x00000000;

    [LibraryImport(DllName, SetLastError = true)]
    public static partial uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [LibraryImport(DllName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryPerformanceCounter(out long lpPerformanceCount);

    [LibraryImport(DllName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryPerformanceFrequency(out long lpFrequency);

    [LibraryImport(DllName, SetLastError = true)]
    public static partial IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport(DllName, SetLastError = true)]
    public static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport(DllName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(IntPtr hMem);

    [LibraryImport(DllName, SetLastError = true)]
    public static partial IntPtr GlobalFree(IntPtr hMem);
}

internal static unsafe partial class Gdi32
{
    private const string DllName = "gdi32.dll";

    public const uint BI_RGB = 0;
    public const uint DIB_RGB_COLORS = 0;
    public const uint SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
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
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [LibraryImport(DllName)]
    public static partial int StretchDIBits(
        IntPtr hdc,
        int xDest,
        int yDest,
        int DestWidth,
        int DestHeight,
        int xSrc,
        int ySrc,
        int SrcWidth,
        int SrcHeight,
        void* lpBits,
        BITMAPINFO* lpbmi,
        uint iUsage,
        uint rop);

    [LibraryImport(DllName)]
    public static partial int SetDIBitsToDevice(
        IntPtr hdc,
        int xDest,
        int yDest,
        uint w,
        uint h,
        int xSrc,
        int ySrc,
        uint uStartScan,
        uint cScanLines,
        void* lpvBits,
        BITMAPINFO* lpbmi,
        uint fuColorUse);

    /// <summary>
    /// Blits an unmanaged RGBA8888 pixel buffer to the specified Win32 HWND client area,
    /// converting RGBA to top-down BGRA32 into the provided scratch buffer via SIMD.
    /// </summary>
    public static void PresentRgbaToHwnd(IntPtr hwnd, void* rgbaSource, void* bgraScratch, int width, int height)
    {
        if (hwnd == IntPtr.Zero || rgbaSource == null || bgraScratch == null || width <= 0 || height <= 0)
        {
            return;
        }

        if (!User32.IsWindow(hwnd))
        {
            return;
        }

        int byteCount = checked(width * height * 4);
        Win32Window.ConvertRgbaToBgra(
            new ReadOnlySpan<byte>(rgbaSource, byteCount),
            new Span<byte>(bgraScratch, byteCount));

        IntPtr hdc = User32.GetDC(hwnd);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int destWidth = width;
            int destHeight = height;
            if (User32.GetClientRect(hwnd, out User32.RECT clientRect) && clientRect.Width > 0 && clientRect.Height > 0)
            {
                destWidth = clientRect.Width;
                destHeight = clientRect.Height;
            }

            BITMAPINFO bmi = default;
            bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // Negative height = top-down DIB
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = BI_RGB;

            StretchDIBits(
                hdc,
                0, 0, destWidth, destHeight,
                0, 0, width, height,
                bgraScratch,
                &bmi,
                DIB_RGB_COLORS,
                SRCCOPY);
        }
        finally
        {
            User32.ReleaseDC(hwnd, hdc);
        }
    }
}
