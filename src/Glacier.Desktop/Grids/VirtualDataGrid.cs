namespace Glacier.Desktop.Grids;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Polaris;
using Glacier.Polaris.Data;
using Glacier.Graphics;
using Glacier.Graphics.Text;
using Glacier.Graphics.Vector;

/// <summary>
/// High-performance CPU/GPU-rendered virtual data grid capable of rendering 1,000,000+ rows
/// with pooled vector paths, zero-allocation cell formatting on scroll hot paths,
/// resizable column widths, horizontal scrolling, zero-copy sort-index indirection,
/// and built-in keyboard/clipboard navigation.
/// </summary>
public sealed class VirtualDataGrid : VisualNode, IDisposable
{
    private DataFrame? _source;
    private bool _disposed;
    private float[] _columnWidths = Array.Empty<float>();
    private int[]? _sortedRowMap;
    private int _sortColumnIndex = -1;
    private bool _sortDescending;

    private static readonly Font s_headerFont = new(12f, bold: true);
    private static readonly Font s_cellFont = new(12f, bold: false);

    private readonly Paint _selPaint = new(new Rgba32(25, 75, 140, 240), PaintStyle.Fill);
    private readonly Paint _trackPaint = new(new Rgba32(20, 24, 32, 200), PaintStyle.Fill);
    private Paint _cellTextPaint = new(Rgba32.White, PaintStyle.Fill);

    private readonly VectorPath _clipPath = new(8);
    private readonly VectorPath _scratchPath = new(8);
    private readonly VectorPath _evenRowsPath = new(128);
    private readonly VectorPath _oddRowsPath = new(128);
    private readonly VectorPath _gridLinesPath = new(256);

    public DataFrame? SourceDataFrame
    {
        get => _source;
        set
        {
            _source = value;
            ScrollOffsetY = 0f;
            ScrollOffsetX = 0f;
            _sortedRowMap = null;
            _sortColumnIndex = -1;
            SyncColumnWidths();
            InvalidateVisual();
        }
    }

    public float HeaderHeight { get; set; } = 32.0f;
    public float RowHeight { get; set; } = 28.0f;
    public float ScrollOffsetY { get; set; } = 0f;
    public float ScrollOffsetX { get; set; } = 0f;
    public float MinColumnWidth { get; set; } = 48.0f;
    public long? SelectedRowIndex { get; set; }
    public Action<long>? OnRowSelected { get; set; }
    public IClipboard? Clipboard { get; set; }

    public int SortColumnIndex => _sortColumnIndex;
    public bool SortDescending => _sortDescending;
    public ReadOnlySpan<float> ColumnWidths => _columnWidths;

    public float TotalColumnsWidth
    {
        get
        {
            float sum = 0f;
            for (int i = 0; i < _columnWidths.Length; i++) sum += _columnWidths[i];
            return sum;
        }
    }

    public float MaxScrollOffsetY => MathF.Max(0f, (TotalRowCount * RowHeight) - MathF.Max(0f, Bounds.DesiredHeight - HeaderHeight));
    public float MaxScrollOffsetX => MathF.Max(0f, TotalColumnsWidth - MathF.Max(0f, Bounds.DesiredWidth - 14f));

    private bool _isDraggingScrollbar;
    private int _resizingColIndex = -1;
    private float _resizeStartX;
    private float _resizeStartWidth;

    public long TotalRowCount => _source?.RowCount ?? 0;
    public int VisibleRowCount { get; private set; }

    public Color4 HeaderBg { get; set; } = Color4.HeaderBackground;
    public Color4 RowBgEven { get; set; } = Color4.DarkBackground;
    public Color4 RowBgOdd { get; set; } = Color4.PanelBackground;
    public Color4 GridLineColor { get; set; } = Color4.BorderColor;
    public Color4 TextColor { get; set; } = Color4.White;

    public VirtualDataGrid()
    {
        BackgroundColor = Color4.DarkBackground;
        Focusable = true;
    }

    private void SyncColumnWidths()
    {
        int colCount = _source?.Columns.Count ?? 0;
        if (colCount == 0)
        {
            _columnWidths = Array.Empty<float>();
            return;
        }
        if (_columnWidths.Length != colCount)
        {
            _columnWidths = new float[colCount];
            float defaultW = Bounds.DesiredWidth > 40f ? MathF.Max(MinColumnWidth, Bounds.DesiredWidth / colCount) : 160f;
            Array.Fill(_columnWidths, defaultW);
        }
    }

