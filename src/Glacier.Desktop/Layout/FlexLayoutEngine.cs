namespace Glacier.Desktop.Layout;

using System;
using System.Buffers;
using Glacier.Desktop.UI;

/// <summary>
/// Zero-allocation Taffy-grade CSS Flexbox solver operating over <see cref="VisualNode"/> children.
/// Supports <see cref="FlexDirection"/>, <see cref="FlexWrap"/>, <see cref="JustifyContent"/>,
/// <see cref="AlignItems"/>, <see cref="AlignSelf"/>, <see cref="AlignContent"/>,
/// <c>FlexGrow</c>/<c>FlexShrink</c>/<c>FlexBasis</c>, <c>RowGap</c>/<c>ColumnGap</c>,
/// <c>Min/Max</c> clamping, and <see cref="LayoutCache"/>.
/// </summary>
public static class FlexLayoutEngine
{
    private struct FlexItemState
    {
        public int ChildIndex;
        public float BaseMain;
        public float HypotheticalMain;
        public float TargetMain;
        public float CrossSize;
        public float FlexGrow;
        public float FlexShrink;
        public float MinMain;
        public float MaxMain;
        public float MinCross;
        public float MaxCross;
        public float MainOffset;
        public float CrossOffset;
        public bool Frozen;
    }

    private struct FlexLine
    {
        public int StartItem;
        public int Count;
        public float CrossSize;
        public float TotalMain;
    }

    public static void Measure(VisualNode container, float availableWidth, float availableHeight)
    {
        if (container.LayoutCache.TryGetMeasure(availableWidth, availableHeight, out float cachedW, out float cachedH))
        {
            container.Bounds.DesiredWidth = cachedW;
            container.Bounds.DesiredHeight = cachedH;
            return;
        }

        var style = container.LayoutStyle;
        bool isRow = style.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse;
        bool canWrap = style.FlexWrap != FlexWrap.NoWrap;
        float mainGap = isRow ? style.ColumnGap : style.RowGap;
        float crossGap = isRow ? style.RowGap : style.ColumnGap;

        float innerAvailW = !float.IsNaN(container.Width) && container.Width > 0
            ? MathF.Max(0f, container.Width - container.Padding.Horizontal)
            : MathF.Max(0f, availableWidth - container.Padding.Horizontal - container.Margin.Horizontal);
        float innerAvailH = !float.IsNaN(container.Height) && container.Height > 0
            ? MathF.Max(0f, container.Height - container.Padding.Vertical)
            : MathF.Max(0f, availableHeight - container.Padding.Vertical - container.Margin.Vertical);

        float availMain = isRow ? innerAvailW : innerAvailH;
        float availCross = isRow ? innerAvailH : innerAvailW;

        int childCount = container.GetVisualChildCount();
        float maxLineMain = 0f;
        float curLineMain = 0f;
        float curLineCross = 0f;
        float totalCross = 0f;
        int lineCount = 0;
        int itemsInLine = 0;

        for (int i = 0; i < childCount; i++)
        {
            var child = container.GetVisualChild(i);
            if (!child.IsVisible || (child.HasLayoutStyle && child.LayoutStyle.Display == DisplayMode.None))
                continue;

            child.Measure(innerAvailW, innerAvailH);
            float childMain = (isRow ? child.Bounds.DesiredWidth : child.Bounds.DesiredHeight) +
                              (isRow ? child.Margin.Horizontal : child.Margin.Vertical);
            float childCross = (isRow ? child.Bounds.DesiredHeight : child.Bounds.DesiredWidth) +
                               (isRow ? child.Margin.Vertical : child.Margin.Horizontal);

            if (child.HasLayoutStyle && !float.IsNaN(child.LayoutStyle.FlexBasis))
            {
                childMain = MathF.Max(0f, child.LayoutStyle.FlexBasis) + (isRow ? child.Margin.Horizontal : child.Margin.Vertical);
            }

            float gapToAdd = itemsInLine > 0 ? mainGap : 0f;
            if (canWrap && itemsInLine > 0 && !float.IsInfinity(availMain) && curLineMain + gapToAdd + childMain > availMain + 1e-3f)
            {
                maxLineMain = MathF.Max(maxLineMain, curLineMain);
                if (lineCount > 0) totalCross += crossGap;
                totalCross += curLineCross;
                lineCount++;
                curLineMain = childMain;
                curLineCross = childCross;
                itemsInLine = 1;
            }
            else
            {
                curLineMain += gapToAdd + childMain;
                curLineCross = MathF.Max(curLineCross, childCross);
                itemsInLine++;
            }
        }

        if (itemsInLine > 0)
        {
            maxLineMain = MathF.Max(maxLineMain, curLineMain);
            if (lineCount > 0) totalCross += crossGap;
            totalCross += curLineCross;
        }

        float desiredW = !float.IsNaN(container.Width) && container.Width > 0
            ? container.Width
            : (isRow ? maxLineMain : totalCross) + container.Padding.Horizontal;
        float desiredH = !float.IsNaN(container.Height) && container.Height > 0
            ? container.Height
            : (isRow ? totalCross : maxLineMain) + container.Padding.Vertical;

        desiredW = Math.Clamp(desiredW, container.MinWidth, MathF.Max(container.MinWidth, container.MaxWidth));
        desiredH = Math.Clamp(desiredH, container.MinHeight, MathF.Max(container.MinHeight, container.MaxHeight));

        container.Bounds.DesiredWidth = desiredW;
        container.Bounds.DesiredHeight = desiredH;
        container.LayoutCache.StoreMeasure(availableWidth, availableHeight, desiredW, desiredH);
    }

