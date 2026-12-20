namespace Glacier.Desktop.Tests;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Compute;
using Glacier.Graphics.Raster;
using Glacier.Graphics.Vector;
using Xunit;

public sealed class SparseStripDesktopIntegrationTests
{
    private static int CountPixels(LinearFramebuffer fb, int x, int y, int w, int h, Func<Rgba32, bool> predicate)
    {
        int x0 = Math.Clamp(x, 0, fb.Width);
        int y0 = Math.Clamp(y, 0, fb.Height);
        int x1 = Math.Clamp(x + w, 0, fb.Width);
        int y1 = Math.Clamp(y + h, 0, fb.Height);

        int count = 0;
        for (int row = y0; row < y1; row++)
        {
            Span<Rgba32> span = fb.GetRowSpan(row);
            for (int col = x0; col < x1; col++)
            {
                if (predicate(span[col]))
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static (int Pr, int Pg, int Pb, int Pa) ToPremultiplied(Rgba32 c)
    {
        float a = c.A / 255f;
        return (
            (int)MathF.Round(c.R * a),
            (int)MathF.Round(c.G * a),
            (int)MathF.Round(c.B * a),
            c.A);
    }

    private static VisualNode BuildRepresentativeUiTree()
    {
        var root = new Panel
        {
            Width = 480f,
            Height = 320f,
            BackgroundColor = new Color4(22, 26, 36, 255)
        };

        var headerCard = new Panel
        {
            Width = 440f,
            Height = 72f,
            Margin = new Thickness(20f, 16f, 0f, 0f),
            BackgroundColor = new Color4(36, 44, 62, 255),
            Padding = new Thickness(12f, 12f, 12f, 12f)
        };

        var headerRow = new FlexRow(spacing: 12f);
        headerRow.Add(new DesktopButton("Apply")
        {
            Width = 96f,
            Height = 36f,
            BackgroundColor = new Color4(46, 128, 232, 255),
            TextColor = Color4.White
        });
        headerRow.Add(new DesktopButton("Cancel")
        {
            Width = 96f,
            Height = 36f,
            BackgroundColor = new Color4(74, 84, 104, 255),
            TextColor = Color4.White
        });
        headerRow.Add(new TextBox("Sparse")
        {
            Width = 104f,
            Height = 36f
        });
        headerRow.Add(new TextBlock("RLE")
        {
            FontSize = 16f,
            TextColor = new Color4(232, 238, 248, 255),
            Width = 60f
        });
        headerCard.Add(headerRow);
        root.Add(headerCard);

        var scroll = new ScrollView
        {
            Width = 440f,
            Height = 180f,
            Margin = new Thickness(20f, 108f, 0f, 0f),
            BackgroundColor = new Color4(30, 35, 48, 255)
        };

        var tallContent = new Panel
        {
            Width = 420f,
            Height = 340f,
            BackgroundColor = new Color4(30, 35, 48, 255)
        };
        tallContent.Add(new Panel
        {
            Width = 380f,
            Height = 64f,
            Margin = new Thickness(16f, 16f, 0f, 0f),
            BackgroundColor = new Color4(52, 168, 122, 255)
        });
        tallContent.Add(new Panel
        {
            Width = 380f,
            Height = 64f,
            Margin = new Thickness(16f, 96f, 0f, 0f),
            BackgroundColor = new Color4(220, 148, 42, 255)
        });
        // Below viewport height (180px): must be clipped strictly inside ScrollView.
        tallContent.Add(new Panel
        {
            Width = 380f,
            Height = 80f,
            Margin = new Thickness(16f, 220f, 0f, 0f),
            BackgroundColor = new Color4(228, 40, 96, 255)
        });
        scroll.Content = tallContent;
        root.Add(scroll);

        return root;
    }

    [Fact]
    public void DefaultRasterizerMode_IsScanlineSimd_AndSwitchingAcrossAllModesWorks()
    {
        using var renderer = new GlacierGraphicsRenderer(320, 200);
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, renderer.RasterizerMode);
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, ((CpuGraphicsCanvas)renderer.Canvas).RasterizerMode);

        using var headless = new HeadlessWindowRenderer(320, 200);
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, headless.RasterizerMode);
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, ((CpuGraphicsCanvas)headless.Canvas).RasterizerMode);

        // Explicit constructor overloads
        using var explicitRenderer = new GlacierGraphicsRenderer(320, 200, CpuRasterizerMode.SparseStripRle);
        Assert.Equal(CpuRasterizerMode.SparseStripRle, explicitRenderer.RasterizerMode);