    public void SetColumnWidth(int columnIndex, float width)
    {
        SyncColumnWidths();
        if ((uint)columnIndex < (uint)_columnWidths.Length)
        {
            _columnWidths[columnIndex] = MathF.Max(MinColumnWidth, width);
            ScrollOffsetX = Math.Clamp(ScrollOffsetX, 0f, MaxScrollOffsetX);
            InvalidateVisual();
        }
    }

    public void SortByColumn(int columnIndex, bool? descending = null)
    {
        if (_source == null || (uint)columnIndex >= (uint)_source.Columns.Count) return;
        int n = (int)_source.RowCount;
        if (n <= 1) return;

        bool nextDesc = descending ?? (_sortColumnIndex == columnIndex ? !_sortDescending : false);
        _sortColumnIndex = columnIndex;
        _sortDescending = nextDesc;

        _sortedRowMap ??= new int[n];
        if (_sortedRowMap.Length != n) _sortedRowMap = new int[n];
        for (int i = 0; i < n; i++) _sortedRowMap[i] = i;

        ISeries col = _source.Columns[columnIndex];
        if (col is Series<int> ic) SortNumericSeries(ic, n, nextDesc);
        else if (col is Series<float> fc) SortNumericSeries(fc, n, nextDesc);
        else if (col is Series<double> dc) SortNumericSeries(dc, n, nextDesc);
        else if (col is Series<long> lc) SortNumericSeries(lc, n, nextDesc);
        else
        {
            int dir = nextDesc ? -1 : 1;
            Array.Sort(_sortedRowMap, (a, b) => dir * Comparer<object?>.Default.Compare(col.Get(a), col.Get(b)));
        }

        InvalidateVisual();
    }

    private void SortNumericSeries<T>(Series<T> series, int n, bool descending) where T : unmanaged, IComparable<T>
    {
        T[] keys = ArrayPool<T>.Shared.Rent(n);
        try
        {
            series.Memory.Span[..n].CopyTo(keys);
            Array.Sort(keys, _sortedRowMap!, 0, n);
            if (descending)
            {
                Array.Reverse(_sortedRowMap!, 0, n);
            }
        }
        finally
        {
            ArrayPool<T>.Shared.Return(keys);
        }
    }

