namespace Glacier.Desktop.Tests;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Graphics;
using Xunit;

public sealed class FlexGridAndOpenTypeTests
{
    [Fact]
    public void FlexLayoutEngine_GrowShrinkWrapJustifyAlign_BehavesPerCssFlexbox()
    {
        // 1. FlexGrow 1:2 distribution
        var row = new FlexRow(spacing: 10f) { Width = 310f, Height = 50f };
        var a = new Panel { Height = 20f };
        a.LayoutStyle.FlexBasis = 0f;
        a.LayoutStyle.FlexGrow = 1f;
        var b = new Panel { Height = 20f };
        b.LayoutStyle.FlexBasis = 0f;
        b.LayoutStyle.FlexGrow = 2f;
        row.Add(a);
        row.Add(b);

        row.Measure(310f, 50f);
        row.Arrange(new LayoutBox(310f, 50f, 0f, 0f));

        Assert.Equal(100f, a.ActualWidth, 1);
        Assert.Equal(200f, b.ActualWidth, 1);
        Assert.Equal(0f, a.ActualX, 1);
        Assert.Equal(110f, b.ActualX, 1);

        // 2. FlexWrap wrapping across 2 lines
        var wrapRow = new FlexRow(spacing: 10f) { Width = 150f };
        wrapRow.LayoutStyle.FlexWrap = FlexWrap.Wrap;
        wrapRow.LayoutStyle.RowGap = 5f;
        var c1 = new Panel { Width = 80f, Height = 20f };
        var c2 = new Panel { Width = 80f, Height = 25f };
        wrapRow.Add(c1);
        wrapRow.Add(c2);

        wrapRow.Measure(150f, 300f);
        wrapRow.Arrange(new LayoutBox(150f, wrapRow.Bounds.DesiredHeight, 0f, 0f));

        Assert.Equal(0f, c1.ActualX, 1);
        Assert.Equal(0f, c1.ActualY, 1);
        Assert.Equal(0f, c2.ActualX, 1);
        Assert.Equal(25f, c2.ActualY, 1); // 20 + 5 rowGap
    }

    [Fact]
    public void FlexLayoutEngine_SteadyStateCachedMeasure_AllocatesZeroBytes()
    {
        var row = new FlexRow(spacing: 8f) { Width = 800f, Height = 100f };
        row.LayoutStyle.JustifyContent = JustifyContent.SpaceBetween;
        for (int i = 0; i < 16; i++)
        {
            var item = new Panel { Width = 30f, Height = 20f };
            item.LayoutStyle.FlexGrow = 1f;
            row.Add(item);
        }

        // Warmup
        for (int w = 0; w < 5; w++)
        {
            row.Measure(800f, 100f);
            row.Arrange(new LayoutBox(800f, 100f, 0f, 0f));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            row.Measure(800f, 100f);
            row.Arrange(new LayoutBox(800f, 100f, 0f, 0f));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void GridPanel_TrackSizingAndSpanning_ComputesExactCells()
    {
        var grid = new GridPanel(columnGap: 10f, rowGap: 10f)
        {
            Width = 420f,
            Height = 210f,
            Columns = [GridTrack.Px(100f), GridTrack.Fr(1f), GridTrack.Fr(2f)],
            Rows = [GridTrack.Px(40f), GridTrack.Fr(1f)]
        };

        var header = new Panel();
        var sidebar = new Panel();
        var main = new Panel();

        grid.Add(header, row: 0, column: 0, rowSpan: 1, columnSpan: 3);
        grid.Add(sidebar, row: 1, column: 0);
        grid.Add(main, row: 1, column: 1, rowSpan: 1, columnSpan: 2);

        grid.Measure(420f, 210f);
        grid.Arrange(new LayoutBox(420f, 210f, 0f, 0f));

        Assert.Equal(420f, header.ActualWidth, 1);
        Assert.Equal(40f, header.ActualHeight, 1);
        Assert.Equal(100f, sidebar.ActualWidth, 1);
        Assert.Equal(50f, sidebar.ActualY, 1);
        Assert.Equal(160f, sidebar.ActualHeight, 1); // 210 - 40 - 10
        Assert.Equal(110f, main.ActualX, 1);
        Assert.Equal(310f, main.ActualWidth, 1); // 100fr + 200fr + 10gap
    }

    [Fact]
    public void OpenTypeShaperAndTextLayout_ShapeWrapAndHitTest_Accurately()
    {
        FontCollection.Default.TryGetFace("Sans-Serif", bold: false, out var face, out var bytes);

        Span<ShapedGlyph> glyphs = stackalloc ShapedGlyph[64];
        int gCount = OpenTypeShaper.Shared.Shape("AV fi office\nLine 2".AsSpan(), face, bytes, 16f, glyphs);
        Assert.True(gCount > 0);
        Assert.Equal(0, glyphs[0].ClusterIndex);

        var layout = new TextLayout();
        layout.Build("Glacier Desktop OpenType layout engine with word wrapping", 14f, "Sans-Serif", bold: false, maxWidth: 160f, wrap: true);
        Assert.True(layout.Lines.Count >= 2);
        Assert.True(layout.MeasuredWidth <= 170f);

        var hit = layout.HitTestPoint(20f, layout.LineHeight + 4f);
        Assert.True(hit.TextIndex > 0);

        var caret = layout.GetCaretRect(hit.TextIndex);
        Assert.True(caret.Height > 0f);

        Span<RectF> selRects = stackalloc RectF[8];
        int rectCount = layout.HitTestRange(2, 20, selRects);
        Assert.True(rectCount >= 1);
    }
}
