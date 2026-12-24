namespace Glacier.Desktop.Windowing.Platform.Mac;

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Glacier.Desktop.Windowing.Swapchain;

/// <summary>
/// Native macOS Cocoa window implementation using pure C# Objective-C runtime dispatch via libobjc.A.dylib.
/// Attaches a retained <c>CAMetalLayer</c> to the window contentView and pumps non-blocking AppKit events.
/// </summary>
public sealed class CocoaWindow : IWindow
{
    private const nuint NSEventModifierFlagShift = 1u << 17;
    private const nuint NSEventModifierFlagControl = 1u << 18;
    private const nuint NSEventModifierFlagOption = 1u << 19;
    private const nuint NSEventModifierFlagCommand = 1u << 20;

    private const int VK_BACK = 0x08;
    private const int VK_TAB = 0x09;
    private const int VK_RETURN = 0x0D;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;

    private IntPtr _nsApp;
    private IntPtr _nsWindow;
    private IntPtr _contentView;
    private IntPtr _metalLayer;
    private IntPtr _defaultRunLoopMode;
    private WindowSize _size;
    private string _title;
    private bool _isVisible;
    private bool _closingFired;
    private nuint _lastModifiers;
    private bool _disposed;

    public static bool IsSupported => OperatingSystem.IsMacOS();

    public IntPtr NativeHandle => _nsWindow;
    public IntPtr MetalLayer => _metalLayer;

