namespace Glacier.Desktop.Tests;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Audio;
using Glacier.Desktop.Grids;
using Glacier.Desktop.Layout;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Win32;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Graphics;
using Glacier.Graphics.Raster;
using Glacier.Polaris;
using Glacier.Polaris.Data;
using Xunit;

public sealed class V2VisualRegressionAndDepthTests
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

    private static Rgba32 SampleCenterPixel(LinearFramebuffer fb, VisualNode node)
    {
        int cx = Math.Clamp((int)MathF.Round(node.ActualX + node.ActualWidth * 0.5f), 0, fb.Width - 1);
        int cy = Math.Clamp((int)MathF.Round(node.ActualY + node.ActualHeight * 0.5f), 0, fb.Height - 1);
        return fb.GetRowSpan(cy)[cx];
    }

    private static void AssertPairwiseNonOverlapping(IReadOnlyList<VisualNode> nodes, float tolerance = 0.25f)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            VisualNode a = nodes[i];
            if (!a.IsVisible) continue;
            for (int j = i + 1; j < nodes.Count; j++)
            {
                VisualNode b = nodes[j];
                if (!b.IsVisible) continue;

                bool separatedX = (a.ActualX + a.ActualWidth <= b.ActualX + tolerance) ||
                                  (b.ActualX + b.ActualWidth <= a.ActualX + tolerance);
                bool separatedY = (a.ActualY + a.ActualHeight <= b.ActualY + tolerance) ||
                                  (b.ActualY + b.ActualHeight <= a.ActualY + tolerance);
                Assert.True(separatedX || separatedY,
                    $"VisualNodes[{i}] ({a.ActualX},{a.ActualY},{a.ActualWidth}x{a.ActualHeight}) and [{j}] ({b.ActualX},{b.ActualY},{b.ActualWidth}x{b.ActualHeight}) overlap.");
            }
        }
    }

    [Fact]
    public void FlexAndGrid_LayoutGeometry_NonOverlap_And_FramebufferRegions_AreExact()
    {
        var grid = new GridPanel(columnGap: 8f, rowGap: 8f)
        {
            Width = 640f,
            Height = 360f,
            Columns = [GridTrack.Px(140f), GridTrack.Fr(1f), GridTrack.Fr(2f)],
            Rows = [GridTrack.Px(48f), GridTrack.Fr(1f)]
        };

        var topBar = new FlexRow(spacing: 6f);
        topBar.LayoutStyle.JustifyContent = JustifyContent.SpaceBetween;
        topBar.LayoutStyle.AlignItems = AlignItems.Center;
        var tileRed = new Panel { Width = 80f, Height = 32f, BackgroundColor = new Color4(220, 40, 40, 255) };
        var tileGreen = new Panel { Width = 80f, Height = 32f, BackgroundColor = new Color4(40, 210, 60, 255) };
        var tileBlue = new Panel { Width = 80f, Height = 32f, BackgroundColor = new Color4(40, 100, 235, 255) };
        topBar.Add(tileRed);
        topBar.Add(tileGreen);
        topBar.Add(tileBlue);

        var sidebar = new Panel { BackgroundColor = new Color4(0, 200, 220, 255) };

        var rightColumn = new FlexColumn(spacing: 8f);
        var cardMagenta = new Panel { BackgroundColor = new Color4(210, 40, 190, 255) };
        cardMagenta.LayoutStyle.FlexBasis = 0f;
        cardMagenta.LayoutStyle.FlexGrow = 1f;
        var cardAmber = new Panel { BackgroundColor = new Color4(235, 165, 20, 255) };
        cardAmber.LayoutStyle.FlexBasis = 0f;
        cardAmber.LayoutStyle.FlexGrow = 2f;
        rightColumn.Add(cardMagenta);
        rightColumn.Add(cardAmber);

        grid.Add(topBar, row: 0, column: 0, rowSpan: 1, columnSpan: 3);
        grid.Add(sidebar, row: 1, column: 0);
        grid.Add(rightColumn, row: 1, column: 1, rowSpan: 1, columnSpan: 2);

        using var renderer = new HeadlessWindowRenderer(640, 360);
        renderer.BeginFrame();
        renderer.RenderTree(grid, 640f, 360f);
        renderer.EndFrame();

        AssertPairwiseNonOverlapping(grid.Children);
        AssertPairwiseNonOverlapping(topBar.Children);
        AssertPairwiseNonOverlapping(rightColumn.Children);

        // Grid geometry checks: row0 height = 48, row1 height = 360 - 48 - 8 = 304; col1..2 width = 640 - 140 - 8 = 492.
        Assert.Equal(640f, topBar.ActualWidth, 1);
        Assert.Equal(48f, topBar.ActualHeight, 1);
        Assert.Equal(140f, sidebar.ActualWidth, 1);
        Assert.Equal(56f, sidebar.ActualY, 1);
        Assert.Equal(304f, sidebar.ActualHeight, 1);
        Assert.Equal(148f, rightColumn.ActualX, 1);
        Assert.Equal(492f, rightColumn.ActualWidth, 1);

        // FlexRow SpaceBetween pins first tile at left=0 and last tile at right=640-80=560.
        Assert.Equal(0f, tileRed.ActualX, 1);
        Assert.Equal(280f, tileGreen.ActualX, 1);
        Assert.Equal(560f, tileBlue.ActualX, 1);

        // FlexColumn 1:2 grow over 304 - 8 = 296 -> ~98.67 and ~197.33.
        Assert.Equal(2f * cardMagenta.ActualHeight, cardAmber.ActualHeight, 0);

        LinearFramebuffer fb = renderer.Framebuffer;
        Rgba32 cRed = SampleCenterPixel(fb, tileRed);
        Rgba32 cGreen = SampleCenterPixel(fb, tileGreen);
        Rgba32 cBlue = SampleCenterPixel(fb, tileBlue);
        Rgba32 cCyan = SampleCenterPixel(fb, sidebar);
        Rgba32 cMagenta = SampleCenterPixel(fb, cardMagenta);
        Rgba32 cAmber = SampleCenterPixel(fb, cardAmber);

        Assert.Equal(new Rgba32(220, 40, 40, 255), cRed);
        Assert.Equal(new Rgba32(40, 210, 60, 255), cGreen);
        Assert.Equal(new Rgba32(40, 100, 235, 255), cBlue);
        Assert.Equal(new Rgba32(0, 200, 220, 255), cCyan);
        Assert.Equal(new Rgba32(210, 40, 190, 255), cMagenta);
        Assert.Equal(new Rgba32(235, 165, 20, 255), cAmber);

        // 8px rowGap corridor between topBar (y=48) and row 1 (y=56) must remain unpainted (alpha == 0).
        int gapPixels = CountPixels(fb, 0, 49, 640, 6, static p => p.A > 0);
        Assert.Equal(0, gapPixels);

        // 8px columnGap corridor between sidebar (x=140) and rightColumn (x=148) must remain unpainted.
        int colGapPixels = CountPixels(fb, 141, 56, 6, 304, static p => p.A > 0);
        Assert.Equal(0, colGapPixels);
    }

    [Fact]
    public void DisplayScaleInfo_And_DpiScaling_PreserveProportionsAndInkCoverage()
    {
        float[] scales = [1.0f, 1.25f, 1.5f, 1.75f, 2.0f];
        foreach (float scale in scales)
        {
            uint dpi = (uint)MathF.Round(96f * scale);
            var info = new DisplayScaleInfo(scale, dpi, dpi, TargetRefreshRateHz: 120, HdrCapable: false, MaxLuminanceNits: 80f);

            int physW = info.ToPhysicalPixels(320f);
            int physH = info.ToPhysicalPixels(160f);
            float roundTripW = info.ToLogicalDips(physW);
            float roundTripH = info.ToLogicalDips(physH);

            Assert.InRange(MathF.Abs(roundTripW - 320f), 0f, 1.0f / scale);
            Assert.InRange(MathF.Abs(roundTripH - 160f), 0f, 1.0f / scale);
            Assert.Equal(1.0f / 120.0f, info.FrameIntervalSeconds, 5);
        }

        // Render the same logical 320x160 card at 1.0x, 1.5x, and 2.0x physical backing sizes
        // and verify filled-area scaling matches scale^2 cleanly.
        int RenderFilledCardPixels(float scale)
        {
            var info = new DisplayScaleInfo(scale, (uint)MathF.Round(96f * scale), (uint)MathF.Round(96f * scale));
            int pw = info.ToPhysicalPixels(320f);
            int ph = info.ToPhysicalPixels(160f);
            int cardW = info.ToPhysicalPixels(200f);
            int cardH = info.ToPhysicalPixels(80f);

            var root = new FlexRow(0f) { Width = pw, Height = ph };
            root.LayoutStyle.JustifyContent = JustifyContent.Center;
            root.LayoutStyle.AlignItems = AlignItems.Center;
            var card = new Panel { Width = cardW, Height = cardH, BackgroundColor = Color4.GlacierBlue };
            root.Add(card);

            using var renderer = new HeadlessWindowRenderer(pw, ph);
            renderer.BeginFrame();
            renderer.RenderTree(root, pw, ph);
            renderer.EndFrame();

            // Verify card remains centered proportionally
            Assert.Equal(pw * 0.5f, card.ActualX + card.ActualWidth * 0.5f, 1.5f);
            Assert.Equal(ph * 0.5f, card.ActualY + card.ActualHeight * 0.5f, 1.5f);

            return CountPixels(renderer.Framebuffer, 0, 0, pw, ph, static p => p.A > 0 && p.B > 200);
        }

        int area10 = RenderFilledCardPixels(1.0f);
        int area15 = RenderFilledCardPixels(1.5f);
        int area20 = RenderFilledCardPixels(2.0f);

        Assert.Equal(200 * 80, area10);
        Assert.InRange((double)area15 / area10, 2.20, 2.30); // 1.5^2 = 2.25
        Assert.InRange((double)area20 / area10, 3.95, 4.05); // 2.0^2 = 4.00
    }

    [Fact]
    public void OpenTypeShaper_And_TextBlock_RenderGlyphInkInsideMeasuredBounds()
    {
        bool hasFace = FontCollection.Default.TryGetFace("Sans-Serif", bold: false, out var face, out var fontBytes);

        Span<ShapedGlyph> glyphs = stackalloc ShapedGlyph[64];
        int count = OpenTypeShaper.Shared.Shape("AV fi office".AsSpan(), face, fontBytes, 20f, glyphs);
        Assert.True(count > 0);

        int prevCluster = -1;
        for (int i = 0; i < count; i++)
        {
            Assert.True(glyphs[i].ClusterIndex > prevCluster, $"ClusterIndex must increase monotonically at glyph {i}.");
            Assert.True(glyphs[i].CodeUnitLength >= 1);
            Assert.True(glyphs[i].AdvanceX > 0f);
            prevCluster = glyphs[i].ClusterIndex;
        }

        // Surrogate pair UTF-16 cluster preservation
        int surCount = OpenTypeShaper.Shared.Shape("A\U0001F680B".AsSpan(), face, fontBytes, 16f, glyphs);
        Assert.Equal(3, surCount);
        Assert.Equal(0, glyphs[0].ClusterIndex);
        Assert.Equal(1, glyphs[0].CodeUnitLength);
        Assert.Equal(1, glyphs[1].ClusterIndex);
        Assert.Equal(2, glyphs[1].CodeUnitLength);
        Assert.Equal(3, glyphs[2].ClusterIndex);

        if (!hasFace)
        {
            return;
        }

        // Render wrapped multi-line TextBlock onto black background and verify ink inside measured line regions
        var tb = new TextBlock("Glacier Desktop OpenType shaping coverage test")
        {
            FontSize = 18f,
            TextColor = Color4.White,
            BackgroundColor = Color4.Black,
            TextWrapping = true,
            Width = 170f,
            Padding = new Thickness(6f)
        };

        using var renderer = new HeadlessWindowRenderer(300, 140);
        renderer.BeginFrame();
        renderer.RenderTree(tb, 300f, 140f);
        renderer.EndFrame();

        Assert.True(tb.ActualHeight >= 45f, $"Expected wrapped multi-line height, got {tb.ActualHeight}");

        int line1Ink = CountPixels(renderer.Framebuffer, 6, 4, 158, 24, static p => p.R > 180 && p.G > 180 && p.B > 180);
        int line2Ink = CountPixels(renderer.Framebuffer, 6, 28, 158, 28, static p => p.R > 180 && p.G > 180 && p.B > 180);
        int bleedRight = CountPixels(renderer.Framebuffer, 178, 0, 120, 140, static p => p.A > 0);

        Assert.True(line1Ink > 20, $"Expected glyph ink on line 1, observed {line1Ink} bright pixels.");
        Assert.True(line2Ink > 20, $"Expected glyph ink on line 2, observed {line2Ink} bright pixels.");
        Assert.Equal(0, bleedRight);
    }

    [Fact]
    public void TextBox_EditingSelectionImeUndoRedo_And_FramebufferVisuals()
    {
        var clipboard = new InMemoryClipboard();
        var tb = new TextBox("Glacier")
        {
            Clipboard = clipboard,
            Width = 260f,
            Height = 36f
        };
        var router = new UiInputRouter();
        router.SetFocus(tb);
        Assert.True(tb.IsFocused);

        using var renderer = new HeadlessWindowRenderer(320, 80);

        // Select all & render: verify SelectionBg highlight pixels and Accent caret bar pixels
        tb.OnKeyDown(0x41, InputModifiers.Control); // Ctrl+A
        Assert.Equal("Glacier", tb.SelectedText);

        renderer.BeginFrame();
        renderer.RenderTree(tb, 320f, 80f);
        renderer.EndFrame();

        int selectionPixels = CountPixels(renderer.Framebuffer, 6, 4, 248, 28,
            static p => p.A > 180 && p.B > p.R + 20 && p.B > 120);
        Assert.True(selectionPixels > 30, $"Expected selection highlight pixels inside TextBox, got {selectionPixels}.");

        var caretBeforeIme = tb.GetCaretScreenRect();
        Assert.NotNull(caretBeforeIme);
        int cx = (int)MathF.Round(caretBeforeIme.Value.X);
        int caretPixels = CountPixels(renderer.Framebuffer, Math.Max(0, cx - 2), 4, 6, 28,
            static p => p.A > 180 && p.B > 180 && p.G > 110 && p.R < 110);
        Assert.True(caretPixels >= 5, $"Expected caret bar pixels near x={cx}, got {caretPixels}.");

        // Clipboard copy + partial Shift+Left selection + Backspace + Undo/Redo
        tb.OnKeyDown(0x43, InputModifiers.Control); // Ctrl+C
        Assert.Equal("Glacier", clipboard.GetText());

        tb.OnKeyDown(0x27, InputModifiers.None); // Right clears selection at end
        tb.OnKeyDown(0x25, InputModifiers.Shift); // Shift+Left selects 'r'
        Assert.Equal("r", tb.SelectedText);
        tb.OnKeyDown(0x08, InputModifiers.None); // Backspace deletes 'r'
        Assert.Equal("Glacie", tb.Text);

        tb.OnKeyDown(0x5A, InputModifiers.Control); // Ctrl+Z
        Assert.Equal("Glacier", tb.Text);
        tb.OnKeyDown(0x59, InputModifiers.Control); // Ctrl+Y
        Assert.Equal("Glacie", tb.Text);

        // IME composition preview advances caret without altering Text until commit
        tb.OnImeComposition("ka", isCommit: false);
        Assert.Equal("Glacie", tb.Text);
        var caretDuringIme = tb.GetCaretScreenRect();
        Assert.NotNull(caretDuringIme);
        Assert.True(caretDuringIme.Value.X > caretBeforeIme.Value.X - 20f);

        tb.OnImeComposition("!", isCommit: true);
        Assert.Equal("Glacie!", tb.Text);

        // Password mode suppresses Ctrl+C clipboard leak
        clipboard.SetText("clean");
        tb.IsPassword = true;
        tb.SelectAll();
        tb.OnKeyDown(0x43, InputModifiers.Control);
        Assert.Equal("clean", clipboard.GetText());
    }

    [Fact]
    public void ScrollView_ClipsTallContent_StrictlyInsideViewportBounds()
    {
        var scroll = new ScrollView
        {
            Width = 200f,
            Height = 120f,
            BackgroundColor = Color4.Black
        };

        var tallContent = new Panel { Width = 180f, Height = 400f, BackgroundColor = new Color4(20, 20, 20, 255) };
        var topBand = new Panel { Width = 180f, Height = 40f, BackgroundColor = new Color4(230, 35, 35, 255) };
        var midBand = new Panel { Width = 180f, Height = 60f, Margin = new Thickness(0f, 150f, 0f, 0f), BackgroundColor = new Color4(30, 215, 70, 255) };
        var bottomBand = new Panel { Width = 180f, Height = 60f, Margin = new Thickness(0f, 340f, 0f, 0f), BackgroundColor = new Color4(30, 90, 240, 255) };
        tallContent.Add(topBand);
        tallContent.Add(midBand);
        tallContent.Add(bottomBand);
        scroll.Content = tallContent;

        // Place ScrollView inside a 300x260 canvas so any clipping failure bleeds into empty outer margin
        var host = new Panel { Width = 300f, Height = 260f };
        host.Add(scroll);

        using var renderer = new HeadlessWindowRenderer(300, 260);
        renderer.BeginFrame();
        renderer.RenderTree(host, 300f, 260f);
        renderer.EndFrame();

        // Top red band visible at scroll Y=0; middle green band is clipped out; outside 200x120 is untouched.
        int redVisible0 = CountPixels(renderer.Framebuffer, 10, 5, 160, 30, static p => p.R > 200 && p.G < 60 && p.B < 60);
        int greenVisible0 = CountPixels(renderer.Framebuffer, 10, 0, 160, 120, static p => p.G > 190 && p.R < 60);
        int bleedBelow = CountPixels(renderer.Framebuffer, 0, 124, 300, 136, static p => p.A > 0);
        int bleedRight = CountPixels(renderer.Framebuffer, 204, 0, 96, 260, static p => p.A > 0);

        Assert.True(redVisible0 > 1000, $"Expected top red band in viewport, got {redVisible0} pixels.");
        Assert.Equal(0, greenVisible0);
        Assert.Equal(0, bleedBelow);
        Assert.Equal(0, bleedRight);

        // Scroll down 150px: green middle band enters viewport, red band scrolls above clip rect
        scroll.ScrollBy(0f, 150f);
        renderer.BeginFrame();
        renderer.RenderTree(host, 300f, 260f);
        renderer.EndFrame();

        int redVisible150 = CountPixels(renderer.Framebuffer, 10, 0, 160, 120, static p => p.R > 200 && p.G < 60 && p.B < 60);
        int greenVisible150 = CountPixels(renderer.Framebuffer, 10, 5, 160, 50, static p => p.G > 190 && p.R < 60);
        int bleedBelow150 = CountPixels(renderer.Framebuffer, 0, 124, 300, 136, static p => p.A > 0);

        Assert.Equal(0, redVisible150);
        Assert.True(greenVisible150 > 1000, $"Expected green band after ScrollBy(0, 150), got {greenVisible150} pixels.");
        Assert.Equal(0, bleedBelow150);
    }

    [Fact]
    public void VirtualDataGrid_SortColumnResizeHorizontalScroll_And_FramebufferRegions()
    {
        var idCol = new Int32Series("Id", 60);
        var scoreCol = new Float64Series("Score", 60);
        for (int i = 0; i < 60; i++)
        {
            idCol[i] = i;
            scoreCol[i] = i * 1.5;
        }
        var df = new DataFrame([idCol, scoreCol]);
        var clipboard = new InMemoryClipboard();

        using var grid = new VirtualDataGrid
        {
            SourceDataFrame = df,
            Clipboard = clipboard,
            Width = 400f,
            Height = 200f
        };

        using var renderer = new HeadlessWindowRenderer(440, 240);
        renderer.BeginFrame();
        renderer.RenderTree(grid, 440f, 240f);
        renderer.EndFrame();

        int headerPixels = CountPixels(renderer.Framebuffer, 10, 4, 360, 24, static p => p.A > 0);
        int bodyPixels = CountPixels(renderer.Framebuffer, 10, 36, 360, 150, static p => p.A > 0);
        int outsideBleed = CountPixels(renderer.Framebuffer, 404, 0, 36, 240, static p => p.A > 0) +
                           CountPixels(renderer.Framebuffer, 0, 204, 440, 36, static p => p.A > 0);

        Assert.True(headerPixels > 1000);
        Assert.True(bodyPixels > 1000);
        Assert.Equal(0, outsideBleed);

        byte[] unsortedPng = renderer.EncodeToPng();

        // Click header column 0 to sort ascending, click again to flip descending
        Assert.True(grid.HandleMouseDown(40f, 16f));
        Assert.Equal(0, grid.SortColumnIndex);
        Assert.False(grid.SortDescending);

        Assert.True(grid.HandleMouseDown(40f, 16f));
        Assert.True(grid.SortDescending);

        // Select row 0 and copy via Ctrl+C -> row 0 must resolve to Id == 59
        Assert.True(grid.HandleMouseDown(40f, grid.HeaderHeight + 10f));
        Assert.Equal(0L, grid.SelectedRowIndex);
        Assert.True(grid.OnKeyDown(0x43, InputModifiers.Control));
        Assert.StartsWith("59\t", clipboard.GetText());

        // Drag divider of column 0 wider to 360f
        float div0X = grid.ColumnWidths[0];
        Assert.Equal(CursorKind.SizeWE, grid.GetPreferredCursor(div0X, 16f));
        Assert.True(grid.HandleMouseDown(div0X, 16f));
        Assert.True(grid.HandleMouseMove(360f, 16f, isMouseDown: true));
        grid.HandleMouseUp();

        Assert.Equal(360f, grid.ColumnWidths[0], 1);
        Assert.True(grid.MaxScrollOffsetX > 100f);
        grid.ScrollHorizontalBy(80f);
        Assert.Equal(80f, grid.ScrollOffsetX, 1);

        renderer.BeginFrame();
        renderer.RenderTree(grid, 440f, 240f);
        renderer.EndFrame();

        byte[] sortedAndResizedPng = renderer.EncodeToPng();
        Assert.False(unsortedPng.AsSpan().SequenceEqual(sortedAndResizedPng));
    }

    [Fact]
    public void InteractiveControls_TabControlSplitViewComboBoxSlider_RenderExpectedVisualRegions()
    {
        using var renderer = new HeadlessWindowRenderer(400, 240);

        // 1. TabControl: switch active tab and verify content framebuffer flip
        var tabs = new TabControl { Width = 320f, Height = 180f };
        var redTab = new Panel { BackgroundColor = new Color4(215, 35, 35, 255) };
        var cyanTab = new Panel { BackgroundColor = new Color4(20, 200, 215, 255) };
        tabs.AddTab("Alpha", redTab, canClose: true);
        tabs.AddTab("Beta", cyanTab, canClose: true);

        renderer.BeginFrame();
        renderer.RenderTree(tabs, 320f, 180f);
        renderer.EndFrame();
        Rgba32 tab0Color = SampleCenterPixel(renderer.Framebuffer, redTab);
        Assert.Equal(new Rgba32(215, 35, 35, 255), tab0Color);

        // Click second tab header (past "Alpha" tab width)
        float tab0Width = FontCache.Get(12f).MeasureText("Alpha".AsSpan()) + 38f;
        Assert.True(tabs.OnPointerDown(4f + tab0Width + 14f, 16f, 0));
        Assert.Equal(1, tabs.SelectedIndex);

        renderer.BeginFrame();
        renderer.RenderTree(tabs, 320f, 180f);
        renderer.EndFrame();
        Rgba32 tab1Color = SampleCenterPixel(renderer.Framebuffer, cyanTab);
        Assert.Equal(new Rgba32(20, 200, 215, 255), tab1Color);

        Assert.True(tabs.CloseTab(1));
        Assert.Equal(0, tabs.SelectedIndex);

        // 2. SplitView: drag splitter and verify pane region swap
        var split = new SplitView
        {
            Width = 400f,
            Height = 120f,
            Orientation = SplitOrientation.Horizontal,
            SplitRatio = 0.25f,
            FirstPane = new Panel { BackgroundColor = new Color4(30, 195, 75, 255) },
            SecondPane = new Panel { BackgroundColor = new Color4(35, 95, 225, 255) }
        };

        renderer.BeginFrame();
        renderer.RenderTree(split, 400f, 120f);
        renderer.EndFrame();
        Assert.Equal(new Rgba32(30, 195, 75, 255), renderer.Framebuffer.GetRowSpan(60)[20]);
        Assert.Equal(new Rgba32(35, 95, 225, 255), renderer.Framebuffer.GetRowSpan(60)[200]);

        float splitterX = split.FirstPane!.ActualWidth + 2f;
        Assert.True(split.OnPointerDown(splitterX, 60f, 0));
        Assert.True(split.OnPointerMove(300f, 60f, isLeftButtonDown: true));
        Assert.True(split.OnPointerUp(300f, 60f, 0));

        renderer.BeginFrame();
        renderer.RenderTree(split, 400f, 120f);
        renderer.EndFrame();
        Assert.Equal(new Rgba32(30, 195, 75, 255), renderer.Framebuffer.GetRowSpan(60)[200]);

        // 3. ComboBox + PopupOverlayHost overlay visibility
        var popupHost = new PopupOverlayHost();
        var comboHost = new Panel { Width = 320f, Height = 240f };
        var combo = new ComboBox { PopupHost = popupHost, Width = 180f, Height = 32f, Margin = new Thickness(20f, 20f, 0f, 0f) };
        combo.Items.Add("Direct3D 12");
        combo.Items.Add("Vulkan");
        comboHost.Add(combo);

        using var comboRenderer = new GlacierGraphicsRenderer(320, 240);
        comboRenderer.BeginFrame();
        comboRenderer.RenderTree(comboHost, popupHost, 320f, 240f);
        comboRenderer.EndFrame();
        Assert.Equal(0, CountPixels(comboRenderer.Framebuffer, 25, 60, 150, 50, static p => p.A > 0));

        Assert.True(combo.OnPointerDown(40f, 36f, 0));
        Assert.True(combo.IsOpen);
        comboRenderer.BeginFrame();
        comboRenderer.RenderTree(comboHost, popupHost, 320f, 240f);
        comboRenderer.EndFrame();
        Assert.True(CountPixels(comboRenderer.Framebuffer, 25, 60, 150, 50, static p => p.A > 0) > 1000);

        ComboDropDownOverlay drop = combo.EnsureDropDown();
        Assert.True(drop.OnPointerDown(30f, drop.ActualY + 36f, 0));
        Assert.Equal(1, combo.SelectedIndex);
        Assert.False(combo.IsOpen);

        comboRenderer.BeginFrame();
        comboRenderer.RenderTree(comboHost, popupHost, 320f, 240f);
        comboRenderer.EndFrame();
        Assert.Equal(0, CountPixels(comboRenderer.Framebuffer, 25, 60, 150, 50, static p => p.A > 0));

        // 4. Slider: track center pixel flips from Border to Accent when Value increases from 10 to 90
        var slider = new Slider(0, 100, 10) { Width = 200f, Height = 30f };
        renderer.BeginFrame();
        renderer.RenderTree(slider, 200f, 30f);
        renderer.EndFrame();
        Rgba32 midLow = renderer.Framebuffer.GetRowSpan(15)[100];
        Assert.Equal(GlacierTheme.Border.ToRgba32(), midLow);

        slider.Value = 90;
        renderer.BeginFrame();
        renderer.RenderTree(slider, 200f, 30f);
        renderer.EndFrame();
        Rgba32 midHigh = renderer.Framebuffer.GetRowSpan(15)[100];
        Assert.Equal(GlacierTheme.Accent.ToRgba32(), midHigh);
    }

    [Fact]
    public void HotPaths_SteadyState_AllocateZeroBytes()
    {
        // 1. GridPanel + FlexRow cached Measure & Arrange
        var grid = new GridPanel(columnGap: 8f, rowGap: 8f)
        {
            Width = 800f,
            Height = 200f,
            Columns = [GridTrack.Px(120f), GridTrack.Fr(1f), GridTrack.Fr(2f)],
            Rows = [GridTrack.Px(40f), GridTrack.Fr(1f)]
        };
        var row = new FlexRow(spacing: 6f);
        for (int i = 0; i < 8; i++)
        {
            var p = new Panel { Width = 40f, Height = 24f };
            p.LayoutStyle.FlexGrow = 1f;
            row.Add(p);
        }
        grid.Add(row, 0, 0, 1, 3);
        grid.Add(new Panel(), 1, 0);
        grid.Add(new Panel(), 1, 1, 1, 2);

        for (int w = 0; w < 5; w++)
        {
            grid.Measure(800f, 200f);
            grid.Arrange(new LayoutBox(800f, 200f, 0f, 0f));
        }

        long beforeLayout = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            grid.Measure(800f, 200f);
            grid.Arrange(new LayoutBox(800f, 200f, 0f, 0f));
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeLayout);

        // 2. LayoutKernels.ArrangeHorizontalRowSoA
        float[] widths = new float[1024];
        float[] actualXs = new float[1024];
        Array.Fill(widths, 24f);
        LayoutKernels.ArrangeHorizontalRowSoA(widths, actualXs, 0f, 4f);

        long beforeSimd = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            LayoutKernels.ArrangeHorizontalRowSoA(widths, actualXs, 0f, 4f);
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeSimd);

        // 3. OpenTypeShaper.Shared.Shape into stackalloc span
        FontCollection.Default.TryGetFace("Sans-Serif", bold: false, out var face, out var fontBytes);
        Span<ShapedGlyph> glyphs = stackalloc ShapedGlyph[64];
        ReadOnlySpan<char> sample = "AV fi office telemetry 120 FPS".AsSpan();
        OpenTypeShaper.Shared.Shape(sample, face, fontBytes, 14f, glyphs);

        long beforeShape = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            OpenTypeShaper.Shared.Shape(sample, face, fontBytes, 14f, glyphs);
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeShape);

        // 4. SpscAudioRingBuffer lock-free audio steady state
        var ring = new SpscAudioRingBuffer(4096);
        float[] src = new float[128];
        Span<float> dst = stackalloc float[128];
        ring.TryWrite(src);
        ring.Read(dst);

        long beforeAudio = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            ring.TryWrite(src);
            ring.Read(dst);
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeAudio);
    }

    [Fact]
    [Trait("Hardware", "Gpu")]
    public void GpuSwapchain_GlacierGraphicsRenderer_PresentsRealHardwareFrames()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var win = new Win32Window(new WindowOptions
        {
            Title = "V2GpuVisualProbe",
            Width = 320,
            Height = 200,
            IsVisible = false,
            EnableRawInput = false,
            UseDirectComposition = true
        });

        var desc = new SwapchainDescription(
            320,
            200,
            BufferCount: 2,
            EnableHdr: false,
            LowLatencyWaitable: true,
            UseDirectComposition: true,
            DpiScale: win.DpiScale);

        using var swapchain = (D3D12Swapchain)win.CreateSwapchain(desc);
        using var renderer = new GlacierGraphicsRenderer(320, 200, swapchain, ownsSwapchain: false);

        var root = new Panel { Width = 320f, Height = 200f, BackgroundColor = Color4.DarkBackground };
        root.Add(new DesktopButton("GPU Present") { Width = 140f, Height = 36f, BackgroundColor = Color4.GlacierBlue });

        renderer.BeginFrame();
        renderer.RenderTree(root, 320f, 200f);
        renderer.EndFrame();

        Assert.Equal(1UL, swapchain.PresentCount);
        Assert.True(renderer.Framebuffer.GetRowSpan(18)[40].A > 0);

        // Exercise zero-copy native target flip + dirty-rectangle partial Present1
        Assert.True(swapchain.AcquireNativeTarget(out SwapchainNativeTarget target0));
        Assert.Equal(SwapchainBackend.Direct3D12, target0.Backend);
        swapchain.PresentNativeTarget(vsync: false);

        Assert.True(swapchain.AcquireNativeTarget(out _));
        Span<RectI> dirty = [new RectI(0, 0, 140, 36)];
        swapchain.PresentNativeTarget(vsync: false, dirtyRects: dirty);
        Assert.Equal(3UL, swapchain.PresentCount);
    }
}
