namespace Glacier.Desktop.UI.Controls;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

public sealed class TreeNodeItem
{
    public string Header { get; set; }
    public bool IsExpanded { get; set; }
    public object? Tag { get; set; }
    public List<TreeNodeItem> Children { get; } = new();
    public bool HasChildren => Children.Count > 0;

    public TreeNodeItem(string header, object? tag = null, bool isExpanded = false)
    {
        Header = header ?? string.Empty;
        Tag = tag;
        IsExpanded = isExpanded;
    }

    public TreeNodeItem AddChild(string header, object? tag = null, bool isExpanded = false)
    {
        var child = new TreeNodeItem(header, tag, isExpanded);
        Children.Add(child);
        return child;
    }
}

/// <summary>
/// Virtualized hierarchical TreeView rendering only visible rows in <c>O(visible)</c> time.
/// </summary>
public class TreeView : VisualNode
{
    private readonly record struct FlatRow(TreeNodeItem Node, int Depth);

    private readonly List<TreeNodeItem> _roots = new();
    private readonly List<FlatRow> _flatVisible = new();
    private bool _flatDirty = true;
    private readonly VectorPath _clipPath = new(4);
    private readonly VectorPath _path = new(16);

    public IList<TreeNodeItem> Roots => _roots;
    public float RowHeight { get; set; } = 24f;
    public float IndentSize { get; set; } = 16f;
    public float ScrollOffsetY { get; set; }
    public TreeNodeItem? SelectedItem { get; private set; }
    public int VisibleCount
    {
        get
        {
            EnsureFlattened();
            return _flatVisible.Count;
        }
    }

    public event Action<TreeNodeItem?>? SelectionChanged;

    public TreeView()
    {
        BackgroundColor = GlacierTheme.SurfaceBase;
        ClipToBounds = true;
        Focusable = true;
    }

    public void RefreshHierarchy()
    {
        _flatDirty = true;
        InvalidateVisual();
    }

    private void EnsureFlattened()
    {
        if (!_flatDirty) return;
        _flatVisible.Clear();
        for (int i = 0; i < _roots.Count; i++)
        {
            FlattenRecursive(_roots[i], 0);
        }
        _flatDirty = false;
    }

    private void FlattenRecursive(TreeNodeItem node, int depth)
    {
        _flatVisible.Add(new FlatRow(node, depth));
        if (node.IsExpanded)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                FlattenRecursive(node.Children[i], depth + 1);
            }
        }
    }

    public float MaxScrollOffsetY
    {
        get
        {
            EnsureFlattened();
            return MathF.Max(0f, _flatVisible.Count * RowHeight - Bounds.DesiredHeight);
        }
    }

    public override bool OnPointerWheel(float px, float py, float deltaY)
    {
        if (MaxScrollOffsetY <= 0f) return false;
        ScrollOffsetY = Math.Clamp(ScrollOffsetY - deltaY, 0f, MaxScrollOffsetY);
        InvalidateVisual();
        return true;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0) return false;
        EnsureFlattened();
        int idx = (int)MathF.Floor((ScrollOffsetY + py - Bounds.ActualY) / RowHeight);
        if (idx < 0 || idx >= _flatVisible.Count) return false;

        var row = _flatVisible[idx];
        float chevronX = Bounds.ActualX + 8f + row.Depth * IndentSize;
        if (row.Node.HasChildren && (px <= chevronX + 14f || clickCount >= 2))
        {
            row.Node.IsExpanded = !row.Node.IsExpanded;
            _flatDirty = true;
        }

        if (!ReferenceEquals(SelectedItem, row.Node))
        {
            SelectedItem = row.Node;
            SelectionChanged?.Invoke(SelectedItem);
        }
        InvalidateVisual();
        return true;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        EnsureFlattened();
        if (_flatVisible.Count == 0) return false;

        int selIdx = -1;
        for (int i = 0; i < _flatVisible.Count; i++)
        {
            if (ReferenceEquals(_flatVisible[i].Node, SelectedItem)) { selIdx = i; break; }
        }

        switch (virtualKey)
        {
            case 0x26: // Up
                selIdx = Math.Max(0, selIdx <= 0 ? 0 : selIdx - 1);
                SelectedItem = _flatVisible[selIdx].Node;
                SelectionChanged?.Invoke(SelectedItem);
                InvalidateVisual();
                return true;
            case 0x28: // Down
                selIdx = Math.Min(_flatVisible.Count - 1, selIdx < 0 ? 0 : selIdx + 1);
                SelectedItem = _flatVisible[selIdx].Node;
                SelectionChanged?.Invoke(SelectedItem);
                InvalidateVisual();
                return true;
            case 0x27: // Right (expand)
                if (SelectedItem != null && SelectedItem.HasChildren && !SelectedItem.IsExpanded)
                {
                    SelectedItem.IsExpanded = true;
                    _flatDirty = true;
                    InvalidateVisual();
                }
                return true;
            case 0x25: // Left (collapse)
                if (SelectedItem != null && SelectedItem.IsExpanded)
                {
                    SelectedItem.IsExpanded = false;
                    _flatDirty = true;
                    InvalidateVisual();
                }
                return true;
        }
        return false;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible) return;
        base.Render(canvas);
        EnsureFlattened();

        canvas.Save();
        _clipPath.Clear();
        _clipPath.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight);
        canvas.ClipPath(_clipPath);

        int startRow = Math.Max(0, (int)MathF.Floor(ScrollOffsetY / RowHeight));
        int visibleRows = (int)MathF.Ceiling(Bounds.DesiredHeight / RowHeight) + 1;
        int endRow = Math.Min(_flatVisible.Count, startRow + visibleRows);
        var font = FontCache.Get(12f);

        for (int i = startRow; i < endRow; i++)
        {
            var row = _flatVisible[i];
            float ry = Bounds.ActualY + i * RowHeight - ScrollOffsetY;

            if (ReferenceEquals(row.Node, SelectedItem))
            {
                _path.Clear();
                _path.AddRect(Bounds.ActualX, ry, Bounds.DesiredWidth, RowHeight);
                canvas.FillPath(_path, new Paint(GlacierTheme.SelectionBg.ToRgba32(), PaintStyle.Fill));
            }

            float ix = Bounds.ActualX + 8f + row.Depth * IndentSize;
            if (row.Node.HasChildren)
            {
                _path.Clear();
                float cy = ry + RowHeight * 0.5f;
                if (row.Node.IsExpanded)
                {
                    _path.MoveTo(ix, cy - 2f);
                    _path.LineTo(ix + 4f, cy + 3f);
                    _path.LineTo(ix + 8f, cy - 2f);
                }
                else
                {
                    _path.MoveTo(ix + 2f, cy - 4f);
                    _path.LineTo(ix + 7f, cy);
                    _path.LineTo(ix + 2f, cy + 4f);
                }
                canvas.DrawPath(_path, new Paint(GlacierTheme.TextSecondary.ToRgba32(), PaintStyle.Stroke, 1.5f));
            }

            canvas.DrawText(row.Node.Header.AsSpan(), ix + 14f, ry + 16f, font,
                new Paint(GlacierTheme.TextPrimary.ToRgba32(), PaintStyle.Fill));
        }

        canvas.Restore();
    }
}
