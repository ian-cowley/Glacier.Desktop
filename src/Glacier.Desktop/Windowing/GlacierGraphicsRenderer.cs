namespace Glacier.Desktop.Windowing;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Codecs.Png;
using Glacier.Graphics.Compute;
using Glacier.Graphics.Raster;
using Glacier.Graphics.Vector;
using Glacier.Desktop.Windowing.Platform;

/// <summary>
/// Unified window renderer backed by <see cref="Glacier.Graphics"/> and optional <see cref="ISwapchain"/> / <see cref="IGpuSwapchain"/> presentation.
/// Supports logical DIP -> physical pixel <see cref="DpiScale"/> sizing and dirty-subtree skip optimization.
/// </summary>
public sealed unsafe class GlacierGraphicsRenderer : IWindowRenderer
{
    private LinearFramebuffer _framebuffer;
    private CpuGraphicsCanvas _canvas;
    private SparseStripRasterizer? _sparseStripRasterizer;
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

    /// <summary>
    /// Gets or sets the software rasterizer backend used by the underlying <see cref="CpuGraphicsCanvas"/>.
    /// Defaults to <see cref="CpuRasterizerMode.ScanlineSimd"/> and is preserved across <see cref="Resize"/>.
    /// </summary>
    public CpuRasterizerMode RasterizerMode
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _canvas.RasterizerMode;
        }
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _canvas.RasterizerMode = value;
        }
    }

    public long RenderedFrameCount { get; private set; }
    public LinearFramebuffer Framebuffer => _framebuffer;
    public IGraphicsCanvas Canvas => _canvas;
    public ISwapchain? Swapchain => _swapchain;

    public GlacierGraphicsRenderer(int width = 1280, int height = 800, ISwapchain? swapchain = null, bool ownsSwapchain = false)
        : this(width, height, swapchain, ownsSwapchain, CpuRasterizerMode.ScanlineSimd)
    {
    }

    public GlacierGraphicsRenderer(int width, int height, CpuRasterizerMode rasterizerMode)
        : this(width, height, null, false, rasterizerMode)
    {
    }

    public GlacierGraphicsRenderer(int width, int height, ISwapchain? swapchain, bool ownsSwapchain, CpuRasterizerMode rasterizerMode)
    {
        ValidateRasterizerMode(rasterizerMode);
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _framebuffer = new LinearFramebuffer(Width, Height);
        _canvas = new CpuGraphicsCanvas(_framebuffer, rasterizerMode);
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

        CpuRasterizerMode currentMode = _canvas.RasterizerMode;
        _canvas.Dispose();
        _framebuffer.Dispose();
        Width = w;
        Height = h;
        _framebuffer = new LinearFramebuffer(w, h);
        _canvas = new CpuGraphicsCanvas(_framebuffer, currentMode);
        _swapchain?.Resize(w, h);
    }

    /// <summary>
    /// Compiles a <see cref="VectorPath"/> into a reusable Vello-style <see cref="SparseStripScene"/>
    /// sized to the current backing framebuffer dimensions.
    /// </summary>
    public SparseStripScene CompileSparseStripScene(
        VectorPath path,
        WindingRule rule = WindingRule.NonZero,
        float flattenTolerance = 0.25f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(path);
        if (!float.IsFinite(flattenTolerance) || flattenTolerance <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(flattenTolerance), flattenTolerance, "Flatten tolerance must be finite and positive.");
        }

        return (_sparseStripRasterizer ??= new SparseStripRasterizer()).BuildScene(
            path,
            Width,
            Height,
            rule,
            flattenTolerance);
    }

    /// <summary>
    /// Executes a precompiled <see cref="SparseStripScene"/> directly onto the backing framebuffer,
    /// reusing the renderer's single <see cref="SparseStripRasterizer"/> instance.
    /// </summary>
    public void RenderSparseStripScene(
        SparseStripScene scene,
        Rgba32 color,
        RectF? clipRect = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(scene);

        (_sparseStripRasterizer ??= new SparseStripRasterizer()).ExecuteScene(
            _framebuffer,
            scene,
            color,
            clipRect);
    }

    private static void ValidateRasterizerMode(CpuRasterizerMode mode)
    {
        if (mode is not (CpuRasterizerMode.ScanlineSimd or CpuRasterizerMode.TileCompute or CpuRasterizerMode.SparseStripRle))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported CPU rasterizer mode.");
        }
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
