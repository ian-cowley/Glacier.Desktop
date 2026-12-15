namespace Glacier.Desktop.Layout;

using System;
using System.Buffers;
using Glacier.Desktop.UI;

/// <summary>
/// Zero-allocation CSS Grid track sizing and auto-placement solver supporting
/// <c>px</c>, <c>fr</c>, <c>auto</c>, <c>minmax()</c>, explicit row/column placement, and row/column spans.
/// </summary>
public static class GridLayoutEngine
{
    private struct GridCell
    {
        public int ChildIndex;
        public int Col;
        public int Row;
        public int ColSpan;
        public int RowSpan;
        public float DesiredW;
        public float DesiredH;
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
        float innerAvailW = !float.IsNaN(container.Width) && container.Width > 0
            ? MathF.Max(0f, container.Width - container.Padding.Horizontal)
            : MathF.Max(0f, availableWidth - container.Padding.Horizontal - container.Margin.Horizontal);
        float innerAvailH = !float.IsNaN(container.Height) && container.Height > 0
            ? MathF.Max(0f, container.Height - container.Padding.Vertical)
            : MathF.Max(0f, availableHeight - container.Padding.Vertical - container.Margin.Vertical);

        int childCount = container.GetVisualChildCount();
        int colCount = Math.Max(1, style.GridTemplateColumns?.Length ?? 1);

        GridCell[]? rentedCells = null;
        try
        {
            Span<GridCell> cells = childCount <= 64
                ? stackalloc GridCell[Math.Max(1, childCount)]
                : (rentedCells = ArrayPool<GridCell>.Shared.Rent(childCount)).AsSpan(0, childCount);

            int placedCount = PlaceChildren(container, colCount, style.GridTemplateRows?.Length ?? 0, innerAvailW, innerAvailH, cells, out int rowCount);
            if (placedCount == 0)
            {
                float emptyW = !float.IsNaN(container.Width) && container.Width > 0 ? container.Width : container.Padding.Horizontal;
                float emptyH = !float.IsNaN(container.Height) && container.Height > 0 ? container.Height : container.Padding.Vertical;
                container.Bounds.DesiredWidth = emptyW;
                container.Bounds.DesiredHeight = emptyH;
                container.LayoutCache.StoreMeasure(availableWidth, availableHeight, emptyW, emptyH);
                return;
            }

            Span<float> colSizes = colCount <= 32 ? stackalloc float[colCount] : new float[colCount];
            Span<float> rowSizes = rowCount <= 64 ? stackalloc float[rowCount] : new float[rowCount];

            ComputeTracks(style.GridTemplateColumns, colCount, innerAvailW, style.ColumnGap, cells[..placedCount], isColumn: true, colSizes);
            ComputeTracks(style.GridTemplateRows, rowCount, innerAvailH, style.RowGap, cells[..placedCount], isColumn: false, rowSizes);

            float sumCols = MathF.Max(0, colCount - 1) * style.ColumnGap;
            for (int c = 0; c < colCount; c++) sumCols += colSizes[c];

            float sumRows = MathF.Max(0, rowCount - 1) * style.RowGap;
            for (int r = 0; r < rowCount; r++) sumRows += rowSizes[r];

            float desiredW = !float.IsNaN(container.Width) && container.Width > 0 ? container.Width : sumCols + container.Padding.Horizontal;
            float desiredH = !float.IsNaN(container.Height) && container.Height > 0 ? container.Height : sumRows + container.Padding.Vertical;
            desiredW = Math.Clamp(desiredW, container.MinWidth, MathF.Max(container.MinWidth, container.MaxWidth));
            desiredH = Math.Clamp(desiredH, container.MinHeight, MathF.Max(container.MinHeight, container.MaxHeight));

            container.Bounds.DesiredWidth = desiredW;
            container.Bounds.DesiredHeight = desiredH;
            container.LayoutCache.StoreMeasure(availableWidth, availableHeight, desiredW, desiredH);
        }
        finally
        {
            if (rentedCells is not null) ArrayPool<GridCell>.Shared.Return(rentedCells);
        }
    }