    public WindowSize Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            Resized?.Invoke(value.Width, value.Height);
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            if (!_disposed && _nsWindow != IntPtr.Zero && OperatingSystem.IsMacOS())
            {
                SetWindowTitleMacOS(_nsWindow, value ?? string.Empty);
            }
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set => _isVisible = value;
    }

    public event Action<int, int>? Resized;
    public event Action<InputEvent>? InputReceived;
    public event Action? Closing;

    public CocoaWindow(WindowOptions options)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("CocoaWindow is only supported on macOS.");
        }
        ArgumentNullException.ThrowIfNull(options);

        _title = options.Title;
        _size = new WindowSize(Math.Max(1, options.Width), Math.Max(1, options.Height));
        _isVisible = options.IsVisible;

        InitializeCocoa(options);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeCocoa(WindowOptions options)
    {
        IntPtr pool = IntPtr.Zero;
        try
        {
            LibObjC.EnsureFrameworksLoaded();
            pool = LibObjC.objc_autoreleasePoolPush();

            IntPtr nsThreadClass = LibObjC.objc_getClass("NSThread");
            if (nsThreadClass != IntPtr.Zero && LibObjC.objc_msgSend_Byte(nsThreadClass, LibObjC.sel_registerName("isMainThread")) == 0)
            {
                throw new InvalidOperationException("CocoaWindow (NSWindow) must be instantiated on the main thread on macOS.");
            }

            IntPtr nsAppClass = LibObjC.objc_getClass("NSApplication");
            if (nsAppClass == IntPtr.Zero)
            {
                throw new InvalidOperationException("NSApplication Objective-C class could not be loaded.");
            }

            _nsApp = LibObjC.objc_msgSend(nsAppClass, LibObjC.sel_registerName("sharedApplication"));
            if (_nsApp == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to initialize NSApplication.sharedApplication.");
            }

            // NSApplicationActivationPolicyRegular (0)
            LibObjC.objc_msgSend(_nsApp, LibObjC.sel_registerName("setActivationPolicy:"), IntPtr.Zero);

            IntPtr nsWindowClass = LibObjC.objc_getClass("NSWindow");
            IntPtr allocSel = LibObjC.sel_registerName("alloc");
            IntPtr initSel = LibObjC.sel_registerName("initWithContentRect:styleMask:backing:defer:");

            // NSWindowStyleMaskTitled (1) | Closable (2) | Miniaturizable (4) | Resizable (8)
            nuint styleMask = options.Resizable ? 15u : 7u;
            var rect = new LibObjC.NSRect
            {
                Origin = new LibObjC.CGPoint { X = 100, Y = 100 },
                Size = new LibObjC.CGSize { Width = _size.Width, Height = _size.Height }
            };

            IntPtr allocated = LibObjC.objc_msgSend(nsWindowClass, allocSel);
            _nsWindow = LibObjC.objc_msgSend_InitWindow(allocated, initSel, rect, styleMask, 2u, 0);
            if (_nsWindow == IntPtr.Zero)
            {
                throw new InvalidOperationException("NSWindow initialization returned nil (display server may be unavailable).");
            }

            // Disable automatic release on close so Dispose() manages lifetime deterministically.
            LibObjC.objc_msgSend(_nsWindow, LibObjC.sel_registerName("setReleasedWhenClosed:"), (byte)0);

            IntPtr nsTitle = LibObjC.CreateNSString(_title ?? string.Empty);
            if (nsTitle != IntPtr.Zero)
            {
                LibObjC.objc_msgSend(_nsWindow, LibObjC.sel_registerName("setTitle:"), nsTitle);
            }

            _contentView = LibObjC.objc_msgSend(_nsWindow, LibObjC.sel_registerName("contentView"));
            IntPtr caMetalLayerClass = LibObjC.objc_getClass("CAMetalLayer");
            if (caMetalLayerClass != IntPtr.Zero)
            {
                IntPtr autoreleasedLayer = LibObjC.objc_msgSend(caMetalLayerClass, LibObjC.sel_registerName("layer"));
                if (autoreleasedLayer != IntPtr.Zero)
                {
                    _metalLayer = LibObjC.objc_retain(autoreleasedLayer);
                    double scale = LibObjC.objc_msgSend_Double(_nsWindow, LibObjC.sel_registerName("backingScaleFactor"));
                    if (scale > 0.0)
                    {
                        LibObjC.objc_msgSend_DoubleArg(_metalLayer, LibObjC.sel_registerName("setContentsScale:"), scale);
                    }
                    LibObjC.objc_msgSend_CGSize(_metalLayer, LibObjC.sel_registerName("setDrawableSize:"), new LibObjC.CGSize
                    {
                        Width = _size.Width,
                        Height = _size.Height
                    });
                    if (_contentView != IntPtr.Zero)
                    {
                        LibObjC.objc_msgSend(_contentView, LibObjC.sel_registerName("setLayer:"), _metalLayer);
                        LibObjC.objc_msgSend(_contentView, LibObjC.sel_registerName("setWantsLayer:"), (byte)1);
                    }
                }
            }

            IntPtr modeStr = LibObjC.CreateNSString("kCFRunLoopDefaultMode");
            if (modeStr != IntPtr.Zero)
            {
                _defaultRunLoopMode = LibObjC.objc_retain(modeStr);
            }

            LibObjC.objc_msgSend(_nsApp, LibObjC.sel_registerName("finishLaunching"));

            if (options.IsVisible)
            {
                LibObjC.objc_msgSend(_nsWindow, LibObjC.sel_registerName("makeKeyAndOrderFront:"), IntPtr.Zero);
                LibObjC.objc_msgSend(_nsApp, LibObjC.sel_registerName("activateIgnoringOtherApps:"), (byte)1);
            }
        }
        catch (Exception ex) when (ex is not PlatformNotSupportedException and not InvalidOperationException)
        {
            throw new InvalidOperationException("Failed to initialize native macOS Cocoa window.", ex);
        }
        finally
        {
            if (pool != IntPtr.Zero) LibObjC.objc_autoreleasePoolPop(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetWindowTitleMacOS(IntPtr nsWindow, string title)
    {
        IntPtr pool = LibObjC.objc_autoreleasePoolPush();
        try
        {
            IntPtr nsTitle = LibObjC.CreateNSString(title);
            if (nsTitle != IntPtr.Zero)
            {
                LibObjC.objc_msgSend(nsWindow, LibObjC.sel_registerName("setTitle:"), nsTitle);
            }
        }
        finally
        {
            LibObjC.objc_autoreleasePoolPop(pool);
        }
    }

    public void PollEvents()
    {
        if (_disposed || _nsWindow == IntPtr.Zero || _nsApp == IntPtr.Zero) return;
        if (!OperatingSystem.IsMacOS()) return;
        PollEventsMacOS();
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PollEventsMacOS()
    {
        IntPtr pool = LibObjC.objc_autoreleasePoolPush();
        try
        {
            IntPtr nextEventSel = LibObjC.sel_registerName("nextEventMatchingMask:untilDate:inMode:dequeue:");
            IntPtr sendEventSel = LibObjC.sel_registerName("sendEvent:");
            IntPtr typeSel = LibObjC.sel_registerName("type");
            IntPtr locSel = LibObjC.sel_registerName("locationInWindow");
            IntPtr dxSel = LibObjC.sel_registerName("deltaX");
            IntPtr dySel = LibObjC.sel_registerName("deltaY");
            IntPtr keyCodeSel = LibObjC.sel_registerName("keyCode");
            IntPtr modFlagsSel = LibObjC.sel_registerName("modifierFlags");

            ulong nowNs = (ulong)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));
            while (true)
            {
                IntPtr evt = LibObjC.objc_msgSend_NextEvent(_nsApp, nextEventSel, nuint.MaxValue, IntPtr.Zero, _defaultRunLoopMode, 1);
                if (evt == IntPtr.Zero) break;

                nuint evtType = LibObjC.objc_msgSend_ULong(evt, typeSel);
                bool forward = true;

                switch (evtType)
                {
                    case 1: // NSEventTypeLeftMouseDown
                        Emit(InputEventType.MouseDown, 0, 0f, 0f, nowNs);
                        break;
                    case 2: // NSEventTypeLeftMouseUp
                        Emit(InputEventType.MouseUp, 0, 0f, 0f, nowNs);
                        break;
                    case 3: // NSEventTypeRightMouseDown
                        Emit(InputEventType.MouseDown, 1, 0f, 0f, nowNs);
                        break;
                    case 4: // NSEventTypeRightMouseUp
                        Emit(InputEventType.MouseUp, 1, 0f, 0f, nowNs);
                        break;
                    case 25: // NSEventTypeOtherMouseDown
                        Emit(InputEventType.MouseDown, 2, 0f, 0f, nowNs);
                        break;
                    case 26: // NSEventTypeOtherMouseUp
                        Emit(InputEventType.MouseUp, 2, 0f, 0f, nowNs);
                        break;
                    case 5: // NSEventTypeMouseMoved
                    case 6: // NSEventTypeLeftMouseDragged
                    case 7: // NSEventTypeRightMouseDragged
                    {
                        LibObjC.CGPoint loc = LibObjC.objc_msgSend_CGPoint(evt, locSel);
                        float x = (float)loc.X;
                        float y = (float)(_size.Height - loc.Y);
                        float dx = (float)LibObjC.objc_msgSend_Double(evt, dxSel);
                        float dy = (float)LibObjC.objc_msgSend_Double(evt, dySel);
                        Emit(InputEventType.MouseMove, 0, x, y, nowNs);
                        if (MathF.Abs(dx) > 0f || MathF.Abs(dy) > 0f)
                        {
                            Emit(InputEventType.MouseDelta, 0, dx, dy, nowNs);
                        }
                        break;
                    }
                    case 22: // NSEventTypeScrollWheel
                    {
                        float scrollY = (float)LibObjC.objc_msgSend_Double(evt, dySel);
                        if (MathF.Abs(scrollY) > 0f)
                        {
                            Emit(InputEventType.MouseWheel, 0, 0f, scrollY, nowNs);
                        }
                        break;
                    }
                    case 10: // NSEventTypeKeyDown
                    {
                        ushort macKey = LibObjC.objc_msgSend_UShort(evt, keyCodeSel);
                        nuint mods = LibObjC.objc_msgSend_ULong(evt, modFlagsSel);
                        int vk = MapMacKeyCodeToVk(macKey);
                        if (vk != 0) Emit(InputEventType.KeyDown, vk, 0f, 0f, nowNs);
                        // Forward only Command shortcuts (e.g. Cmd+Q) so WASD does not trigger system beep.
                        forward = (mods & NSEventModifierFlagCommand) != 0;
                        break;
                    }
                    case 11: // NSEventTypeKeyUp
                    {
                        ushort macKey = LibObjC.objc_msgSend_UShort(evt, keyCodeSel);
                        nuint mods = LibObjC.objc_msgSend_ULong(evt, modFlagsSel);
                        int vk = MapMacKeyCodeToVk(macKey);
                        if (vk != 0) Emit(InputEventType.KeyUp, vk, 0f, 0f, nowNs);
                        forward = (mods & NSEventModifierFlagCommand) != 0;
                        break;
                    }
                    case 12: // NSEventTypeFlagsChanged
                    {
                        nuint mods = LibObjC.objc_msgSend_ULong(evt, modFlagsSel);
                        EmitModifierTransition(mods, NSEventModifierFlagShift, VK_SHIFT, nowNs);
                        EmitModifierTransition(mods, NSEventModifierFlagControl, VK_CONTROL, nowNs);
                        EmitModifierTransition(mods, NSEventModifierFlagOption, VK_MENU, nowNs);
                        _lastModifiers = mods;
                        break;
                    }
                }

                if (forward)
                {
                    LibObjC.objc_msgSend(_nsApp, sendEventSel, evt);
                }
            }

            // Detect window close button.
            if (_isVisible && !_closingFired)
            {
                byte visible = LibObjC.objc_msgSend_Byte(_nsWindow, LibObjC.sel_registerName("isVisible"));
                if (visible == 0)
                {
                    _isVisible = false;
                    _closingFired = true;
                    Closing?.Invoke();
                }
            }

            // Detect contentView resize.
            if (_contentView != IntPtr.Zero && !_closingFired)
            {
                LibObjC.NSRect bounds = LibObjC.objc_msgSend_NSRect(_contentView, LibObjC.sel_registerName("bounds"));
                int newW = Math.Max(1, (int)Math.Round(bounds.Size.Width));
                int newH = Math.Max(1, (int)Math.Round(bounds.Size.Height));
                if (newW != _size.Width || newH != _size.Height)
                {
                    _size = new WindowSize(newW, newH);
                    if (_metalLayer != IntPtr.Zero)
                    {
                        LibObjC.objc_msgSend_CGSize(_metalLayer, LibObjC.sel_registerName("setDrawableSize:"), new LibObjC.CGSize
                        {
                            Width = newW,
                            Height = newH
                        });
                    }
                    Resized?.Invoke(newW, newH);
                }
            }
        }
        finally
        {
            LibObjC.objc_autoreleasePoolPop(pool);
        }
    }

    private void EmitModifierTransition(nuint currentMods, nuint flag, int vk, ulong nowNs)
    {
        bool wasDown = (_lastModifiers & flag) != 0;
        bool isDown = (currentMods & flag) != 0;
        if (wasDown != isDown)
        {
            Emit(isDown ? InputEventType.KeyDown : InputEventType.KeyUp, vk, 0f, 0f, nowNs);
        }
    }

    private void Emit(InputEventType type, int keyOrButton, float x, float y, ulong nowNs)
    {
        InputReceived?.Invoke(new InputEvent(type, keyOrButton, x, y, nowNs));
    }

    /// <summary>
    /// Maps macOS Carbon/AppKit virtual key codes (HIToolbox/Events.h) to cross-platform Win32 VK_* codes.
    /// </summary>
    internal static int MapMacKeyCodeToVk(ushort macKeyCode) => macKeyCode switch
    {
        // Letters (A-Z)
        0x00 => 'A',
        0x0B => 'B',
        0x08 => 'C',
        0x02 => 'D',
        0x0E => 'E',
        0x03 => 'F',
        0x05 => 'G',
        0x04 => 'H',
        0x22 => 'I',
        0x26 => 'J',
        0x28 => 'K',
        0x25 => 'L',
        0x2E => 'M',
        0x2D => 'N',
        0x1F => 'O',
        0x23 => 'P',
        0x0C => 'Q',
        0x0F => 'R',
        0x01 => 'S',
        0x11 => 'T',
        0x20 => 'U',
        0x09 => 'V',
        0x0D => 'W',
        0x07 => 'X',
        0x10 => 'Y',
        0x06 => 'Z',

        // Digits (0-9)
        0x1D => '0',
        0x12 => '1',
        0x13 => '2',
        0x14 => '3',
        0x15 => '4',
        0x17 => '5',
        0x16 => '6',
        0x1A => '7',
        0x1C => '8',
        0x19 => '9',

        // Navigation & controls
        0x24 => VK_RETURN,
        0x30 => VK_TAB,
        0x31 => VK_SPACE,
        0x33 => VK_BACK,
        0x35 => VK_ESCAPE,
        0x38 or 0x3C => VK_SHIFT,
        0x3B or 0x3E => VK_CONTROL,
        0x3A or 0x3D => VK_MENU,
        0x7B => VK_LEFT,
        0x7C => VK_RIGHT,
        0x7D => VK_DOWN,
        0x7E => VK_UP,
        _ => 0
    };

    /// <summary>
    /// Dispatches an input event directly into the window input listeners.
    /// </summary>
    public void DispatchInput(in InputEvent evt)
    {
        InputReceived?.Invoke(evt);
    }

    public ISwapchain CreateSwapchain(SwapchainDescription desc)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return SwapchainFactory.Create(this, desc);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (!_closingFired)
        {
            _closingFired = true;
            Closing?.Invoke();
        }

        if (OperatingSystem.IsMacOS())
        {
            DisposeMacOS();
        }

        _nsWindow = IntPtr.Zero;
        _contentView = IntPtr.Zero;
        _metalLayer = IntPtr.Zero;
        _defaultRunLoopMode = IntPtr.Zero;
        _nsApp = IntPtr.Zero;

        GC.SuppressFinalize(this);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DisposeMacOS()
    {
        IntPtr pool = LibObjC.objc_autoreleasePoolPush();
        try
        {
            if (_nsWindow != IntPtr.Zero)
            {
                try
                {
                    LibObjC.objc_msgSend(_nsWindow, LibObjC.sel_registerName("close"));
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or ObjectDisposedException)
                {
                    Trace.TraceWarning($"[CocoaWindow] NSWindow close failed: {ex.Message}");
                }
            }
            if (_metalLayer != IntPtr.Zero) LibObjC.objc_release(_metalLayer);
            if (_defaultRunLoopMode != IntPtr.Zero) LibObjC.objc_release(_defaultRunLoopMode);
            if (_nsWindow != IntPtr.Zero) LibObjC.objc_release(_nsWindow);
        }
        finally
        {
            LibObjC.objc_autoreleasePoolPop(pool);
        }
    }
}
