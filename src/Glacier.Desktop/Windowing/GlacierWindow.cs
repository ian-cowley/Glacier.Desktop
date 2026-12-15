namespace Glacier.Desktop.Windowing;

using System;
using Glacier.Desktop.UI;

/// <summary>
/// Native desktop window orchestrator managing the retained visual tree, unified <see cref="UiInputRouter"/>,
/// popup overlays, clipboard, DPI scaling, and hardware/headless rendering frames.
/// </summary>
public class GlacierWindow : IDisposable
{
    private bool _disposed;
    private bool _isOpen;
    private VisualNode? _rootVisual;

    public string Title { get; set; } = "Glacier Desktop";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 800;
    public float DpiScale { get; private set; } = 1.0f;

    public VisualNode? RootVisual
    {
        get => _rootVisual;
        set
        {
            _rootVisual = value;
            _rootVisual?.InvalidateMeasure();
        }
    }

    public IWindowRenderer Renderer { get; private set; }
    public IWindow? NativeWindow { get; private set; }
    public UiInputRouter InputRouter { get; } = new();
    public IClipboard Clipboard { get; private set; } = new InMemoryClipboard();
    public bool IsOpen => _isOpen;
    public long FrameCount { get; private set; }
    public ulong InputDispatchedCount { get; private set; }

    public event Action? Opened;
    public event Action? Closed;
    public event Action<InputEvent>? InputReceived;
    public event Action<float>? DpiChanged;

    public GlacierWindow(string title = "Glacier Desktop", int width = 1280, int height = 800, IWindowRenderer? renderer = null, IWindow? nativeWindow = null)
    {
        Title = title;
        Width = width;
        Height = height;
        Renderer = renderer ?? new HeadlessWindowRenderer(width, height);
        if (nativeWindow != null)
        {
            AttachNativeWindow(nativeWindow);
        }
    }

    public void AttachNativeWindow(IWindow window)
    {
        NativeWindow = window;
        Clipboard = ClipboardFactory.Create(window);
        if (window is IDpiAwareWindow dpiWin)
        {
            DpiScale = dpiWin.DpiScale;
            dpiWin.DpiChanged += scale =>
            {
                DpiScale = scale;
                if (Renderer is GlacierGraphicsRenderer gr) gr.DpiScale = scale;
                _rootVisual?.InvalidateMeasure();
                DpiChanged?.Invoke(scale);
                RenderFrame();
            };
        }

        NativeWindow.InputReceived += OnNativeInput;
        NativeWindow.Resized += (w, h) =>
        {
            Width = w;
            Height = h;
            if (Renderer is GlacierGraphicsRenderer gr) gr.Resize(w, h);
            _rootVisual?.InvalidateMeasure();
            RenderFrame();
        };
        NativeWindow.Closing += Close;
    }

    private void OnNativeInput(InputEvent e)
    {
        InputDispatchedCount++;
        InputReceived?.Invoke(e);

        if (_rootVisual is null) return;

        bool dirty = false;
        switch (e.Type)
        {
            case InputEventType.MouseMove:
                dirty = InputRouter.HandlePointerMove(_rootVisual, e.X, e.Y, isLeftButtonDown: false);
                break;
            case InputEventType.MouseDown:
                int btn = (e.KeyOrButton == 1 && _rootVisual.HitTest(e.X, e.Y) is UI.Controls.DesktopButton) ? 0 : e.KeyOrButton;
                dirty = InputRouter.HandlePointerDown(_rootVisual, e.X, e.Y, btn);
                break;
            case InputEventType.MouseUp:
                dirty = InputRouter.HandlePointerUp(e.X, e.Y, e.KeyOrButton);
                break;
            case InputEventType.MouseWheel:
                dirty = InputRouter.HandlePointerWheel(_rootVisual, e.X, e.Y, e.Y);
                break;
            case InputEventType.KeyDown:
                dirty = InputRouter.HandleKeyDown(_rootVisual, e.KeyOrButton, InputRouter.CurrentModifiers);
                break;
            case InputEventType.KeyUp:
                dirty = InputRouter.HandleKeyUp(e.KeyOrButton, InputRouter.CurrentModifiers);
                break;
            case InputEventType.TextInput:
                dirty = InputRouter.HandleTextInput(e.KeyOrButton);
                break;
        }

        if (dirty)
        {
            _rootVisual.InvalidateVisual();
        }
    }

    public void PollEvents()
    {
        NativeWindow?.PollEvents();
    }

    public void Show()
    {
        _isOpen = true;
        Opened?.Invoke();
        RenderFrame();
    }

    public void Step(float dt)
    {
        PollEvents();
        FrameCount++;
        RenderFrame();
    }

    public void RenderFrame()
    {
        if (!_isOpen || _rootVisual == null) return;

        Renderer.BeginFrame();
        if (Renderer is GlacierGraphicsRenderer gr)
        {
            gr.RenderTree(_rootVisual, InputRouter.PopupHost, Width, Height);
        }
        else
        {
            Renderer.RenderTree(_rootVisual, Width, Height);
        }
        Renderer.EndFrame();
    }

    public void Close()
    {
        _isOpen = false;
        Closed?.Invoke();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Close();
            NativeWindow?.Dispose();
            Renderer.Dispose();
            _disposed = true;
        }
    }
}
