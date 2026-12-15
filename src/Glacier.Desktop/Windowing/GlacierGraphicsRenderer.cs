namespace Glacier.Desktop.Windowing;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Codecs.Png;
using Glacier.Graphics.Raster;
using Glacier.Desktop.Windowing.Platform;

/// <summary>
/// Unified window renderer backed by <see cref="Glacier.Graphics"/> and optional <see cref="ISwapchain"/> / <see cref="IGpuSwapchain"/> presentation.
/// Supports logical DIP -> physical pixel <see cref="DpiScale"/> sizing and dirty-subtree skip optimization.
/// </summary>
public sealed unsafe class GlacierGraphicsRenderer : IWindowRenderer
{
    private LinearFramebuffer _framebuffer;
    private CpuGraphicsCanvas _canvas;
    private readonly ISwapchain? _swapchain;
    private readonly bool _ownsSwapchain;
    private float _dpiScale = 1.0f;
    private bool _disposed;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public float DpiScale
    {
        get => _dpiScale;
        set => _dpiScale = Math.Clamp(value, 0.5f, 4.0f);
    }

    public long RenderedFrameCount { get; private set; }
    public LinearFramebuffer Framebuffer => _framebuffer;
    public IGraphicsCanvas Canvas => _canvas;
    public ISwapchain? Swapchain => _swapchain;

    public GlacierGraphicsRenderer(int width = 1280, int height = 800, ISwapchain? swapchain = null, bool ownsSwapchain = false)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _framebuffer = new LinearFramebuffer(Width, Height);
        _canvas = new CpuGraphicsCanvas(_framebuffer);
        _swapchain = swapchain;
        _ownsSwapchain = ownsSwapchain;
        if (swapchain is IGpuSwapchain gpu)
        {
            _dpiScale = gpu.DpiScale;
        }
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        if (w == Width && h == Height) return;

        _canvas.Dispose();
        _framebuffer.Dispose();
        Width = w;
        Height = h;
        _framebuffer = new LinearFramebuffer(w, h);
        _canvas = new CpuGraphicsCanvas(_framebuffer);
        _swapchain?.Resize(w, h);
    }

    public void BeginFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _canvas.Clear(Rgba32.Transparent);
    }

    public void RenderTree(VisualNode root, float width, float height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        root.Measure(width, height);
        root.Arrange(new LayoutBox(width, height, 0f, 0f));
        root.Render(_canvas);
        RenderedFrameCount++;
    }

    public void RenderTree(VisualNode root, PopupOverlayHost? overlayHost, float width, float height)
    {
        RenderTree(root, width, height);
        overlayHost?.Render(_canvas, width, height);
    }

    public void EndFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _canvas.Flush();

        if (_swapchain != null && _swapchain.CurrentBackBuffer != IntPtr.Zero && _swapchain.Width == Width && _swapchain.Height == Height)
        {
            ReadOnlySpan<byte> src = _framebuffer.AsByteSpan();
            var dst = new Span<byte>((void*)_swapchain.CurrentBackBuffer, src.Length);
            src.CopyTo(dst);
            _swapchain.Present();
        }
    }

    public byte[] EncodeToPng()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return PngEncoder.Encode(_framebuffer);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            if (_ownsSwapchain)
            {
                _swapchain?.Dispose();
            }
            _canvas.Dispose();
            _framebuffer.Dispose();
            _disposed = true;
        }
    }
}

public static class GlacierDesktopWindowFactory
{
    public static IWindow CreateManagedWindow(string title = "Glacier Desktop", int width = 1280, int height = 800)
    {
        var options = new WindowOptions
        {
            Title = title,
            Width = width,
            Height = height,
            Resizable = true,
            IsVisible = true
        };
        return WindowFactory.CreateWindow(options);
    }

    public static IWindow CreateHeadlessWindow(int width = 1280, int height = 800)
    {
        var options = new WindowOptions
        {
            Title = "Glacier Desktop Headless",
            Width = width,
            Height = height,
            Resizable = false,
            IsVisible = false
        };
        return WindowFactory.CreateHeadless(options);
    }
}
