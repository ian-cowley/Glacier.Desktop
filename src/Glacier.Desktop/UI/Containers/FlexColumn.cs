namespace Glacier.Desktop.UI.Containers;

using System;
using System.Buffers;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;

/// <summary>
/// SIMD-accelerated vertical column container arranging visible children sequentially with uniform spacing,
/// or full Taffy-grade Flex distribution when Flexbox constraints are configured.
/// </summary>
public class FlexColumn : Panel
{
    public float Spacing
    {
        get => LayoutStyle.RowGap;
        set { LayoutStyle.RowGap = value; InvalidateMeasure(); }
    }

    public FlexColumn(float spacing = 8f)
    {
        LayoutStyle.Display = DisplayMode.Flex;
        LayoutStyle.FlexDirection = FlexDirection.Column;
        LayoutStyle.AlignItems = AlignItems.Stretch;
        LayoutStyle.RowGap = spacing;
    }

    private bool UsesAdvancedFlex()
    {
        if (LayoutStyle.FlexWrap != FlexWrap.NoWrap ||
            LayoutStyle.JustifyContent != JustifyContent.FlexStart ||
            (LayoutStyle.AlignItems != AlignItems.Stretch && LayoutStyle.AlignItems != AlignItems.FlexStart))
        {
            return true;
        }
        for (int i = 0; i < _children.Count; i++)
        {
            var c = _children[i];
            if (c.HasLayoutStyle && (c.LayoutStyle.FlexGrow > 0f || !float.IsNaN(c.LayoutStyle.FlexBasis) || c.LayoutStyle.AlignSelf != AlignSelf.Auto))
            {
                return true;
            }
        }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        if (UsesAdvancedFlex())
        {
            FlexLayoutEngine.Measure(this, availableWidth, availableHeight);
            return;
        }

        float maxW = 0f;
        float totalH = 0f;
        int visibleCount = 0;
        float spacing = LayoutStyle.RowGap;

        for (int i = 0; i < _children.Count; i++)
        {
            var child = _children[i];
            if (!child.IsVisible) continue;

            child.Measure(availableWidth, availableHeight);
            maxW = MathF.Max(maxW, child.Bounds.DesiredWidth);
            if (visibleCount > 0) totalH += spacing;
            totalH += child.Bounds.DesiredHeight;
            visibleCount++;
        }

        Bounds.DesiredWidth = !float.IsNaN(Width) && Width > 0 ? Width : maxW + Padding.Horizontal;
        Bounds.DesiredHeight = !float.IsNaN(Height) && Height > 0 ? Height : totalH + Padding.Vertical;
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        Bounds.ActualX = finalBounds.ActualX + Margin.Left;
        Bounds.ActualY = finalBounds.ActualY + Margin.Top;
        Bounds.DesiredWidth = !float.IsNaN(_explicitWidth) && _explicitWidth > 0 ? _explicitWidth : MathF.Max(0f, finalBounds.DesiredWidth - Margin.Horizontal);
        Bounds.DesiredHeight = !float.IsNaN(_explicitHeight) && _explicitHeight > 0 ? _explicitHeight : MathF.Max(0f, finalBounds.DesiredHeight - Margin.Vertical);

        if (UsesAdvancedFlex())
        {
            FlexLayoutEngine.Arrange(this, Bounds);
            return;
        }

        int visibleCount = 0;
        for (int i = 0; i < _children.Count; i++)
        {
            if (_children[i].IsVisible) visibleCount++;
        }
        if (visibleCount == 0)
        {
            DirtyFlags &= ~VisualDirtyFlags.Arrange;
            return;
        }

        float spacing = LayoutStyle.RowGap;
        float curX = Bounds.ActualX + Padding.Left;
        float startY = Bounds.ActualY + Padding.Top;
        float innerW = MathF.Max(0f, Bounds.DesiredWidth - Padding.Horizontal);

        float[]? rentedHeights = null;
        float[]? rentedActualYs = null;
        try
        {
            Span<float> heights = visibleCount <= 128
                ? stackalloc float[visibleCount]
                : (rentedHeights = ArrayPool<float>.Shared.Rent(visibleCount)).AsSpan(0, visibleCount);
            Span<float> actualYs = visibleCount <= 128
                ? stackalloc float[visibleCount]
                : (rentedActualYs = ArrayPool<float>.Shared.Rent(visibleCount)).AsSpan(0, visibleCount);

            int vIdx = 0;
            for (int i = 0; i < _children.Count; i++)
            {
                var child = _children[i];
                if (!child.IsVisible) continue;
                heights[vIdx++] = child.Bounds.DesiredHeight;
            }

            LayoutKernels.ArrangeHorizontalRowSoA(heights, actualYs, startY, spacing);

            vIdx = 0;
            for (int i = 0; i < _children.Count; i++)
            {
                var child = _children[i];
                if (!child.IsVisible) continue;

                var childBox = new LayoutBox(
                    !float.IsNaN(child.Width) && child.Width > 0 ? child.Width : innerW,
                    child.Bounds.DesiredHeight,
                    curX,
                    actualYs[vIdx++]
                );

                child.Arrange(childBox);
            }
        }
        finally
        {
            if (rentedHeights is not null) ArrayPool<float>.Shared.Return(rentedHeights);
            if (rentedActualYs is not null) ArrayPool<float>.Shared.Return(rentedActualYs);
        }

        DirtyFlags &= ~VisualDirtyFlags.Arrange;
    }
}