    public static void Arrange(VisualNode container, in LayoutBox containerBounds)
    {
        var style = container.LayoutStyle;
        bool isRow = style.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse;
        bool isMainReverse = style.FlexDirection is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        bool isWrapReverse = style.FlexWrap == FlexWrap.WrapReverse;
        bool canWrap = style.FlexWrap != FlexWrap.NoWrap;

        float innerX = containerBounds.ActualX + container.Padding.Left;
        float innerY = containerBounds.ActualY + container.Padding.Top;
        float innerW = MathF.Max(0f, containerBounds.DesiredWidth - container.Padding.Horizontal);
        float innerH = MathF.Max(0f, containerBounds.DesiredHeight - container.Padding.Vertical);

        float availMain = isRow ? innerW : innerH;
        float availCross = isRow ? innerH : innerW;
        float mainGap = isRow ? style.ColumnGap : style.RowGap;
        float crossGap = isRow ? style.RowGap : style.ColumnGap;

        int totalChildren = container.GetVisualChildCount();
        int visibleCount = 0;
        for (int i = 0; i < totalChildren; i++)
        {
            var c = container.GetVisualChild(i);
            if (c.IsVisible && (!c.HasLayoutStyle || c.LayoutStyle.Display != DisplayMode.None))
            {
                visibleCount++;
            }
        }
        if (visibleCount == 0) return;

        FlexItemState[]? rentedItems = null;
        FlexLine[]? rentedLines = null;
        try
        {
            Span<FlexItemState> items = visibleCount <= 64
                ? stackalloc FlexItemState[visibleCount]
                : (rentedItems = ArrayPool<FlexItemState>.Shared.Rent(visibleCount)).AsSpan(0, visibleCount);
            Span<FlexLine> lines = visibleCount <= 64
                ? stackalloc FlexLine[visibleCount]
                : (rentedLines = ArrayPool<FlexLine>.Shared.Rent(visibleCount)).AsSpan(0, visibleCount);

            int count = 0;
            for (int i = 0; i < totalChildren; i++)
            {
                var child = container.GetVisualChild(i);
                if (!child.IsVisible || (child.HasLayoutStyle && child.LayoutStyle.Display == DisplayMode.None))
                    continue;

                float marginMain = isRow ? child.Margin.Horizontal : child.Margin.Vertical;
                float marginCross = isRow ? child.Margin.Vertical : child.Margin.Horizontal;
                float minMain = (isRow ? child.MinWidth : child.MinHeight) + marginMain;
                float maxMain = (isRow ? child.MaxWidth : child.MaxHeight) + marginMain;
                float minCross = (isRow ? child.MinHeight : child.MinWidth) + marginCross;
                float maxCross = (isRow ? child.MaxHeight : child.MaxWidth) + marginCross;

                float rawBase = child.HasLayoutStyle && !float.IsNaN(child.LayoutStyle.FlexBasis)
                    ? child.LayoutStyle.FlexBasis + marginMain
                    : (isRow ? child.Bounds.DesiredWidth : child.Bounds.DesiredHeight) + marginMain;

                float hypo = Math.Clamp(MathF.Max(0f, rawBase), minMain, MathF.Max(minMain, maxMain));
                float crossSize = Math.Clamp(
                    (isRow ? child.Bounds.DesiredHeight : child.Bounds.DesiredWidth) + marginCross,
                    minCross,
                    MathF.Max(minCross, maxCross));

                items[count++] = new FlexItemState
                {
                    ChildIndex = i,
                    BaseMain = rawBase,
                    HypotheticalMain = hypo,
                    TargetMain = hypo,
                    CrossSize = crossSize,
                    FlexGrow = child.HasLayoutStyle ? MathF.Max(0f, child.LayoutStyle.FlexGrow) : 0f,
                    FlexShrink = child.HasLayoutStyle ? MathF.Max(0f, child.LayoutStyle.FlexShrink) : 1f,
                    MinMain = minMain,
                    MaxMain = MathF.Max(minMain, maxMain),
                    MinCross = minCross,
                    MaxCross = MathF.Max(minCross, maxCross),
                    Frozen = false
                };
            }

            // 1. Collect items into flex lines
            int lineCount = 0;
            int lineStart = 0;
            float curMain = 0f;
            for (int i = 0; i < count; i++)
            {
                float itemMain = items[i].HypotheticalMain;
                float gap = (i > lineStart) ? mainGap : 0f;
                if (canWrap && i > lineStart && curMain + gap + itemMain > availMain + 1e-3f)
                {
                    lines[lineCount++] = new FlexLine { StartItem = lineStart, Count = i - lineStart };
                    lineStart = i;
                    curMain = itemMain;
                }
                else
                {
                    curMain += gap + itemMain;
                }
            }
            lines[lineCount++] = new FlexLine { StartItem = lineStart, Count = count - lineStart };

            // 2. Resolve flexible lengths (CSS Flexbox 9.7 iterative freeze loop) per line
            float totalLinesCross = 0f;
            for (int l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                var slice = items.Slice(line.StartItem, line.Count);
                float lineGaps = MathF.Max(0, slice.Length - 1) * mainGap;
                float initialUsed = lineGaps;
                for (int j = 0; j < slice.Length; j++)
                {
                    initialUsed += slice[j].HypotheticalMain;
                }

                bool growing = initialUsed < availMain;
                for (int j = 0; j < slice.Length; j++)
                {
                    float factor = growing ? slice[j].FlexGrow : slice[j].FlexShrink;
                    if (factor <= 0f ||
                        (growing && slice[j].BaseMain > slice[j].HypotheticalMain) ||
                        (!growing && slice[j].BaseMain < slice[j].HypotheticalMain))
                    {
                        slice[j].TargetMain = slice[j].HypotheticalMain;
                        slice[j].Frozen = true;
                    }
                    else
                    {
                        slice[j].TargetMain = slice[j].BaseMain;
                        slice[j].Frozen = false;
                    }
                }

                for (int iter = 0; iter < slice.Length + 1; iter++)
                {
                    float used = lineGaps;
                    float flexSum = 0f;
                    int unfrozen = 0;
                    for (int j = 0; j < slice.Length; j++)
                    {
                        used += slice[j].TargetMain;
                        if (!slice[j].Frozen)
                        {
                            unfrozen++;
                            flexSum += growing ? slice[j].FlexGrow : (slice[j].FlexShrink * MathF.Max(1f, slice[j].BaseMain));
                        }
                    }

                    if (unfrozen == 0) break;
                    float freeSpace = availMain - used;
                    if (MathF.Abs(freeSpace) < 1e-3f || flexSum <= 1e-6f) break;

                    float totalViolation = 0f;
                    for (int j = 0; j < slice.Length; j++)
                    {
                        if (slice[j].Frozen) continue;
                        float share = growing
                            ? slice[j].FlexGrow / flexSum
                            : (slice[j].FlexShrink * MathF.Max(1f, slice[j].BaseMain)) / flexSum;
                        float unclamped = slice[j].TargetMain + freeSpace * share;
                        float clamped = Math.Clamp(unclamped, slice[j].MinMain, slice[j].MaxMain);
                        totalViolation += clamped - unclamped;
                        slice[j].TargetMain = clamped;
                    }

                    if (MathF.Abs(totalViolation) < 1e-3f)
                    {
                        for (int j = 0; j < slice.Length; j++) slice[j].Frozen = true;
                        break;
                    }

                    for (int j = 0; j < slice.Length; j++)
                    {
                        if (slice[j].Frozen) continue;
                        if ((totalViolation > 0f && slice[j].TargetMain <= slice[j].MinMain + 1e-4f) ||
                            (totalViolation < 0f && slice[j].TargetMain >= slice[j].MaxMain - 1e-4f))
                        {
                            slice[j].Frozen = true;
                        }
                    }
                }

                // Compute final line main sum & cross size
                float lineMainSum = lineGaps;
                float maxCross = 0f;
                for (int j = 0; j < slice.Length; j++)
                {
                    lineMainSum += slice[j].TargetMain;
                    maxCross = MathF.Max(maxCross, slice[j].CrossSize);
                }
                line.TotalMain = lineMainSum;
                line.CrossSize = maxCross;
                totalLinesCross += maxCross;
            }

            totalLinesCross += MathF.Max(0, lineCount - 1) * crossGap;

            // 3. Cross-axis line distribution (AlignContent)
            float freeCross = MathF.Max(0f, availCross - totalLinesCross);
            if (lineCount == 1 && style.AlignContent == AlignContent.Stretch)
            {
                lines[0].CrossSize = MathF.Max(lines[0].CrossSize, availCross);
                freeCross = 0f;
            }
            else if (lineCount > 1 && style.AlignContent == AlignContent.Stretch && freeCross > 0f)
            {
                float addPerLine = freeCross / lineCount;
                for (int l = 0; l < lineCount; l++) lines[l].CrossSize += addPerLine;
                freeCross = 0f;
            }

            float curCrossPos = 0f;
            float betweenCrossGap = crossGap;
            switch (style.AlignContent)
            {
                case AlignContent.FlexEnd: curCrossPos = freeCross; break;
                case AlignContent.Center: curCrossPos = freeCross * 0.5f; break;
                case AlignContent.SpaceBetween when lineCount > 1:
                    betweenCrossGap += freeCross / (lineCount - 1);
                    break;
                case AlignContent.SpaceAround:
                    float pad = freeCross / (lineCount * 2f);
                    curCrossPos = pad;
                    betweenCrossGap += pad * 2f;
                    break;
            }

            // 4. Main-axis JustifyContent & Cross-axis AlignItems/AlignSelf per line
            for (int l = 0; l < lineCount; l++)
            {
                int lineIdx = isWrapReverse ? (lineCount - 1 - l) : l;
                ref readonly var line = ref lines[lineIdx];
                var slice = items.Slice(line.StartItem, line.Count);

                float freeMain = availMain - line.TotalMain;
                float mainPos = 0f;
                float effGap = mainGap;

                switch (style.JustifyContent)
                {
                    case JustifyContent.FlexEnd:
                        mainPos = MathF.Max(0f, freeMain);
                        break;
                    case JustifyContent.Center:
                        mainPos = MathF.Max(0f, freeMain * 0.5f);
                        break;
                    case JustifyContent.SpaceBetween when slice.Length > 1 && freeMain > 0f:
                        effGap += freeMain / (slice.Length - 1);
                        break;
                    case JustifyContent.SpaceAround when freeMain > 0f:
                        float around = freeMain / (slice.Length * 2f);
                        mainPos = around;
                        effGap += around * 2f;
                        break;
                    case JustifyContent.SpaceEvenly when freeMain > 0f:
                        float even = freeMain / (slice.Length + 1);
                        mainPos = even;
                        effGap += even;
                        break;
                }

                for (int j = 0; j < slice.Length; j++)
                {
                    int itemIdx = isMainReverse ? (slice.Length - 1 - j) : j;
                    ref var it = ref slice[itemIdx];
                    var child = container.GetVisualChild(it.ChildIndex);

                    AlignItems effectiveAlign = style.AlignItems;
                    if (child.HasLayoutStyle && child.LayoutStyle.AlignSelf != AlignSelf.Auto)
                    {
                        effectiveAlign = (AlignItems)((byte)child.LayoutStyle.AlignSelf - 1);
                    }

                    float finalCross = it.CrossSize;
                    float crossOff = curCrossPos;
                    if (effectiveAlign == AlignItems.Stretch &&
                        ((isRow && float.IsNaN(child.Height)) || (!isRow && float.IsNaN(child.Width))))
                    {
                        finalCross = Math.Clamp(line.CrossSize, it.MinCross, it.MaxCross);
                    }
                    else if (effectiveAlign == AlignItems.Center)
                    {
                        crossOff += (line.CrossSize - finalCross) * 0.5f;
                    }
                    else if (effectiveAlign == AlignItems.FlexEnd)
                    {
                        crossOff += line.CrossSize - finalCross;
                    }

                    float x = isRow ? innerX + mainPos : innerX + crossOff;
                    float y = isRow ? innerY + crossOff : innerY + mainPos;
                    float w = isRow ? it.TargetMain : finalCross;
                    float h = isRow ? finalCross : it.TargetMain;

                    child.Arrange(new LayoutBox(w, h, x, y));
                    mainPos += it.TargetMain + effGap;
                }

                curCrossPos += line.CrossSize + betweenCrossGap;
            }
        }
        finally
        {
            if (rentedItems is not null) ArrayPool<FlexItemState>.Shared.Return(rentedItems);
            if (rentedLines is not null) ArrayPool<FlexLine>.Shared.Return(rentedLines);
        }
    }
}