        using var explicitSwapchainRenderer = new GlacierGraphicsRenderer(320, 200, swapchain: null, ownsSwapchain: false, CpuRasterizerMode.TileCompute);
        Assert.Equal(CpuRasterizerMode.TileCompute, explicitSwapchainRenderer.RasterizerMode);

        using var explicitHeadless = new HeadlessWindowRenderer(320, 200, CpuRasterizerMode.SparseStripRle);
        Assert.Equal(CpuRasterizerMode.SparseStripRle, explicitHeadless.RasterizerMode);

        // Switch dynamically across all three modes and render a visual tree in each.
        CpuRasterizerMode[] modes =
        [
            CpuRasterizerMode.ScanlineSimd,
            CpuRasterizerMode.TileCompute,
            CpuRasterizerMode.SparseStripRle
        ];

        foreach (CpuRasterizerMode mode in modes)
        {
            renderer.RasterizerMode = mode;
            Assert.Equal(mode, renderer.RasterizerMode);
            Assert.Equal(mode, ((CpuGraphicsCanvas)renderer.Canvas).RasterizerMode);

            headless.RasterizerMode = mode;
            Assert.Equal(mode, headless.RasterizerMode);

            var card = new Panel
            {
                Width = 180f,
                Height = 96f,
                Margin = new Thickness(24f, 24f, 0f, 0f),
                BackgroundColor = new Color4(44, 118, 214, 255)
            };
            card.Add(new DesktopButton("OK")
            {
                Width = 80f,
                Height = 32f,
                Margin = new Thickness(12f, 12f, 0f, 0f),
                BackgroundColor = new Color4(44, 118, 214, 255)
            });

            renderer.BeginFrame();
            renderer.RenderTree(card, 320f, 200f);
            renderer.EndFrame();

            Rgba32 center = renderer.Framebuffer.GetRowSpan(72)[114];
            Assert.Equal(new Rgba32(44, 118, 214, 255), center);

            headless.BeginFrame();
            headless.RenderTree(card, 320f, 200f);
            headless.EndFrame();

            Assert.Equal(new Rgba32(44, 118, 214, 255), headless.Framebuffer.GetRowSpan(72)[114]);
        }
    }

    [Fact]
    public void Resize_PreservesRasterizerMode_And_DpiScale()
    {
        using var renderer = new GlacierGraphicsRenderer(320, 200, CpuRasterizerMode.SparseStripRle)
        {
            DpiScale = 1.75f
        };

        // No-op resize keeps mode and DPI intact.
        renderer.Resize(320, 200);
        Assert.Equal(CpuRasterizerMode.SparseStripRle, renderer.RasterizerMode);
        Assert.Equal(1.75f, renderer.DpiScale, 4);

        // Actual resize recreates framebuffer/canvas and must preserve mode and DPI.
        renderer.Resize(640, 360);
        Assert.Equal(640, renderer.Width);
        Assert.Equal(360, renderer.Height);
        Assert.Equal(CpuRasterizerMode.SparseStripRle, renderer.RasterizerMode);
        Assert.Equal(CpuRasterizerMode.SparseStripRle, ((CpuGraphicsCanvas)renderer.Canvas).RasterizerMode);
        Assert.Equal(1.75f, renderer.DpiScale, 4);

        // Switching to TileCompute and resizing again also preserves it.
        renderer.RasterizerMode = CpuRasterizerMode.TileCompute;
        renderer.Resize(400, 240);
        Assert.Equal(CpuRasterizerMode.TileCompute, renderer.RasterizerMode);
        Assert.Equal(CpuRasterizerMode.TileCompute, ((CpuGraphicsCanvas)renderer.Canvas).RasterizerMode);
        Assert.Equal(1.75f, renderer.DpiScale, 4);
    }

    [Fact]
    public void HeadlessVisualParity_ScanlineSimd_Vs_SparseStripRle_MatchesWithinPremultipliedTolerance()
    {
        const int width = 480;
        const int height = 320;

        using var scanline = new HeadlessWindowRenderer(width, height, CpuRasterizerMode.ScanlineSimd);
        using var sparse = new HeadlessWindowRenderer(width, height, CpuRasterizerMode.SparseStripRle);

        VisualNode treeA = BuildRepresentativeUiTree();
        VisualNode treeB = BuildRepresentativeUiTree();

        scanline.BeginFrame();
        scanline.RenderTree(treeA, width, height);
        scanline.EndFrame();

        sparse.BeginFrame();
        sparse.RenderTree(treeB, width, height);
        sparse.EndFrame();

        // Ensure neither frame is blank.
        int nonZeroScanline = CountPixels(scanline.Framebuffer, 0, 0, width, height, static p => p.A > 0);
        int nonZeroSparse = CountPixels(sparse.Framebuffer, 0, 0, width, height, static p => p.A > 0);
        Assert.Equal(width * height, nonZeroScanline);
        Assert.Equal(width * height, nonZeroSparse);

        // Clipped magenta panel (228, 40, 96) below ScrollView viewport must NOT bleed in either mode.
        Assert.Equal(0, CountPixels(scanline.Framebuffer, 0, 290, width, 30, static p => p.R > 190 && p.G < 80 && p.B > 70));
        Assert.Equal(0, CountPixels(sparse.Framebuffer, 0, 290, width, 30, static p => p.R > 190 && p.G < 80 && p.B > 70));

        int totalPixels = width * height;
        int maxPremulChannelDiff = 0;
        int pixelsOutsideTolerance = 0;
        int firstDiffX = -1, firstDiffY = -1;
        Rgba32 firstA = default, firstB = default;
        int worstX = -1, worstY = -1;
        Rgba32 worstA = default, worstB = default;
        const int perChannelTolerance = 2;

        for (int y = 0; y < height; y++)
        {
            Span<Rgba32> rowA = scanline.Framebuffer.GetRowSpan(y);
            Span<Rgba32> rowB = sparse.Framebuffer.GetRowSpan(y);
            for (int x = 0; x < width; x++)
            {
                var (ar, ag, ab, aa) = ToPremultiplied(rowA[x]);
                var (br, bg, bb, ba) = ToPremultiplied(rowB[x]);

                int dr = Math.Abs(ar - br);
                int dg = Math.Abs(ag - bg);
                int db = Math.Abs(ab - bb);
                int da = Math.Abs(aa - ba);
                int maxD = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
                if (maxD > maxPremulChannelDiff)
                {
                    maxPremulChannelDiff = maxD;
                    worstX = x;
                    worstY = y;
                    worstA = rowA[x];
                    worstB = rowB[x];
                }
                if (maxD > perChannelTolerance)
                {
                    if (firstDiffX < 0)
                    {
                        firstDiffX = x;
                        firstDiffY = y;
                        firstA = rowA[x];
                        firstB = rowB[x];
                    }
                    pixelsOutsideTolerance++;
                }
            }
        }

        double outsideFraction = pixelsOutsideTolerance / (double)totalPixels;
        Assert.True(maxPremulChannelDiff <= 4,
            $"Max premultiplied RGBA diff was {maxPremulChannelDiff} at ({worstX},{worstY}) A={worstA} B={worstB}; outside={pixelsOutsideTolerance}/{totalPixels} ({outsideFraction:P4}), first=({firstDiffX},{firstDiffY}) A={firstA} B={firstB}.");
        Assert.True(outsideFraction < 0.001,
            $"Too many pixels ({pixelsOutsideTolerance}/{totalPixels}, {outsideFraction:P4}) exceeded ±{perChannelTolerance} premultiplied tolerance.");
    }

    [Fact]
    public void CompileAndRenderSparseStripScene_AchievesSolidCompression_RespectsClip_AndZeroAllocSteadyState()
    {
        using var renderer = new GlacierGraphicsRenderer(512, 512, CpuRasterizerMode.SparseStripRle);

        // Large rectangle with a solid interior should compress far better than dense RGBA32.
        var rectPath = new VectorPath();
        rectPath.AddRect(40f, 40f, 420f, 360f);

        SparseStripScene scene = renderer.CompileSparseStripScene(rectPath);
        Assert.True(scene.Metrics.SolidRunCount > 0, "Expected solid-interior RLE runs for large rectangle.");
        Assert.True(scene.Metrics.DenseToSparseByteRatio > 5.0,
            $"Expected DenseToSparseByteRatio > 5.0, got {scene.Metrics.DenseToSparseByteRatio:F2}.");

        // Unclipped render paints exact interior color and leaves exterior transparent.
        var fillColor = new Rgba32(28, 144, 232, 255);
        renderer.BeginFrame();
        renderer.RenderSparseStripScene(scene, fillColor);
        renderer.EndFrame();

        Assert.Equal(fillColor, renderer.Framebuffer.GetRowSpan(200)[250]);
        Assert.Equal(Rgba32.Transparent, renderer.Framebuffer.GetRowSpan(10)[10]);
        Assert.Equal(Rgba32.Transparent, renderer.Framebuffer.GetRowSpan(450)[450]);

        // Clipped render strictly confines pixels inside clipRect.
        var clip = new RectF(100f, 100f, 120f, 80f);
        renderer.BeginFrame();
        renderer.RenderSparseStripScene(scene, new Rgba32(220, 64, 48, 255), clip);
        renderer.EndFrame();

        Assert.Equal(new Rgba32(220, 64, 48, 255), renderer.Framebuffer.GetRowSpan(140)[160]);
        Assert.Equal(0, CountPixels(renderer.Framebuffer, 0, 0, 512, 99, static p => p.A > 0));
        Assert.Equal(0, CountPixels(renderer.Framebuffer, 0, 181, 512, 331, static p => p.A > 0));
        Assert.Equal(0, CountPixels(renderer.Framebuffer, 0, 0, 99, 512, static p => p.A > 0));
        Assert.Equal(0, CountPixels(renderer.Framebuffer, 221, 0, 291, 512, static p => p.A > 0));

        // EvenOdd winding rule punches a transparent hole through concentric squares.
        var donut = new VectorPath();
        donut.AddRect(60f, 60f, 200f, 200f);
        donut.AddRect(110f, 110f, 100f, 100f);
        SparseStripScene donutScene = renderer.CompileSparseStripScene(donut, WindingRule.EvenOdd);
        renderer.BeginFrame();
        renderer.RenderSparseStripScene(donutScene, new Rgba32(40, 200, 120, 255));
        renderer.EndFrame();

        Assert.Equal(new Rgba32(40, 200, 120, 255), renderer.Framebuffer.GetRowSpan(80)[80]);
        Assert.Equal(Rgba32.Transparent, renderer.Framebuffer.GetRowSpan(160)[160]);

        // Steady-state RenderSparseStripScene execution allocates 0 bytes (reuses single rasterizer).
        renderer.BeginFrame();
        renderer.RenderSparseStripScene(scene, fillColor);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            renderer.RenderSparseStripScene(scene, fillColor, clip);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void Guards_ValidateNulls_InvalidEnums_InvalidTolerance_And_DisposedState()
    {
        // Invalid enum values rejected on constructors.
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlacierGraphicsRenderer(128, 128, (CpuRasterizerMode)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlacierGraphicsRenderer(128, 128, null, false, (CpuRasterizerMode)(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessWindowRenderer(128, 128, (CpuRasterizerMode)42));

        using var renderer = new GlacierGraphicsRenderer(128, 128);
        using var headless = new HeadlessWindowRenderer(128, 128);

        // Invalid enum values rejected on setters.
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.RasterizerMode = (CpuRasterizerMode)99);
        Assert.Throws<ArgumentOutOfRangeException>(() => headless.RasterizerMode = (CpuRasterizerMode)(-5));
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, renderer.RasterizerMode);
        Assert.Equal(CpuRasterizerMode.ScanlineSimd, headless.RasterizerMode);

        // Null guards & invalid tolerance/winding rule guards.
        var path = new VectorPath();
        path.AddRect(10f, 10f, 40f, 40f);
        Assert.Throws<ArgumentNullException>(() => renderer.CompileSparseStripScene(null!));
        Assert.Throws<ArgumentNullException>(() => renderer.RenderSparseStripScene(null!, Rgba32.White));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CompileSparseStripScene(path, WindingRule.NonZero, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CompileSparseStripScene(path, WindingRule.NonZero, -0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CompileSparseStripScene(path, WindingRule.NonZero, float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CompileSparseStripScene(path, WindingRule.NonZero, float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CompileSparseStripScene(path, (WindingRule)99));

        SparseStripScene validScene = renderer.CompileSparseStripScene(path);

        // Disposed guards across all new APIs.
        renderer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = renderer.RasterizerMode);
        Assert.Throws<ObjectDisposedException>(() => renderer.RasterizerMode = CpuRasterizerMode.SparseStripRle);
        Assert.Throws<ObjectDisposedException>(() => renderer.CompileSparseStripScene(path));
        Assert.Throws<ObjectDisposedException>(() => renderer.RenderSparseStripScene(validScene, Rgba32.White));

        headless.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = headless.RasterizerMode);
        Assert.Throws<ObjectDisposedException>(() => headless.RasterizerMode = CpuRasterizerMode.TileCompute);
    }
}