    public void ClearSort()
    {
        _sortedRowMap = null;
        _sortColumnIndex = -1;
        _sortDescending = false;
        InvalidateVisual();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long ResolveSourceRow(long displayRow)
    {
        if (_sortedRowMap != null && (ulong)displayRow < (ulong)_sortedRowMap.Length)
        {
            return _sortedRowMap[displayRow];
        }
        return displayRow;
    }

    public void ScrollToRow(long rowIndex)
    {
        long total = TotalRowCount;
        if (total == 0) return;
        long target = Math.Clamp(rowIndex, 0, total - 1);
        ScrollOffsetY = Math.Clamp(target * RowHeight, 0f, MaxScrollOffsetY);
    }

    public void ScrollBy(float deltaPixels)
    {
        ScrollOffsetY = Math.Clamp(ScrollOffsetY + deltaPixels, 0f, MaxScrollOffsetY);
    }

    public void ScrollHorizontalBy(float deltaPixels)
    {
        ScrollOffsetX = Math.Clamp(ScrollOffsetX + deltaPixels, 0f, MaxScrollOffsetX);
    }

    public override CursorKind GetPreferredCursor(float px, float py)
    {
        if (_resizingColIndex >= 0 || FindDividerAt(px, py) >= 0) return CursorKind.SizeWE;
        return CursorKind.Arrow;
    }

    private int FindDividerAt(float px, float py)
    {
        if (_source == null || py < Bounds.ActualY || py > Bounds.ActualY + HeaderHeight) return -1;
        SyncColumnWidths();
        float curX = Bounds.ActualX - ScrollOffsetX;
        for (int c = 0; c < _columnWidths.Length; c++)
        {
            curX += _columnWidths[c];
            if (MathF.Abs(px - curX) <= 4f) return c;
        }
        return -1;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0) return false;
        return HandleMouseDown(px, py);
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
        => HandleMouseMove(px, py, isLeftButtonDown);

    public override bool OnPointerUp(float px, float py, int button)
    {
        HandleMouseUp();
        return true;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (_source == null || TotalRowCount == 0) return false;
        bool ctrl = (modifiers & InputModifiers.Control) != 0;
        if (ctrl && virtualKey == 0x43 && SelectedRowIndex.HasValue)
        {
            CopySelectedRowToClipboard();
            return true;
        }

        long cur = SelectedRowIndex ?? (long)MathF.Floor(ScrollOffsetY / RowHeight);
        switch (virtualKey)
        {
            case 0x26: // Up
                SelectAndScroll(SelectedRowIndex.HasValue ? Math.Max(0, SelectedRowIndex.Value - 1) : 0);
                return true;
            case 0x28: // Down
                SelectAndScroll(SelectedRowIndex.HasValue ? Math.Min(TotalRowCount - 1, SelectedRowIndex.Value + 1) : 0);
                return true;
            case 0x21: // PageUp
                SelectAndScroll(Math.Max(0, cur - Math.Max(1, VisibleRowCount - 2)));
                return true;
            case 0x22: // PageDown
                SelectAndScroll(Math.Min(TotalRowCount - 1, cur + Math.Max(1, VisibleRowCount - 2)));
                return true;
            case 0x24: // Home
                SelectAndScroll(0);
                return true;
            case 0x23: // End
                SelectAndScroll(TotalRowCount - 1);
                return true;
            case 0x25: // Left
                ScrollHorizontalBy(-40f);
                return true;
            case 0x27: // Right
                ScrollHorizontalBy(40f);
                return true;
        }
        return false;
    }

    private void SelectAndScroll(long rowIndex)
    {
        SelectedRowIndex = rowIndex;
        float rowTop = rowIndex * RowHeight;
        float bodyH = MathF.Max(RowHeight, Bounds.DesiredHeight - HeaderHeight);
        if (rowTop < ScrollOffsetY) ScrollOffsetY = rowTop;
        else if (rowTop + RowHeight > ScrollOffsetY + bodyH) ScrollOffsetY = Math.Clamp(rowTop + RowHeight - bodyH, 0f, MaxScrollOffsetY);
        OnRowSelected?.Invoke(rowIndex);
        InvalidateVisual();
    }

    public void CopySelectedRowToClipboard()
    {
        if (_source == null || !SelectedRowIndex.HasValue) return;
        long srcRow = ResolveSourceRow(SelectedRowIndex.Value);
        if (srcRow < 0 || srcRow >= _source.RowCount) return;

        var sb = new StringBuilder();
        for (int c = 0; c < _source.Columns.Count; c++)
        {
            if (c > 0) sb.Append('\t');
            sb.Append(_source.Columns[c].Get((int)srcRow)?.ToString() ?? "null");
        }
        (Clipboard ??= ClipboardFactory.Create()).SetText(sb.ToString());
    }

    public bool HandleMouseDown(float px, float py)
    {
        if (_disposed || _source == null || TotalRowCount == 0) return false;
        SyncColumnWidths();

        float gridX = Bounds.ActualX;
        float gridY = Bounds.ActualY;
        float gridW = Bounds.DesiredWidth;
        float gridH = Bounds.DesiredHeight;
        float bodyY = gridY + HeaderHeight;
        float bodyH = gridH - HeaderHeight;

        // Check header divider resize first, then header sort click
        if (py >= gridY && py <= bodyY)
        {
            int divider = FindDividerAt(px, py);
            if (divider >= 0)
            {
                _resizingColIndex = divider;
                _resizeStartX = px;
                _resizeStartWidth = _columnWidths[divider];
                return true;
            }

            float curX = gridX - ScrollOffsetX;
            for (int c = 0; c < _columnWidths.Length; c++)
            {
                float cw = _columnWidths[c];
                if (px >= curX && px < curX + cw)
                {
                    SortByColumn(c);
                    return true;
                }
                curX += cw;
            }
            return false;
        }

        // Check vertical scrollbar click (right 14px)
        float trackW = 14f;
        float trackX = gridX + gridW - trackW;
        if (px >= trackX && px <= gridX + gridW && py >= bodyY && py <= gridY + gridH)
        {
            _isDraggingScrollbar = true;
            float ratio = Math.Clamp((py - bodyY) / MathF.Max(1f, bodyH), 0f, 1f);
            ScrollOffsetY = ratio * MaxScrollOffsetY;
            return true;
        }

        // Check row click
        if (py >= bodyY && py <= gridY + gridH && px >= gridX && px < trackX)
        {
            long clickedRow = (long)MathF.Floor((ScrollOffsetY + py - bodyY) / RowHeight);
            if (clickedRow >= 0 && clickedRow < TotalRowCount)
            {
                SelectedRowIndex = clickedRow;
                OnRowSelected?.Invoke(clickedRow);
                return true;
            }
        }

        return false;
    }

    public bool HandleMouseMove(float px, float py, bool isMouseDown)
    {
        if (_disposed || !isMouseDown) return false;

        if (_resizingColIndex >= 0 && _resizingColIndex < _columnWidths.Length)
        {
            _columnWidths[_resizingColIndex] = MathF.Max(MinColumnWidth, _resizeStartWidth + (px - _resizeStartX));
            ScrollOffsetX = Math.Clamp(ScrollOffsetX, 0f, MaxScrollOffsetX);
            InvalidateVisual();
            return true;
        }

        if (_isDraggingScrollbar)
        {
            float gridY = Bounds.ActualY;
            float gridH = Bounds.DesiredHeight;
            float bodyY = gridY + HeaderHeight;
            float bodyH = gridH - HeaderHeight;

            float ratio = Math.Clamp((py - bodyY) / MathF.Max(1f, bodyH), 0f, 1f);
            ScrollOffsetY = ratio * MaxScrollOffsetY;
            return true;
        }
        return false;
    }

    public void HandleMouseUp()
    {
        _isDraggingScrollbar = false;
        _resizingColIndex = -1;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        float bodyHeight = MathF.Max(0f, Bounds.DesiredHeight - HeaderHeight);
        VisibleRowCount = (int)MathF.Ceiling(bodyHeight / RowHeight) + 1;
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        base.Arrange(finalBounds);
        if (_source != null && _columnWidths.Length == _source.Columns.Count)
        {
            // Keep equal auto-fit on initial arrange if sum was never customized beyond initial width
        }
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsVisible) return;
        base.Render(canvas);

        if (_source == null || _source.Columns.Count == 0) return;

        float gridX = Bounds.ActualX;
        float gridY = Bounds.ActualY;
        float gridW = Bounds.DesiredWidth;
        float gridH = Bounds.DesiredHeight;

        int colCount = _source.Columns.Count;
        if (_columnWidths.Length != colCount)
        {
            _columnWidths = new float[colCount];
            float defaultW = MathF.Max(MinColumnWidth, gridW / MathF.Max(1, colCount));
            Array.Fill(_columnWidths, defaultW);
        }

        canvas.Save();
        _clipPath.Clear();
        _clipPath.AddRect(gridX, gridY, gridW, gridH);
        canvas.ClipPath(_clipPath);

        // 1. Render Column Headers
        _scratchPath.Clear();
        _scratchPath.AddRect(gridX, gridY, gridW, HeaderHeight);
        canvas.FillPath(_scratchPath, new Paint(HeaderBg.ToRgba32(), PaintStyle.Fill));

        var headerTextPaint = new Paint(Color4.GlacierBlue.ToRgba32(), PaintStyle.Fill);
        var gridLinePaint = new Paint(GridLineColor.ToRgba32(), PaintStyle.Stroke, 1f);

        _gridLinesPath.Clear();
        float cx = gridX - ScrollOffsetX;
        for (int c = 0; c < colCount; c++)
        {
            float cw = _columnWidths[c];
            if (cx + cw >= gridX && cx <= gridX + gridW)
            {
                canvas.DrawText(_source.Columns[c].Name.AsSpan(), cx + 8f, gridY + 20f, s_headerFont, headerTextPaint);
                if (c == _sortColumnIndex)
                {
                    string marker = _sortDescending ? "v" : "^";
                    canvas.DrawText(marker.AsSpan(), cx + cw - 16f, gridY + 20f, s_headerFont, headerTextPaint);
                }
            }
            _gridLinesPath.AddLine(cx, gridY, cx, gridY + gridH);
            cx += cw;
        }
        _gridLinesPath.AddLine(cx, gridY, cx, gridY + gridH);
        _gridLinesPath.AddLine(gridX, gridY + HeaderHeight, gridX + gridW, gridY + HeaderHeight);

        // 2. Render Virtualized Rows
        long totalRows = TotalRowCount;
        if (totalRows == 0)
        {
            canvas.DrawPath(_gridLinesPath, gridLinePaint);
            canvas.Restore();
            return;
        }

        float bodyY = gridY + HeaderHeight;
        float bodyH = gridH - HeaderHeight;

        long startRow = (long)MathF.Floor(ScrollOffsetY / RowHeight);
        startRow = Math.Clamp(startRow, 0, totalRows);
        int rowsToRender = (int)Math.Min((long)VisibleRowCount + 2L, Math.Max(0L, totalRows - startRow));

        var rowEvenPaint = new Paint(RowBgEven.ToRgba32(), PaintStyle.Fill);
        var rowOddPaint = new Paint(RowBgOdd.ToRgba32(), PaintStyle.Fill);
        _cellTextPaint = new Paint(TextColor.ToRgba32(), PaintStyle.Fill);
        var selBarPaint = new Paint(Color4.GlacierBlue.ToRgba32(), PaintStyle.Fill);

        _evenRowsPath.Clear();
        _oddRowsPath.Clear();

        float scrollMod = ScrollOffsetY % RowHeight;
        long? selectedDrawRow = null;
        float selectedDrawY = 0f;

        for (int r = 0; r < rowsToRender; r++)
        {
            long rowIndex = startRow + r;
            if (rowIndex >= totalRows) break;

            float rowY = bodyY + (r * RowHeight) - scrollMod;
            if (rowIndex == SelectedRowIndex)
            {
                selectedDrawRow = rowIndex;
                selectedDrawY = rowY;
            }
            else if ((rowIndex & 1L) == 0L)
            {
                _evenRowsPath.AddRect(gridX, rowY, gridW, RowHeight);
            }
            else
            {
                _oddRowsPath.AddRect(gridX, rowY, gridW, RowHeight);
            }

            _gridLinesPath.AddLine(gridX, rowY + RowHeight, gridX + gridW, rowY + RowHeight);
        }

        if (_evenRowsPath.VerbCount > 0) canvas.FillPath(_evenRowsPath, rowEvenPaint);
        if (_oddRowsPath.VerbCount > 0) canvas.FillPath(_oddRowsPath, rowOddPaint);
        if (selectedDrawRow.HasValue)
        {
            _scratchPath.Clear();
            _scratchPath.AddRect(gridX, selectedDrawY, gridW, RowHeight);
            canvas.FillPath(_scratchPath, _selPaint);

            _scratchPath.Clear();
            _scratchPath.AddRect(gridX, selectedDrawY, 4f, RowHeight);
            canvas.FillPath(_scratchPath, selBarPaint);
        }

        for (int r = 0; r < rowsToRender; r++)
        {
            long displayRow = startRow + r;
            if (displayRow >= totalRows) break;
            long srcRow = ResolveSourceRow(displayRow);

            float rowY = bodyY + (r * RowHeight) - scrollMod;
            float cellX = gridX - ScrollOffsetX;
            for (int c = 0; c < colCount; c++)
            {
                float cw = _columnWidths[c];
                if (cellX + cw >= gridX && cellX <= gridX + gridW)
                {
                    RenderCell(canvas, _source.Columns[c], srcRow, cellX + 8f, rowY + 19f);
                }
                cellX += cw;
            }
        }

        canvas.DrawPath(_gridLinesPath, gridLinePaint);

        // 3. Render Vertical Scrollbar
        float trackW = 12f;
        float trackX = gridX + gridW - trackW;
        float trackY = bodyY;
        float trackH = bodyH;

        _scratchPath.Clear();
        _scratchPath.AddRect(trackX, trackY, trackW, trackH);
        canvas.FillPath(_scratchPath, _trackPaint);

        float viewRatio = trackH / MathF.Max(trackH, TotalRowCount * RowHeight);
        float thumbH = Math.Clamp(trackH * viewRatio, 24f, trackH);
        float scrollRatio = MaxScrollOffsetY > 0 ? Math.Clamp(ScrollOffsetY / MaxScrollOffsetY, 0f, 1f) : 0f;
        float thumbY = trackY + scrollRatio * (trackH - thumbH);

        var thumbColor = _isDraggingScrollbar ? Color4.GlacierBlue.ToRgba32() : new Rgba32(70, 95, 130, 220);
        _scratchPath.Clear();
        _scratchPath.AddRect(trackX + 2f, thumbY, trackW - 4f, thumbH);
        canvas.FillPath(_scratchPath, new Paint(thumbColor, PaintStyle.Fill));

        canvas.Restore();
    }