    public static void Arrange(VisualNode container, in LayoutBox containerBounds)
    {
        var style = container.LayoutStyle;
        float innerX = containerBounds.ActualX + container.Padding.Left;
        float innerY = containerBounds.ActualY + container.Padding.Top;
        float innerW = MathF.Max(0f, containerBounds.DesiredWidth - container.Padding.Horizontal);
        float innerH = MathF.Max(0f, containerBounds.DesiredHeight - container.Padding.Vertical);

        int childCount = container.GetVisualChildCount();
        int colCount = Math.Max(1, style.GridTemplateColumns?.Length ?? 1);

        GridCell[]? rentedCells = null;
        try
        {
            Span<GridCell> cells = childCount <= 64
                ? stackalloc GridCell[Math.Max(1, childCount)]
                : (rentedCells = ArrayPool<GridCell>.Shared.Rent(childCount)).AsSpan(0, childCount);

            int placedCount = PlaceChildren(container, colCount, style.GridTemplateRows?.Length ?? 0, innerW, innerH, cells, out int rowCount);
            if (placedCount == 0) return;

            Span<float> colSizes = colCount <= 32 ? stackalloc float[colCount] : new float[colCount];
            Span<float> rowSizes = rowCount <= 64 ? stackalloc float[rowCount] : new float[rowCount];
            Span<float> colOffsets = colCount <= 32 ? stackalloc float[colCount] : new float[colCount];
            Span<float> rowOffsets = rowCount <= 64 ? stackalloc float[rowCount] : new float[rowCount];

            ComputeTracks(style.GridTemplateColumns, colCount, innerW, style.ColumnGap, cells[..placedCount], isColumn: true, colSizes);
            ComputeTracks(style.GridTemplateRows, rowCount, innerH, style.RowGap, cells[..placedCount], isColumn: false, rowSizes);

            LayoutKernels.ArrangeHorizontalRowSoA(colSizes, colOffsets, innerX, style.ColumnGap);
            LayoutKernels.ArrangeHorizontalRowSoA(rowSizes, rowOffsets, innerY, style.RowGap);

            for (int i = 0; i < placedCount; i++)
            {
                ref readonly var cell = ref cells[i];
                var child = container.GetVisualChild(cell.ChildIndex);

                float x = colOffsets[cell.Col];
                float y = rowOffsets[cell.Row];
                float w = (cell.ColSpan - 1) * style.ColumnGap;
                for (int c = 0; c < cell.ColSpan && cell.Col + c < colCount; c++) w += colSizes[cell.Col + c];

                float h = (cell.RowSpan - 1) * style.RowGap;
                for (int r = 0; r < cell.RowSpan && cell.Row + r < rowCount; r++) h += rowSizes[cell.Row + r];

                child.Arrange(new LayoutBox(w, h, x, y));
            }
        }
        finally
        {
            if (rentedCells is not null) ArrayPool<GridCell>.Shared.Return(rentedCells);
        }
    }

