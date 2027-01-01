namespace Glacier.Desktop.Automation.MacOs;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Pure .NET 10 Native AOT macOS screen capturer using zero-reflection <c>CoreGraphics</c>
/// (<c>CGDisplayCreateImage</c>) and <c>CoreFoundation</c> bindings.
/// Returns <c>false</c> cleanly on non-macOS hosts or when Screen Recording permission is denied.
/// </summary>
public sealed unsafe partial class MacOsScreenCapturer : IScreenCapturer
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private int _width;
    private int _height;
    private bool _disposed;

    public string BackendName => OperatingSystem.IsMacOS() ? "CoreGraphics-CGDisplay" : "CoreGraphics-Unavailable";
    public int Width => _width;
    public int Height => _height;

    public MacOsScreenCapturer()
    {
        if (OperatingSystem.IsMacOS())
        {
            uint displayId = CGMainDisplayID();
            _width = (int)CGDisplayPixelsWide(displayId);
            _height = (int)CGDisplayPixelsHigh(displayId);
        }
    }

    public bool CaptureBgra32(Span<byte> destination, out int width, out int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        width = 0;
        height = 0;
        if (!OperatingSystem.IsMacOS())
            return false;

        uint displayId = CGMainDisplayID();
        nint image = CGDisplayCreateImage(displayId);
        if (image == 0)
            return false;

        nint dataRef = 0;
        try
        {
            width = (int)CGImageGetWidth(image);
            height = (int)CGImageGetHeight(image);
            _width = width;
            _height = height;
            if (width <= 0 || height <= 0)
                return false;

            int rowBytes = checked(width * 4);
            int totalBytes = checked(rowBytes * height);
            if (destination.Length < totalBytes)
                return false;

            if (CGImageGetBitsPerPixel(image) != 32)
                return false;

            int srcBytesPerRow = (int)CGImageGetBytesPerRow(image);
            if (srcBytesPerRow < rowBytes)
                return false;

            nint provider = CGImageGetDataProvider(image);
            if (provider == 0)
                return false;

            dataRef = CGDataProviderCopyData(provider);
            if (dataRef == 0)
                return false;

            byte* src = CFDataGetBytePtr(dataRef);
            long dataLen = CFDataGetLength(dataRef);
            if (src == null || dataLen < (long)(height - 1) * srcBytesPerRow + rowBytes)
                return false;

            fixed (byte* dst = destination)
            {
                if (srcBytesPerRow == rowBytes)
                {
                    Buffer.MemoryCopy(src, dst, destination.Length, totalBytes);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        Buffer.MemoryCopy(
                            src + (long)y * srcBytesPerRow,
                            dst + (long)y * rowBytes,
                            rowBytes,
                            rowBytes);
                    }
                }
            }
            return true;
        }
        finally
        {
            if (dataRef != 0) CFRelease(dataRef);
            CGImageRelease(image);
        }
    }

    public void Dispose() => _disposed = true;

    [LibraryImport(CoreGraphics)]
    private static partial uint CGMainDisplayID();

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGDisplayPixelsWide(uint display);

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGDisplayPixelsHigh(uint display);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGDisplayCreateImage(uint displayID);

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGImageGetWidth(nint image);

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGImageGetHeight(nint image);

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGImageGetBitsPerPixel(nint image);

    [LibraryImport(CoreGraphics)]
    private static partial nuint CGImageGetBytesPerRow(nint image);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGImageGetDataProvider(nint image);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGDataProviderCopyData(nint provider);

    [LibraryImport(CoreGraphics)]
    private static partial void CGImageRelease(nint image);

    [LibraryImport(CoreFoundation)]
    private static partial byte* CFDataGetBytePtr(nint data);

    [LibraryImport(CoreFoundation)]
    private static partial long CFDataGetLength(nint data);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint cf);
}
