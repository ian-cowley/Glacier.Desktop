namespace Glacier.Desktop.UI.Containers;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

public enum SplitOrientation : byte
{
    Horizontal = 0, // Left | Right
    Vertical = 1    // Top / Bottom
}

/// <summary>
/// Two-pane resizable split container with draggable splitter handle and <see cref="CursorKind"/> feedback.
/// </summary>
public class SplitView : VisualNode
{
    private VisualNode? _firstPane;
    private VisualNode? _secondPane;
    private readonly VectorPath _splitterPath = new(4);
    private bool _dragging;
    private bool _hoveredSplitter;

    public VisualNode? FirstPane
    {
        get => _firstPane;
        set { if (_firstPane != null) _firstPane.Parent = null; _firstPane = value; if (_firstPane != null) _firstPane.Parent = this; InvalidateMeasure(); }
    }

    public VisualNode? SecondPane
    {
        get => _secondPane;
        set { if (_secondPane != null) _secondPane.Parent = null; _secondPane = value; if (_secondPane != null) _secondPane.Parent = this; InvalidateMeasure(); }
    }

    public SplitOrientation Orientation { get; set; } = SplitOrientation.Horizontal;
    public float SplitRatio { get; set; } = 0.5f;
    public float MinPaneSize { get; set; } = 60f;
    public float SplitterThickness { get; set; } = 6f;

    public override int GetVisualChildCount() => (_firstPane != null ? 1 : 0) + (_secondPane != null ? 1 : 0);
    public override VisualNode GetVisualChild(int index)
    {
        if (index == 0 && _firstPane != null) return _firstPane;
        if ((index == 0 && _firstPane == null && _secondPane != null) || (index == 1 && _firstPane != null && _secondPane != null))
            return _secondPane!;
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    private float ComputeFirstSize(float usable)
    {
        float minFirst = MathF.Min(MinPaneSize, usable * 0.5f);
        float maxFirst = MathF.Max(minFirst, usable - minFirst);
        return Math.Clamp(usable * SplitRatio, minFirst, maxFirst);
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        float w = Bounds.DesiredWidth;
        float h = Bounds.DesiredHeight;
        float usable = MathF.Max(0f, (Orientation == SplitOrientation.Horizontal ? w : h) - SplitterThickness);
        float firstSize = ComputeFirstSize(usable);
        float secondSize = MathF.Max(0f, usable - firstSize);

        if (Orientation == SplitOrientation.Horizontal)
        {
            _firstPane?.Measure(firstSize, h);
            _secondPane?.Measure(secondSize, h);
        }
        else
        {
            _firstPane?.Measure(w, firstSize);
            _secondPane?.Measure(w, secondSize);
        }
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        base.Arrange(finalBounds);
        float x = Bounds.ActualX;
        float y = Bounds.ActualY;
        float w = Bounds.DesiredWidth;
        float h = Bounds.DesiredHeight;
        float usable = MathF.Max(0f, (Orientation == SplitOrientation.Horizontal ? w : h) - SplitterThickness);
        float firstSize = ComputeFirstSize(usable);
        float secondSize = MathF.Max(0f, usable - firstSize);

        if (Orientation == SplitOrientation.Horizontal)
        {
            _firstPane?.Arrange(new LayoutBox(firstSize, h, x, y));
            _secondPane?.Arrange(new LayoutBox(secondSize, h, x + firstSize + SplitterThickness, y));
        }
        else
        {
            _firstPane?.Arrange(new LayoutBox(w, firstSize, x, y));
            _secondPane?.Arrange(new LayoutBox(w, secondSize, x, y + firstSize + SplitterThickness));
        }
    }

    private bool IsOverSplitter(float px, float py)
    {
        float usable = MathF.Max(0f, (Orientation == SplitOrientation.Horizontal ? Bounds.DesiredWidth : Bounds.DesiredHeight) - SplitterThickness);
        float firstSize = ComputeFirstSize(usable);

        if (Orientation == SplitOrientation.Horizontal)
        {
            float sx = Bounds.ActualX + firstSize;
            return px >= sx - 2f && px <= sx + SplitterThickness + 2f && py >= Bounds.ActualY && py <= Bounds.ActualY + Bounds.DesiredHeight;
        }
        else
        {
            float sy = Bounds.ActualY + firstSize;
            return py >= sy - 2f && py <= sy + SplitterThickness + 2f && px >= Bounds.ActualX && px <= Bounds.ActualX + Bounds.DesiredWidth;
        }
    }

    public override CursorKind GetPreferredCursor(float px, float py)
    {
        if (_dragging || IsOverSplitter(px, py))
            return Orientation == SplitOrientation.Horizontal ? CursorKind.SizeWE : CursorKind.SizeNS;
        return CursorKind.Arrow;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0 || !IsOverSplitter(px, py)) return false;
        if (clickCount >= 2)
        {
            SplitRatio = 0.5f;
            InvalidateArrange();
            return true;
        }
        _dragging = true;
        return true;
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
    {
        bool over = IsOverSplitter(px, py);
        if (_hoveredSplitter != over)
        {
            _hoveredSplitter = over;
            InvalidateVisual();
        }
        if (!_dragging || !isLeftButtonDown) return false;

        float total = MathF.Max(1f, (Orientation == SplitOrientation.Horizontal ? Bounds.DesiredWidth : Bounds.DesiredHeight) - SplitterThickness);
        float pos = Orientation == SplitOrientation.Horizontal ? (px - Bounds.ActualX) : (py - Bounds.ActualY);
        float minFrac = Math.Clamp(MinPaneSize / total, 0f, 0.45f);
        SplitRatio = Math.Clamp(pos / total, minFrac, 1f - minFrac);
        InvalidateMeasure();
        return true;
    }

    public override bool OnPointerUp(float px, float py, int button)
    {
        if (_dragging)
        {
            _dragging = false;
            return true;
        }
        return false;
    }

    public override VisualNode? HitTest(float px, float py)
    {
        if (!IsVisible) return null;
        if (IsOverSplitter(px, py)) return this;
        var h2 = _secondPane?.HitTest(px, py);
        if (h2 != null) return h2;
        var h1 = _firstPane?.HitTest(px, py);
        if (h1 != null) return h1;
        return base.HitTest(px, py);
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible) return;
        base.Render(canvas);
        _firstPane?.Render(canvas);
        _secondPane?.Render(canvas);

        float usable = MathF.Max(0f, (Orientation == SplitOrientation.Horizontal ? Bounds.DesiredWidth : Bounds.DesiredHeight) - SplitterThickness);
        float firstSize = Math.Clamp(usable * SplitRatio, MathF.Min(MinPaneSize, usable * 0.5f), MathF.Max(0f, usable - MinPaneSize));
        _splitterPath.Clear();
        if (Orientation == SplitOrientation.Horizontal)
            _splitterPath.AddRect(Bounds.ActualX + firstSize, Bounds.ActualY, SplitterThickness, Bounds.DesiredHeight);
        else
            _splitterPath.AddRect(Bounds.ActualX, Bounds.ActualY + firstSize, Bounds.DesiredWidth, SplitterThickness);

        Color4 color = (_dragging || _hoveredSplitter) ? GlacierTheme.Accent : GlacierTheme.Border;
        canvas.FillPath(_splitterPath, new Paint(color.ToRgba32(), PaintStyle.Fill));
    }
}
