namespace Glacier.Desktop.Windowing.Platform.Win32;

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing.Swapchain;
using Glacier.Graphics;
using Glacier.Graphics.Raster;

/// <summary>
/// Unified high-performance Win32 window implementation (<see cref="IDpiAwareWindow"/>) using
/// <c>[UnmanagedCallersOnly]</c> WNDPROC dispatch, source-generated <c>[LibraryImport]</c> P/Invokes,
/// <c>PerMonitorV2</c> fractional DPI tracking, <c>WS_EX_NOREDIRECTIONBITMAP</c> DirectComposition support,
/// Win32 IME/TSF caret positioning, and unified <see cref="UiInputRouter"/> event handling.
/// </summary>
public sealed unsafe class Win32Window : IDpiAwareWindow
{
    private static bool s_dpiAwarenessInitialized;
    private readonly string _className;
    private readonly uint _creatorThreadId;
    private GCHandle _selfHandle;
    private IntPtr _hInstance;
    private IntPtr _hWnd;
    private bool _classRegistered;
    private bool _disposed;
    private bool _isVisible;
    private WindowSize _size;
    private string _title;
    private readonly bool _rawInputEnabled;
    private readonly bool _useDirectComposition;
    private float _dpiScale = 1.0f;
    private uint _dpiX = 96;

    private readonly IntPtr _hCursorArrow;
    private readonly IntPtr _hCursorHand;
    private readonly IntPtr _hCursorIBeam;
    private readonly IntPtr _hCursorSizeWE;
    private readonly IntPtr _hCursorSizeNS;

    private LinearFramebuffer? _framebuffer;
    private CpuGraphicsCanvas? _canvas;
    private byte* _bgraScratch;
    private readonly object _paintLock = new();
    private volatile bool _deferUnregisterOnDestroy;
    private int _surfaceWidth;
    private int _surfaceHeight;
    private Gdi32.BITMAPINFO _bmi;
    private ISwapchain? _attachedSwapchain;
    private bool _isAlive = true;
    private bool _inRunLoop;
    private bool _needsRender = true;
    private bool _isLButtonDown;

    public UiInputRouter InputRouter { get; } = new();
    public IClipboard Clipboard { get; private set; }

    public IntPtr NativeHandle => _hWnd;
    public int Width => _size.Width;
    public int Height => _size.Height;
    public float DpiScale => _dpiScale;
    public DisplayScaleInfo DisplayInfo => new(_dpiScale, _dpiX, _dpiX, 60, false, 80.0f);
    public WindowSize PhysicalSize => new(DisplayInfo.ToPhysicalPixels(_size.Width), DisplayInfo.ToPhysicalPixels(_size.Height));

    public VisualNode? RootVisual { get; set; }
    public Action<int>? ScrollCallback { get; set; }
    public Action<int>? KeyDownCallback { get; set; }
    public Action<float, float>? MouseDownCallback { get; set; }