    private static readonly string[] s_intStrings = InitializeIntStrings();
    private static string[] InitializeIntStrings()
    {
        var arr = new string[1024];
        for (int i = 0; i < arr.Length; i++) arr[i] = i.ToString();
        return arr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DrawSpan(IGraphicsCanvas canvas, ReadOnlySpan<char> chars, float x, float y)
    {
        canvas.DrawText(chars, x, y, s_cellFont, _cellTextPaint);
    }

    private void RenderCell(IGraphicsCanvas canvas, ISeries col, long rowIndex, float x, float y)
    {
        if ((ulong)rowIndex >= (ulong)col.Length) return;
        int idx = (int)rowIndex;

        if (col.ValidityMask.IsNull(idx))
        {
            canvas.DrawText("null".AsSpan(), x, y, s_cellFont, _cellTextPaint);
            return;
        }

        Span<char> charBuffer = stackalloc char[64];
        int written;

        if (col is Series<int> intCol)
        {
            int intVal = intCol[idx];
            if ((uint)intVal < (uint)s_intStrings.Length)
            {
                canvas.DrawText(s_intStrings[intVal].AsSpan(), x, y, s_cellFont, _cellTextPaint);
                return;
            }
            if (intVal.TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; }
        }
        else if (col is Series<float> floatCol)
        {
            if (floatCol[idx].TryFormat(charBuffer, out written, "G6", CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; }
        }
        else if (col is Series<double> dblCol)
        {
            if (dblCol[idx].TryFormat(charBuffer, out written, "G6", CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; }
        }
        else if (col is Series<long> longCol)
        {
            if (longCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; }
        }
        else if (col is CategoricalSeries catCol)
        {
            uint code = catCol[idx];
            string catText = code < (uint)catCol.RevMap.Length ? catCol.RevMap[code] : "Unknown";
            canvas.DrawText(catText.AsSpan(), x, y, s_cellFont, _cellTextPaint);
            return;
        }
        else if (col is Utf8StringSeries utf8Col)
        {
            ReadOnlySpan<byte> utf8 = utf8Col.GetStringSpan(idx);
            if (utf8.IsEmpty) return;

            int charCount = Encoding.UTF8.GetCharCount(utf8);
            char[]? rented = null;
            Span<char> decoded = charCount <= 256 ? stackalloc char[256] : (rented = ArrayPool<char>.Shared.Rent(charCount));
            try
            {
                int decodedLen = Encoding.UTF8.GetChars(utf8, decoded);
                DrawSpan(canvas, decoded[..decodedLen], x, y);
            }
            finally
            {
                if (rented is not null) ArrayPool<char>.Shared.Return(rented);
            }
            return;
        }
        else if (col is Series<uint> uintCol) { if (uintCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<ulong> ulongCol) { if (ulongCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<bool> boolCol) { if (boolCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<sbyte> sbyteCol) { if (sbyteCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<byte> byteCol) { if (byteCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<short> shortCol) { if (shortCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<ushort> ushortCol) { if (ushortCol[idx].TryFormat(charBuffer, out written)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<decimal> decCol) { if (decCol[idx].TryFormat(charBuffer, out written, default, CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<DateTime> dtCol) { if (dtCol[idx].TryFormat(charBuffer, out written, "O", CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<DateTimeOffset> dtoCol) { if (dtoCol[idx].TryFormat(charBuffer, out written, "O", CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }
        else if (col is Series<TimeSpan> tsCol) { if (tsCol[idx].TryFormat(charBuffer, out written, "c", CultureInfo.InvariantCulture)) { DrawSpan(canvas, charBuffer[..written], x, y); return; } }

        object? val = col.Get(idx);
        string fallbackText = val?.ToString() ?? "null";
        canvas.DrawText(fallbackText.AsSpan(), x, y, s_cellFont, _cellTextPaint);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source = null;
        OnRowSelected = null;
        _sortedRowMap = null;
        _clipPath.Clear();
        _scratchPath.Clear();
        _evenRowsPath.Clear();
        _oddRowsPath.Clear();
        _gridLinesPath.Clear();
    }
}