    private static int PlaceChildren(
        VisualNode container,
        int colCount,
        int explicitRowCount,
        float availW,
        float availH,
        Span<GridCell> cells,
        out int totalRows)
    {
        int childCount = container.GetVisualChildCount();
        int count = 0;
        int cursorCol = 0;
        int cursorRow = 0;
        int maxRow = Math.Max(1, explicitRowCount);

        for (int i = 0; i < childCount; i++)
        {
            var child = container.GetVisualChild(i);
            if (!child.IsVisible || (child.HasLayoutStyle && child.LayoutStyle.Display == DisplayMode.None))
                continue;

            child.Measure(availW, availH);

            int colSpan = child.HasLayoutStyle ? Math.Clamp(child.LayoutStyle.GridColumnSpan, 1, colCount) : 1;
            int rowSpan = child.HasLayoutStyle ? Math.Max(1, child.LayoutStyle.GridRowSpan) : 1;
            int col = child.HasLayoutStyle && child.LayoutStyle.GridColumn >= 0 ? Math.Clamp(child.LayoutStyle.GridColumn, 0, colCount - 1) : -1;
            int row = child.HasLayoutStyle && child.LayoutStyle.GridRow >= 0 ? child.LayoutStyle.GridRow : -1;

            if (col < 0 || row < 0)
            {
                if (col >= 0)
                {
                    if (cursorCol > col) cursorRow++;
                    cursorCol = col;
                }
                else
                {
                    if (cursorCol + colSpan > colCount)
                    {
                        cursorCol = 0;
                        cursorRow++;
                    }
                    col = cursorCol;
                }
                if (row < 0) row = cursorRow;

                cursorCol = col + colSpan;
                if (cursorCol >= colCount)
                {
                    cursorCol = 0;
                    cursorRow++;
                }
            }

            maxRow = Math.Max(maxRow, row + rowSpan);
            cells[count++] = new GridCell
            {
                ChildIndex = i,
                Col = col,
                Row = row,
                ColSpan = Math.Min(colSpan, colCount - col),
                RowSpan = rowSpan,
                DesiredW = child.Bounds.DesiredWidth + child.Margin.Horizontal,
                DesiredH = child.Bounds.DesiredHeight + child.Margin.Vertical
            };
        }

        totalRows = maxRow;
        return count;
    }

    private static void ComputeTracks(
        GridTrack[]? templates,
        int trackCount,
        float available,
        float gap,
        ReadOnlySpan<GridCell> cells,
        bool isColumn,
        Span<float> outSizes)
    {
        outSizes.Clear();
        float totalFr = 0f;

        for (int t = 0; t < trackCount; t++)
        {
            GridTrack tr = templates != null && templates.Length > 0
                ? templates[Math.Min(t, templates.Length - 1)]
                : GridTrack.Auto;

            switch (tr.Kind)
            {
                case GridTrackKind.Px:
                    outSizes[t] = tr.Value;
                    break;
                case GridTrackKind.MinMax:
                    outSizes[t] = tr.Value;
                    break;
                case GridTrackKind.Fr:
                    totalFr += tr.Value;
                    break;
            }
        }

        // Size Auto / MinMax tracks from single-span cells first
        for (int i = 0; i < cells.Length; i++)
        {
            ref readonly var c = ref cells[i];
            int start = isColumn ? c.Col : c.Row;
            int span = isColumn ? c.ColSpan : c.RowSpan;
            float need = isColumn ? c.DesiredW : c.DesiredH;

            if (span == 1 && start < trackCount)
            {
                GridTrack tr = templates != null && templates.Length > 0
                    ? templates[Math.Min(start, templates.Length - 1)]
                    : GridTrack.Auto;

                if (tr.Kind == GridTrackKind.Auto)
                {
                    outSizes[start] = MathF.Max(outSizes[start], need);
                }
                else if (tr.Kind == GridTrackKind.MinMax)
                {
                    outSizes[start] = MathF.Max(outSizes[start], Math.Clamp(need, tr.Value, tr.MaxValue));
                }
            }
        }

        if (totalFr > 0f && !float.IsInfinity(available))
        {
            float used = MathF.Max(0, trackCount - 1) * gap;
            for (int t = 0; t < trackCount; t++) used += outSizes[t];
            float remaining = MathF.Max(0f, available - used);
            float perFr = remaining / totalFr;

            for (int t = 0; t < trackCount; t++)
            {
                GridTrack tr = templates != null && templates.Length > 0
                    ? templates[Math.Min(t, templates.Length - 1)]
                    : GridTrack.Auto;
                if (tr.Kind == GridTrackKind.Fr)
                {
                    outSizes[t] = tr.Value * perFr;
                }
            }
        }
    }
}