    public WindowSize Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            if (_hWnd != IntPtr.Zero)
            {
                User32.RECT rect = new() { left = 0, top = 0, right = value.Width, bottom = value.Height };
                User32.AdjustWindowRectEx(ref rect, User32.WS_OVERLAPPEDWINDOW, false, 0);
                User32.SetWindowPos(_hWnd, IntPtr.Zero, 0, 0, rect.Width, rect.Height, 0x0002 | 0x0004);
            }
            _needsRender = true;
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            if (_hWnd != IntPtr.Zero)
            {
                User32.SetWindowTextW(_hWnd, value);
            }
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            _isVisible = value;
            if (_hWnd != IntPtr.Zero)
            {
                User32.ShowWindow(_hWnd, value ? User32.SW_SHOWNORMAL : User32.SW_HIDE);
            }
        }
    }

    public event Action<int, int>? Resized;
    public event Action<InputEvent>? InputReceived;
    public event Action? Closing;
    public event Action<float>? DpiChanged;

    public Win32Window(string title, int width, int height, VisualNode? rootVisual = null)
        : this(new WindowOptions
        {
            Title = title ?? "Glacier Desktop",
            Width = width,
            Height = height,
            IsVisible = true,
            EnableRawInput = false
        })
    {
        RootVisual = rootVisual;
        if (_hWnd != IntPtr.Zero)
        {
            User32.UpdateWindow(_hWnd);
        }
    }

    public Win32Window(WindowOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Win32Window is only supported on Windows.");
        }
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Height);

        _title = options.Title;
        _size = new WindowSize(options.Width, options.Height);
        _rawInputEnabled = options.EnableRawInput;
        _useDirectComposition = options.UseDirectComposition;
        _creatorThreadId = Kernel32.GetCurrentThreadId();

        InitializeDpiAwareness(options.PerMonitorDpiAware);

        _hCursorArrow = User32.LoadCursorW(IntPtr.Zero, User32.IDC_ARROW);
        _hCursorHand = User32.LoadCursorW(IntPtr.Zero, User32.IDC_HAND);
        _hCursorIBeam = User32.LoadCursorW(IntPtr.Zero, User32.IDC_IBEAM);
        _hCursorSizeWE = User32.LoadCursorW(IntPtr.Zero, User32.IDC_SIZEWE);
        _hCursorSizeNS = User32.LoadCursorW(IntPtr.Zero, User32.IDC_SIZENS);

        _className = $"Glacier_Win32_{Guid.NewGuid():N}";
        _hInstance = Kernel32.GetModuleHandleW(null);
        _selfHandle = GCHandle.Alloc(this, GCHandleType.Normal);

        delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr> wndProcPtr = &WndProcEntry;

        fixed (char* pClassName = _className)
        {
            User32.WNDCLASSEXW wc = new()
            {
                cbSize = (uint)Marshal.SizeOf<User32.WNDCLASSEXW>(),
                style = 0x0020 | 0x0002 | 0x0001, // CS_OWNDC | CS_HREDRAW | CS_VREDRAW
                lpfnWndProc = (IntPtr)wndProcPtr,
                hInstance = _hInstance,
                lpszClassName = pClassName,
                hCursor = _hCursorArrow
            };

            if (User32.RegisterClassExW(ref wc) == 0)
            {
                int err = Marshal.GetLastWin32Error();
                if (_selfHandle.IsAllocated) _selfHandle.Free();
                throw new InvalidOperationException($"Failed to register Win32 window class '{_className}'. Error code: {err}");
            }
        }
        _classRegistered = true;

        uint style = User32.WS_OVERLAPPEDWINDOW;
        if (!options.Resizable)
        {
            style &= ~((uint)User32.WS_THICKFRAME | (uint)User32.WS_MAXIMIZEBOX);
        }

        uint exStyle = (uint)User32.WS_EX_APPWINDOW;
        if (_useDirectComposition)
        {
            exStyle |= (uint)User32.WS_EX_NOREDIRECTIONBITMAP;
        }

        User32.RECT rect = new() { left = 0, top = 0, right = options.Width, bottom = options.Height };
        User32.AdjustWindowRectEx(ref rect, style, false, exStyle);

        _hWnd = User32.CreateWindowExW(
            exStyle,
            _className,
            options.Title,
            style,
            100,
            100,
            rect.Width,
            rect.Height,
            IntPtr.Zero,
            IntPtr.Zero,
            _hInstance,
            GCHandle.ToIntPtr(_selfHandle));

        if (_hWnd == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            User32.UnregisterClassW(_className, _hInstance);
            _classRegistered = false;
            if (_selfHandle.IsAllocated) _selfHandle.Free();
            throw new InvalidOperationException($"Failed to create native Win32 window. Error code: {err}");
        }

        uint dpi = User32.GetDpiForWindow(_hWnd);
        if (dpi >= 48 && dpi <= 480)
        {
            _dpiX = dpi;
            _dpiScale = dpi / 96.0f;
        }

        if (options.DarkMode)
        {
            int useDarkMode = 1;
            Dwmapi.DwmSetWindowAttribute(_hWnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &useDarkMode, sizeof(int));
        }

        if (options.EnableRawInput)
        {
            Win32RawInput.Register(_hWnd);
        }

        Clipboard = new Win32Clipboard(_hWnd);
        IsVisible = options.IsVisible;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr WndProcEntry(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        const uint WM_NCCREATE = 0x0081;
        const uint WM_NCDESTROY = 0x0082;

        if (msg == WM_NCCREATE && lParam != IntPtr.Zero)
        {
            IntPtr createParam = *(IntPtr*)lParam; // CREATESTRUCTW.lpCreateParams is first field
            if (createParam != IntPtr.Zero)
            {
                User32.SetWindowLongPtrW(hWnd, User32.GWLP_USERDATA, createParam);
            }
        }

        IntPtr userData = User32.GetWindowLongPtrW(hWnd, User32.GWLP_USERDATA);
        if (userData != IntPtr.Zero)
        {
            var handle = GCHandle.FromIntPtr(userData);
            if (handle.IsAllocated && handle.Target is Win32Window win)
            {
                IntPtr res = win.ProcessMessage(hWnd, msg, wParam, lParam);
                if (msg == WM_NCDESTROY)
                {
                    User32.SetWindowLongPtrW(hWnd, User32.GWLP_USERDATA, IntPtr.Zero);
                    if (win._deferUnregisterOnDestroy && win._classRegistered && !string.IsNullOrEmpty(win._className) && win._hInstance != IntPtr.Zero)
                    {
                        User32.UnregisterClassW(win._className, win._hInstance);
                        win._classRegistered = false;
                        win._deferUnregisterOnDestroy = false;
                    }
                    if (win._selfHandle.IsAllocated)
                    {
                        win._selfHandle.Free();
                    }
                }
                return res;
            }
        }

        return User32.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public VisualNode? ActivePopup => UiInputRouter.FindActiveMenuDropDown(RootVisual);

    public void CloseActiveMenus() => UiInputRouter.CloseActiveMenus(RootVisual);

    public void AttachSwapchain(ISwapchain? swapchain)
    {
        _attachedSwapchain = swapchain;
        _needsRender = true;
    }

    public void Invalidate() => _needsRender = true;

    public void Close()
    {
        _isAlive = false;
        if (_inRunLoop)
        {
            User32.PostQuitMessage(0);
        }
    }

    public void SetTitle(string title) => Title = title;

    private void EnsureRenderSurface(int width, int height)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        lock (_paintLock)
        {
            if (_disposed) return;
            if (_framebuffer != null && _canvas != null && _bgraScratch != null && _surfaceWidth == w && _surfaceHeight == h)
            {
                return;
            }

            _canvas?.Dispose();
            _canvas = null;
            _framebuffer?.Dispose();
            _framebuffer = null;

            if (_bgraScratch != null)
            {
                NativeMemory.AlignedFree(_bgraScratch);
                _bgraScratch = null;
            }

            _framebuffer = new LinearFramebuffer(w, h);
            try
            {
                _canvas = new CpuGraphicsCanvas(_framebuffer);
            }
            catch
            {
                _framebuffer.Dispose();
                _framebuffer = null;
                throw;
            }

            nuint byteSize = checked((nuint)w * (nuint)h * 4u);
            _bgraScratch = (byte*)NativeMemory.AlignedAlloc(byteSize, 64);
            NativeMemory.Clear(_bgraScratch, byteSize);

            _bmi = new Gdi32.BITMAPINFO
            {
                bmiHeader = new Gdi32.BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(Gdi32.BITMAPINFOHEADER),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = Gdi32.BI_RGB
                }
            };

            _surfaceWidth = w;
            _surfaceHeight = h;
        }
    }

    public void RenderFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (RootVisual == null) return;

        int w = Math.Max(1, _size.Width);
        int h = Math.Max(1, _size.Height);
        EnsureRenderSurface(w, h);

        _canvas!.Clear(Rgba32.White);
        RootVisual.Measure(w, h);
        RootVisual.Arrange(new LayoutBox(w, h, 0f, 0f));
        RootVisual.Render(_canvas);

        var popup = ActivePopup;
        if (popup != null)
        {
            popup.Render(_canvas);
        }
        if (InputRouter.PopupHost.HasOverlays)
        {
            InputRouter.PopupHost.Render(_canvas, w, h);
        }

        _canvas.Flush();
        _needsRender = false;

        if (_attachedSwapchain != null && _attachedSwapchain.CurrentBackBuffer != IntPtr.Zero)
        {
            if (_attachedSwapchain.Width != w || _attachedSwapchain.Height != h)
            {
                _attachedSwapchain.Resize(w, h);
            }
            ReadOnlySpan<byte> src = _framebuffer!.AsByteSpan();
            var dst = new Span<byte>((void*)_attachedSwapchain.CurrentBackBuffer, src.Length);
            src.CopyTo(dst);
            _attachedSwapchain.Present();
            return;
        }

        if (!_useDirectComposition && _hWnd != IntPtr.Zero)
        {
            IntPtr hdc = User32.GetDC(_hWnd);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    BlitFramebufferToDc(hdc);
                }
                finally
                {
                    User32.ReleaseDC(_hWnd, hdc);
                }
            }
        }
    }

    public static void ConvertRgbaToBgra(ReadOnlySpan<byte> rgbaSrc, Span<byte> bgraDst)
    {
        if (rgbaSrc.Length % 4 != 0)
        {
            throw new ArgumentException("Source buffer length must be a multiple of 4 bytes.", nameof(rgbaSrc));
        }
        if (bgraDst.Length < rgbaSrc.Length)
        {
            throw new ArgumentException("Destination buffer is smaller than source buffer.", nameof(bgraDst));
        }

        int i = 0;
        if (Vector128.IsHardwareAccelerated && rgbaSrc.Length >= 16)
        {
            Vector128<byte> mask = Vector128.Create(
                (byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);

            for (; i <= rgbaSrc.Length - 16; i += 16)
            {
                Vector128<byte> v = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rgbaSrc.Slice(i, 16)));
                Vector128<byte> shuffled = Vector128.Shuffle(v, mask);
                shuffled.StoreUnsafe(ref MemoryMarshal.GetReference(bgraDst.Slice(i, 16)));
            }
        }

        for (; i <= rgbaSrc.Length - 4; i += 4)
        {
            byte r = rgbaSrc[i];
            byte g = rgbaSrc[i + 1];
            byte b = rgbaSrc[i + 2];
            byte a = rgbaSrc[i + 3];
            bgraDst[i] = b;
            bgraDst[i + 1] = g;
            bgraDst[i + 2] = r;
            bgraDst[i + 3] = a;
        }
    }

    private void BlitFramebufferToDc(IntPtr hdc)
    {
        lock (_paintLock)
        {
            if (_disposed || _framebuffer == null || _bgraScratch == null) return;

            ReadOnlySpan<byte> rgba = _framebuffer.AsByteSpan();
            var bgra = new Span<byte>(_bgraScratch, rgba.Length);
            ConvertRgbaToBgra(rgba, bgra);

            fixed (Gdi32.BITMAPINFO* pBmi = &_bmi)
            {
                Gdi32.SetDIBitsToDevice(
                    hdc, 0, 0, (uint)_surfaceWidth, (uint)_surfaceHeight,
                    0, 0, 0, (uint)_surfaceHeight,
                    _bgraScratch, pBmi, Gdi32.DIB_RGB_COLORS);
            }
        }
    }

    public void RunLoop(Action<float>? onStep = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var sw = Stopwatch.StartNew();
        double lastSec = 0.0;
        _inRunLoop = true;

        try
        {
            while (_isAlive && !_disposed)
            {
                while (User32.PeekMessageW(out User32.MSG msg, IntPtr.Zero, 0, 0, User32.PM_REMOVE))
                {
                    if (msg.message == User32.WM_QUIT)
                    {
                        _isAlive = false;
                        break;
                    }
                    User32.TranslateMessage(ref msg);
                    User32.DispatchMessageW(ref msg);
                }

                if (!_isAlive || _disposed) break;

                double nowSec = sw.Elapsed.TotalSeconds;
                float dt = (float)(nowSec - lastSec);
                lastSec = nowSec;

                if (onStep != null)
                {
                    onStep.Invoke(dt);
                    if (!_isAlive || _disposed) break;
                    RenderFrame();
                    Thread.Sleep(8);
                }
                else
                {
                    if (_needsRender || (RootVisual != null && RootVisual.DirtyFlags != VisualDirtyFlags.None))
                    {
                        RenderFrame();
                    }
                    else
                    {
                        User32.MsgWaitForMultipleObjectsEx(0, null, 100, User32.QS_ALLINPUT, User32.MWMO_INPUTAVAILABLE);
                    }
                }
            }
        }
        finally
        {
            _inRunLoop = false;
        }
    }

    private static void InitializeDpiAwareness(bool perMonitorDpi)
    {
        if (s_dpiAwarenessInitialized || !perMonitorDpi) return;
        try
        {
            User32.SetProcessDpiAwarenessContext(User32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            // Fallback gracefully if process DPI awareness was already locked
        }
        s_dpiAwarenessInitialized = true;
    }

    public void PollEvents()
    {
        if (_disposed || _hWnd == IntPtr.Zero) return;

        while (User32.PeekMessageW(out User32.MSG msg, _hWnd, 0, 0, User32.PM_REMOVE))
        {
            User32.TranslateMessage(ref msg);
            User32.DispatchMessageW(ref msg);
            if (_hWnd == IntPtr.Zero)
            {
                break;
            }
        }
    }

    public ISwapchain CreateSwapchain(SwapchainDescription desc)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var updatedDesc = desc with
        {
            UseDirectComposition = desc.UseDirectComposition || _useDirectComposition,
            DpiScale = MathF.Abs(desc.DpiScale - 1.0f) < 1e-4f ? _dpiScale : desc.DpiScale
        };
        return SwapchainFactory.Create(this, updatedDesc);
    }

    private static InputModifiers QueryCurrentModifiers()
    {
        InputModifiers mods = InputModifiers.None;
        if ((User32.GetKeyState(0x10) & 0x8000) != 0) mods |= InputModifiers.Shift;
        if ((User32.GetKeyState(0x11) & 0x8000) != 0) mods |= InputModifiers.Control;
        if ((User32.GetKeyState(0x12) & 0x8000) != 0) mods |= InputModifiers.Alt;
        return mods;
    }

    private IntPtr ProcessMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        ulong nowNs = (ulong)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));

        switch (msg)
        {
            case User32.WM_ERASEBKGND:
                if (RootVisual != null || _framebuffer != null || _useDirectComposition)
                {
                    return (IntPtr)1;
                }
                break;

            case User32.WM_PAINT:
                if (!_useDirectComposition)
                {
                    User32.BeginPaint(hWnd, out User32.PAINTSTRUCT ps);
                    if (ps.hdc != IntPtr.Zero)
                    {
                        BlitFramebufferToDc(ps.hdc);
                    }
                    User32.EndPaint(hWnd, ref ps);
                    return IntPtr.Zero;
                }
                break;

            case User32.WM_SETCURSOR:
                if ((lParam.ToInt64() & 0xFFFF) == 1 || lParam == IntPtr.Zero) // HTCLIENT or synthetic
                {
                    IntPtr hCur = InputRouter.CurrentCursor switch
                    {
                        CursorKind.Hand => _hCursorHand,
                        CursorKind.IBeam => _hCursorIBeam,
                        CursorKind.SizeWE => _hCursorSizeWE,
                        CursorKind.SizeNS => _hCursorSizeNS,
                        _ => _hCursorArrow
                    };
                    if (InputRouter.CurrentCursor != CursorKind.Arrow || InputRouter.HoveredNode is DesktopButton)
                    {
                        User32.SetCursor(InputRouter.HoveredNode is DesktopButton ? _hCursorHand : hCur);
                        return (IntPtr)1;
                    }
                }
                break;

            case User32.WM_SIZE:
                int width = (int)(lParam.ToInt64() & 0xFFFF);
                int height = (int)((lParam.ToInt64() >> 16) & 0xFFFF);
                _size = new WindowSize(width, height);
                _needsRender = true;
                RootVisual?.InvalidateMeasure();
                Resized?.Invoke(width, height);
                return IntPtr.Zero;

            case User32.WM_DPICHANGED:
                {
                    uint newDpi = (uint)(wParam.ToInt64() & 0xFFFF);
                    if (newDpi == 0) newDpi = User32.GetDpiForWindow(hWnd);
                    if (newDpi >= 48 && newDpi <= 480)
                    {
                        _dpiX = newDpi;
                        _dpiScale = newDpi / 96.0f;
                    }
                    if (lParam != IntPtr.Zero)
                    {
                        User32.RECT* suggested = (User32.RECT*)lParam;
                        User32.SetWindowPos(
                            hWnd,
                            IntPtr.Zero,
                            suggested->left,
                            suggested->top,
                            suggested->Width,
                            suggested->Height,
                            0x0004 | 0x0010);
                    }
                    _needsRender = true;
                    RootVisual?.InvalidateMeasure();
                    DpiChanged?.Invoke(_dpiScale);
                    InputReceived?.Invoke(new InputEvent(InputEventType.DpiChanged, (int)_dpiX, _dpiScale, _dpiScale, nowNs));
                }
                return IntPtr.Zero;

            case User32.WM_CLOSE:
                _isAlive = false;
                Closing?.Invoke();
                User32.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case User32.WM_DESTROY:
                _hWnd = IntPtr.Zero;
                _isAlive = false;
                if (_inRunLoop)
                {
                    User32.PostQuitMessage(0);
                }
                return IntPtr.Zero;

            case User32.WM_INPUT:
                if (_rawInputEnabled)
                {
                    Win32RawInput.Process(hWnd, lParam, InputReceived, nowNs);
                }
                break;

            case User32.WM_IME_STARTCOMPOSITION:
                {
                    var caret = InputRouter.FocusedNode?.GetCaretScreenRect();
                    if (caret.HasValue)
                    {
                        IntPtr himc = Imm32.ImmGetContext(hWnd);
                        if (himc != IntPtr.Zero)
                        {
                            var compForm = new Imm32.COMPOSITIONFORM
                            {
                                dwStyle = User32.CFS_POINT,
                                ptCurrentPos = new User32.POINT { x = (int)caret.Value.X, y = (int)caret.Value.Y }
                            };
                            Imm32.ImmSetCompositionWindow(himc, ref compForm);
                            Imm32.ImmReleaseContext(hWnd, himc);
                        }
                    }
                }
                break;

            case User32.WM_IME_COMPOSITION:
                {
                    long flags = lParam.ToInt64();
                    if ((flags & (User32.GCS_COMPSTR | User32.GCS_RESULTSTR)) != 0)
                    {
                        IntPtr himc = Imm32.ImmGetContext(hWnd);
                        if (himc != IntPtr.Zero)
                        {
                            try
                            {
                                uint idx = (flags & User32.GCS_RESULTSTR) != 0 ? User32.GCS_RESULTSTR : User32.GCS_COMPSTR;
                                int bytes = Imm32.ImmGetCompositionStringW(himc, idx, null, 0);
                                if (bytes > 0 && bytes <= 4096)
                                {
                                    Span<byte> buf = stackalloc byte[bytes];
                                    fixed (byte* pBuf = buf)
                                    {
                                        Imm32.ImmGetCompositionStringW(himc, idx, pBuf, (uint)bytes);
                                    }
                                    string compStr = new string(MemoryMarshal.Cast<byte, char>(buf));
                                    bool isCommit = idx == User32.GCS_RESULTSTR;
                                    if (InputRouter.HandleImeComposition(compStr, isCommit))
                                    {
                                        _needsRender = true;
                                        RenderFrame();
                                    }
                                    InputReceived?.Invoke(new InputEvent(InputEventType.ImeComposition, compStr.Length, 0, isCommit ? 1f : 0f, nowNs));
                                    if (isCommit) return IntPtr.Zero;
                                }
                            }
                            finally
                            {
                                Imm32.ImmReleaseContext(hWnd, himc);
                            }
                        }
                    }
                }
                break;

            case User32.WM_CHAR:
                {
                    int ch = (int)wParam.ToInt64();
                    InputReceived?.Invoke(new InputEvent(InputEventType.TextInput, ch, 0, 0, nowNs));
                    if (RootVisual != null && InputRouter.HandleTextInput(ch))
                    {
                        _needsRender = true;
                        RenderFrame();
                        return IntPtr.Zero;
                    }
                }
                break;

            case User32.WM_KEYDOWN:
                {
                    int vk = (int)wParam.ToInt64();
                    InputModifiers mods = QueryCurrentModifiers();
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.KeyDown, vk, 0, 0, nowNs));
                    }

                    if (RootVisual != null || KeyDownCallback != null)
                    {
                        if (vk == 0x1B) // Escape
                        {
                            if (ActivePopup != null || InputRouter.PopupHost.HasOverlays)
                            {
                                InputRouter.HandleKeyDown(RootVisual, vk, mods);
                                RenderFrame();
                                return IntPtr.Zero;
                            }

                            if (_inRunLoop)
                            {
                                _isAlive = false;
                                User32.PostQuitMessage(0);
                                return IntPtr.Zero;
                            }
                        }

                        if (RootVisual != null && InputRouter.HandleKeyDown(RootVisual, vk, mods))
                        {
                            _needsRender = true;
                            RenderFrame();
                            return IntPtr.Zero;
                        }

                        if (KeyDownCallback != null)
                        {
                            KeyDownCallback.Invoke(vk);
                            RenderFrame();
                            return IntPtr.Zero;
                        }
                    }
                }
                break;

            case User32.WM_KEYUP:
                {
                    int vk = (int)wParam.ToInt64();
                    InputModifiers mods = QueryCurrentModifiers();
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.KeyUp, vk, 0, 0, nowNs));
                    }
                    InputRouter.HandleKeyUp(vk, mods);
                }
                break;

            case User32.WM_MOUSEMOVE:
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.MouseMove, 0, mx, my, nowNs));
                    }

                    if (RootVisual != null)
                    {
                        if (InputRouter.HandlePointerMove(RootVisual, mx, my, _isLButtonDown))
                        {
                            _needsRender = true;
                            RenderFrame();
                        }
                        ApplyRouterCursor();
                        return IntPtr.Zero;
                    }
                }
                break;

            case User32.WM_LBUTTONDOWN:
                {
                    int lx = (short)(lParam.ToInt64() & 0xFFFF);
                    int ly = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.MouseDown, 0, lx, ly, nowNs));
                    }

                    if (RootVisual != null || MouseDownCallback != null)
                    {
                        _isLButtonDown = true;
                        MouseDownCallback?.Invoke(lx, ly);
                        if (InputRouter.HandlePointerDown(RootVisual, lx, ly, 0))
                        {
                            _needsRender = true;
                            RenderFrame();
                        }
                        return IntPtr.Zero;
                    }
                }
                break;

            case User32.WM_LBUTTONUP:
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.MouseUp, 0, mx, my, nowNs));
                    }

                    if (RootVisual != null)
                    {
                        _isLButtonDown = false;
                        if (InputRouter.HandlePointerUp(mx, my, 0))
                        {
                            _needsRender = true;
                            RenderFrame();
                        }
                        return IntPtr.Zero;
                    }
                }
                break;

            case User32.WM_RBUTTONDOWN:
                if (!_rawInputEnabled)
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseDown, 1, mx, my, nowNs));
                }
                break;

            case User32.WM_RBUTTONUP:
                if (!_rawInputEnabled)
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseUp, 1, mx, my, nowNs));
                }
                break;

            case User32.WM_MBUTTONDOWN:
                if (!_rawInputEnabled)
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseDown, 2, mx, my, nowNs));
                }
                break;

            case User32.WM_MBUTTONUP:
                if (!_rawInputEnabled)
                {
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseUp, 2, mx, my, nowNs));
                }
                break;

            case User32.WM_XBUTTONDOWN:
                if (!_rawInputEnabled)
                {
                    int xButton = ((int)(wParam.ToInt64() >> 16) & 0xFFFF) == 2 ? 4 : 3;
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseDown, xButton, mx, my, nowNs));
                }
                break;

            case User32.WM_XBUTTONUP:
                if (!_rawInputEnabled)
                {
                    int xButton = ((int)(wParam.ToInt64() >> 16) & 0xFFFF) == 2 ? 4 : 3;
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InputReceived?.Invoke(new InputEvent(InputEventType.MouseUp, xButton, mx, my, nowNs));
                }
                break;

            case User32.WM_MOUSEWHEEL:
                {
                    short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    int mx = (short)(lParam.ToInt64() & 0xFFFF);
                    int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    if (!_rawInputEnabled)
                    {
                        InputReceived?.Invoke(new InputEvent(InputEventType.MouseWheel, 0, mx, delta, nowNs));
                    }

                    if (ScrollCallback != null)
                    {
                        ScrollCallback.Invoke(delta);
                        RenderFrame();
                        return IntPtr.Zero;
                    }

                    if (RootVisual != null)
                    {
                        var pt = new User32.POINT { x = mx, y = my };
                        User32.ScreenToClient(hWnd, ref pt);
                        if (InputRouter.HandlePointerWheel(RootVisual, pt.x, pt.y, delta * 0.35f))
                        {
                            _needsRender = true;
                            RenderFrame();
                            return IntPtr.Zero;
                        }
                    }
                }
                break;
        }

        return User32.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ApplyRouterCursor()
    {
        IntPtr hCur = InputRouter.CurrentCursor switch
        {
            CursorKind.Hand => _hCursorHand,
            CursorKind.IBeam => _hCursorIBeam,
            CursorKind.SizeWE => _hCursorSizeWE,
            CursorKind.SizeNS => _hCursorSizeNS,
            _ => _hCursorArrow
        };
        User32.SetCursor(hCur);
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        _isAlive = false;

        bool destroyedOnCreatorThread = true;
        IntPtr hwnd = _hWnd;
        if (hwnd != IntPtr.Zero)
        {
            if (Kernel32.GetCurrentThreadId() == _creatorThreadId)
            {
                User32.DestroyWindow(hwnd);
                _hWnd = IntPtr.Zero;
            }
            else
            {
                destroyedOnCreatorThread = false;
                _deferUnregisterOnDestroy = true;
                User32.PostMessageW(hwnd, User32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                _hWnd = IntPtr.Zero;
            }
        }

        lock (_paintLock)
        {
            if (_bgraScratch != null)
            {
                NativeMemory.AlignedFree(_bgraScratch);
                _bgraScratch = null;
            }

            if (disposing)
            {
                _canvas?.Dispose();
                _canvas = null;
                _framebuffer?.Dispose();
                _framebuffer = null;
            }
        }

        if (disposing && destroyedOnCreatorThread && _classRegistered && !string.IsNullOrEmpty(_className) && _hInstance != IntPtr.Zero)
        {
            User32.UnregisterClassW(_className, _hInstance);
            _classRegistered = false;
        }
    }

    ~Win32Window()
    {
        Dispose(disposing: false);
    }
}
