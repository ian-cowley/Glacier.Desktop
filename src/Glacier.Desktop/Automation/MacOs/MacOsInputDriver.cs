namespace Glacier.Desktop.Automation.MacOs;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Pure .NET 10 Native AOT macOS input driver backed by zero-reflection <c>CoreGraphics</c>
/// (<c>CGEventCreate</c>, <c>CGEventGetLocation</c>, <c>CGEventCreateMouseEvent</c>,
/// <c>CGEventCreateKeyboardEvent</c>, <c>CGEventPost</c>).
/// Strictly enforces <see cref="DryRun"/> = <c>true</c> and <see cref="AllowLiveOsInjection"/> = <c>false</c> by default.
/// </summary>
public sealed unsafe partial class MacOsInputDriver : IOsInputDriver
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const uint kCGHIDEventTap = 0;
    private const uint kCGEventLeftMouseDown = 1;
    private const uint kCGEventLeftMouseUp = 2;
    private const uint kCGEventRightMouseDown = 3;
    private const uint kCGEventRightMouseUp = 4;
    private const uint kCGEventMouseMoved = 5;
    private const uint kCGEventOtherMouseDown = 25;
    private const uint kCGEventOtherMouseUp = 26;
    private const uint kCGMouseButtonLeft = 0;
    private const uint kCGMouseButtonRight = 1;
    private const uint kCGMouseButtonCenter = 2;
    private const uint kCGScrollEventUnitPixel = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint
    {
        public double X;
        public double Y;
    }

    private readonly OsInputDriverOptions _options;
    private bool _disposed;

    public string BackendName => OperatingSystem.IsMacOS() ? "CoreGraphics-CGEvent" : "CoreGraphics-Unavailable";
    public bool DryRun => _options.DryRun;
    public bool AllowLiveOsInjection => _options.AllowLiveOsInjection;

    public MacOsInputDriver(OsInputDriverOptions? options = null)
    {
        _options = options ?? new OsInputDriverOptions();
    }

    public OsCursorPoint GetCursorPosition()
    {
        if (!OperatingSystem.IsMacOS() || _disposed)
            return default;

        nint evt = CGEventCreate(0);
        if (evt == 0)
            return default;
        try
        {
            CGPoint pt = CGEventGetLocation(evt);
            return new OsCursorPoint((float)pt.X, (float)pt.Y);
        }
        finally
        {
            CFRelease(evt);
        }
    }

    public bool SendMouseMove(float x, float y)
    {
        if (!CanInject()) return false;
        nint evt = CGEventCreateMouseEvent(0, kCGEventMouseMoved, new CGPoint { X = x, Y = y }, kCGMouseButtonLeft);
        if (evt == 0) return false;
        try { CGEventPost(kCGHIDEventTap, evt); return true; }
        finally { CFRelease(evt); }
    }

    public bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1)
    {
        if (!CanInject()) return false;
        uint downType, upType, cgBtn;
        switch (button)
        {
            case OsMouseButton.Right: downType = kCGEventRightMouseDown; upType = kCGEventRightMouseUp; cgBtn = kCGMouseButtonRight; break;
            case OsMouseButton.Middle: downType = kCGEventOtherMouseDown; upType = kCGEventOtherMouseUp; cgBtn = kCGMouseButtonCenter; break;
            default: downType = kCGEventLeftMouseDown; upType = kCGEventLeftMouseUp; cgBtn = kCGMouseButtonLeft; break;
        }

        int count = Math.Clamp(clicks, 1, 3);
        var pt = new CGPoint { X = x, Y = y };
        for (int i = 0; i < count; i++)
        {
            nint down = CGEventCreateMouseEvent(0, downType, pt, cgBtn);
            if (down != 0) { try { CGEventPost(kCGHIDEventTap, down); } finally { CFRelease(down); } }
            nint up = CGEventCreateMouseEvent(0, upType, pt, cgBtn);
            if (up != 0) { try { CGEventPost(kCGHIDEventTap, up); } finally { CFRelease(up); } }
        }
        return true;
    }

    public bool SendScroll(float deltaX, float deltaY)
    {
        if (!CanInject()) return false;
        // Non-variadic CGEventCreateScrollWheelEvent2 avoids AAPCS64 variadic register/stack mismatch on Apple Silicon.
        nint evt = CGEventCreateScrollWheelEvent2(0, kCGScrollEventUnitPixel, 2, (int)MathF.Round(deltaY), (int)MathF.Round(deltaX), 0);
        if (evt == 0) return false;
        try { CGEventPost(kCGHIDEventTap, evt); return true; }
        finally { CFRelease(evt); }
    }

    public bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false)
    {
        if (!CanInject()) return false;
        nint evt = CGEventCreateKeyboardEvent(0, virtualKey, isDown ? (byte)1 : (byte)0);
        if (evt == 0) return false;
        try { CGEventPost(kCGHIDEventTap, evt); return true; }
        finally { CFRelease(evt); }
    }

    public bool SendUnicodeText(string text)
    {
        if (!CanInject() || string.IsNullOrEmpty(text)) return false;
        fixed (char* ptr = text)
        {
            nint down = CGEventCreateKeyboardEvent(0, 0, 1);
            if (down == 0) return false;
            try
            {
                CGEventKeyboardSetUnicodeString(down, (nuint)text.Length, (ushort*)ptr);
                CGEventPost(kCGHIDEventTap, down);
            }
            finally { CFRelease(down); }

            nint up = CGEventCreateKeyboardEvent(0, 0, 0);
            if (up != 0)
            {
                try
                {
                    CGEventKeyboardSetUnicodeString(up, (nuint)text.Length, (ushort*)ptr);
                    CGEventPost(kCGHIDEventTap, up);
                }
                finally { CFRelease(up); }
            }
        }
        return true;
    }

    private bool CanInject() => !_disposed && OperatingSystem.IsMacOS() && _options.IsLiveInjectionAllowed;

    public void Dispose() => _disposed = true;

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreate(nint source);

    [LibraryImport(CoreGraphics)]
    private static partial CGPoint CGEventGetLocation(nint evt);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreateMouseEvent(nint source, uint mouseType, CGPoint mouseCursorPosition, uint mouseButton);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreateScrollWheelEvent2(nint source, uint units, uint wheelCount, int wheel1, int wheel2, int wheel3);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreateKeyboardEvent(nint source, ushort virtualKey, byte keyDown);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventKeyboardSetUnicodeString(nint evt, nuint stringLength, ushort* unicodeString);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventPost(uint tap, nint evt);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint cf);
}
