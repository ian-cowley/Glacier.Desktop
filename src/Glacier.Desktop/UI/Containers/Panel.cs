namespace Glacier.Desktop.UI.Containers;

using System;
using System.Collections;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Base multi-child container for desktop layouts. Supports <see cref="VisualNode.ClipToBounds"/>,
/// <see cref="VisualNode.ZIndex"/> ordering, and Taffy-grade <see cref="LayoutStyle"/> Flex/Grid dispatch.
/// </summary>
public class Panel : VisualNode, IEnumerable<VisualNode>
{
    protected readonly List<VisualNode> _children = new();
    private VectorPath? _clipPath;

    public IReadOnlyList<VisualNode> Children => _children;

    public override int GetVisualChildCount() => _children.Count;
    public override VisualNode GetVisualChild(int index) => _children[index];

    public void Add(VisualNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.Parent = this;
        _children.Add(child);
        InvalidateMeasure();
    }

    public virtual bool Remove(VisualNode child)
    {
        if (_children.Remove(child))
        {
            child.Parent = null;
            InvalidateMeasure();
            return true;
        }
        return false;
    }

    public virtual void Clear()
    {
        foreach (var c in _children) c.Parent = null;
        _children.Clear();
        InvalidateMeasure();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        if (HasLayoutStyle && LayoutStyle.Display == DisplayMode.Flex)
        {
            FlexLayoutEngine.Measure(this, availableWidth, availableHeight);
            return;
        }
        if (HasLayoutStyle && LayoutStyle.Display == DisplayMode.Grid)
        {
            GridLayoutEngine.Measure(this, availableWidth, availableHeight);
            return;
        }

        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].Measure(availableWidth, availableHeight);
        }
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        base.Arrange(finalBounds);
        if (HasLayoutStyle && LayoutStyle.Display == DisplayMode.Flex)
        {
            FlexLayoutEngine.Arrange(this, Bounds);
            return;
        }
        if (HasLayoutStyle && LayoutStyle.Display == DisplayMode.Grid)
        {
            GridLayoutEngine.Arrange(this, Bounds);
            return;
        }

        var innerBounds = new LayoutBox(
            MathF.Max(0f, Bounds.DesiredWidth - Padding.Horizontal),
            MathF.Max(0f, Bounds.DesiredHeight - Padding.Vertical),
            Bounds.ActualX + Padding.Left,
            Bounds.ActualY + Padding.Top);
        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].Arrange(innerBounds);
        }
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        base.Render(canvas);
        if (!IsVisible || Opacity <= 0.001f) return;

        if (ClipToBounds)
        {
            canvas.Save();
            _clipPath ??= new VectorPath(4);
            _clipPath.Clear();
            _clipPath.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight);
            canvas.ClipPath(_clipPath);
        }

        bool hasZ = false;
        for (int i = 0; i < _children.Count; i++)
        {
            if (_children[i].ZIndex != 0) { hasZ = true; break; }
        }

        if (!hasZ)
        {
            for (int i = 0; i < _children.Count; i++)
            {
                _children[i].Render(canvas);
            }
        }
        else
        {
            // Stable order by ZIndex without modifying _children
            Span<int> indices = _children.Count <= 64 ? stackalloc int[_children.Count] : new int[_children.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            for (int i = 1; i < indices.Length; i++)
            {
                int key = indices[i];
                int keyZ = _children[key].ZIndex;
                int j = i - 1;
                while (j >= 0 && _children[indices[j]].ZIndex > keyZ)
                {
                    indices[j + 1] = indices[j];
                    j--;
                }
                indices[j + 1] = key;
            }
            for (int i = 0; i < indices.Length; i++)
            {
                _children[indices[i]].Render(canvas);
            }
        }

        if (ClipToBounds)
        {
            canvas.Restore();
        }
    }

    public override VisualNode? HitTest(float px, float py)
    {
        if (!IsVisible) return null;
        if (ClipToBounds &&
            (px < Bounds.ActualX || px > Bounds.ActualX + Bounds.DesiredWidth ||
             py < Bounds.ActualY || py > Bounds.ActualY + Bounds.DesiredHeight))
        {
            return null;
        }

        for (int i = _children.Count - 1; i >= 0; i--)
        {
            var hit = _children[i].HitTest(px, py);
            if (hit != null) return hit;
        }
        return base.HitTest(px, py);
    }

    public IEnumerator<VisualNode> GetEnumerator() => _children.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
