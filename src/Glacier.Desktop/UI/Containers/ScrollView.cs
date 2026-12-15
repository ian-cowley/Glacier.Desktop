namespace Glacier.Desktop.UI.Containers;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

public enum ScrollBarVisibility : byte
{
    Auto = 0,
    Visible = 1,
    Hidden = 2
}

/// <summary>
/// Scrollable viewport container supporting vertical/horizontal pixel scrolling,
/// thumb dragging, mouse-wheel routing, and clipped rendering.
/// </summary>
public class ScrollView : VisualNode
{
    private VisualNode? _content;
    private readonly VectorPath _clipPath = new(4);
    private readonly VectorPath _barPath = new(8);
    private bool _draggingVThumb;
    private bool _draggingHThumb;
    private float _dragStartCoord;
    private float _dragStartOffset;

    public VisualNode? Content
    {
        get => _content;
        set
        {
            if (_content != null) _content.Parent = null;
            _content = value;
            if (_content != null) _content.Parent = this;
            ScrollOffsetX = 0f;
            ScrollOffsetY = 0f;
            InvalidateMeasure();
        }
    }

    public ScrollBarVisibility VerticalScrollBarVisibility { get; set; } = ScrollBarVisibility.Auto;
    public ScrollBarVisibility HorizontalScrollBarVisibility { get; set; } = ScrollBarVisibility.Hidden;
    public float ScrollOffsetX { get; set; }
    public float ScrollOffsetY { get; set; }
    public float ScrollBarThickness { get; set; } = 12f;

    public float ContentWidth => _content?.Bounds.DesiredWidth ?? 0f;
    public float ContentHeight => _content?.Bounds.DesiredHeight ?? 0f;

    public float MaxScrollOffsetX => MathF.Max(0f, ContentWidth - ViewportWidth);
    public float MaxScrollOffsetY => MathF.Max(0f, ContentHeight - ViewportHeight);

    private bool ShowVerticalBar => VerticalScrollBarVisibility == ScrollBarVisibility.Visible ||
        (VerticalScrollBarVisibility == ScrollBarVisibility.Auto && ContentHeight > Bounds.DesiredHeight - Padding.Vertical);
    private bool ShowHorizontalBar => HorizontalScrollBarVisibility == ScrollBarVisibility.Visible ||
        (HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && ContentWidth > Bounds.DesiredWidth - Padding.Horizontal);

    private float ViewportWidth => MathF.Max(0f, Bounds.DesiredWidth - Padding.Horizontal - (ShowVerticalBar ? ScrollBarThickness : 0f));
    private float ViewportHeight => MathF.Max(0f, Bounds.DesiredHeight - Padding.Vertical - (ShowHorizontalBar ? ScrollBarThickness : 0f));

    public ScrollView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public override int GetVisualChildCount() => _content != null ? 1 : 0;
    public override VisualNode GetVisualChild(int index) => index == 0 && _content != null ? _content : throw new ArgumentOutOfRangeException(nameof(index));

    public void ScrollBy(float deltaX, float deltaY)
    {
        ScrollOffsetX = Math.Clamp(ScrollOffsetX + deltaX, 0f, MaxScrollOffsetX);
        ScrollOffsetY = Math.Clamp(ScrollOffsetY + deltaY, 0f, MaxScrollOffsetY);
        InvalidateArrange();
    }

    public void BringIntoView(float x, float y, float width, float height)
    {
        float relX = x - (Bounds.ActualX + Padding.Left) + ScrollOffsetX;
        float relY = y - (Bounds.ActualY + Padding.Top) + ScrollOffsetY;
        if (relY < ScrollOffsetY) ScrollOffsetY = Math.Clamp(relY, 0f, MaxScrollOffsetY);
        else if (relY + height > ScrollOffsetY + ViewportHeight) ScrollOffsetY = Math.Clamp(relY + height - ViewportHeight, 0f, MaxScrollOffsetY);

        if (relX < ScrollOffsetX) ScrollOffsetX = Math.Clamp(relX, 0f, MaxScrollOffsetX);
        else if (relX + width > ScrollOffsetX + ViewportWidth) ScrollOffsetX = Math.Clamp(relX + width - ViewportWidth, 0f, MaxScrollOffsetX);
        InvalidateArrange();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        if (_content != null && _content.IsVisible)
        {
            float cw = HorizontalScrollBarVisibility == ScrollBarVisibility.Hidden
                ? MathF.Max(0f, Bounds.DesiredWidth - Padding.Horizontal - (VerticalScrollBarVisibility == ScrollBarVisibility.Visible ? ScrollBarThickness : 0f))
                : float.PositiveInfinity;
            float ch = VerticalScrollBarVisibility == ScrollBarVisibility.Hidden
                ? MathF.Max(0f, Bounds.DesiredHeight - Padding.Vertical)
                : float.PositiveInfinity;
            _content.Measure(cw, ch);
        }
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        base.Arrange(finalBounds);
        ScrollOffsetX = Math.Clamp(ScrollOffsetX, 0f, MaxScrollOffsetX);
        ScrollOffsetY = Math.Clamp(ScrollOffsetY, 0f, MaxScrollOffsetY);

        if (_content != null && _content.IsVisible)
        {
            float cw = HorizontalScrollBarVisibility == ScrollBarVisibility.Hidden
                ? ViewportWidth
                : MathF.Max(ViewportWidth, _content.Bounds.DesiredWidth);
            float ch = VerticalScrollBarVisibility == ScrollBarVisibility.Hidden
                ? ViewportHeight
                : MathF.Max(ViewportHeight, _content.Bounds.DesiredHeight);

            _content.Arrange(new LayoutBox(
                cw,
                ch,
                Bounds.ActualX + Padding.Left - ScrollOffsetX,
                Bounds.ActualY + Padding.Top - ScrollOffsetY));
        }
    }

    public override bool OnPointerWheel(float px, float py, float deltaY)
    {
        if (MaxScrollOffsetY <= 0f && MaxScrollOffsetX <= 0f) return false;
        ScrollBy(0f, -deltaY);
        return true;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0) return false;
        if (ShowVerticalBar)
        {
            float trackX = Bounds.ActualX + Bounds.DesiredWidth - ScrollBarThickness;
            float trackY = Bounds.ActualY;
            float trackH = ViewportHeight;
            if (px >= trackX && px <= Bounds.ActualX + Bounds.DesiredWidth && py >= trackY && py <= trackY + trackH)
            {
                _draggingVThumb = true;
                _dragStartCoord = py;
                _dragStartOffset = ScrollOffsetY;
                float ratio = Math.Clamp((py - trackY) / MathF.Max(1f, trackH), 0f, 1f);
                ScrollOffsetY = ratio * MaxScrollOffsetY;
                InvalidateArrange();
                return true;
            }
        }
        if (ShowHorizontalBar)
        {
            float trackY = Bounds.ActualY + Bounds.DesiredHeight - ScrollBarThickness;
            float trackX = Bounds.ActualX;
            float trackW = ViewportWidth;
            if (py >= trackY && py <= Bounds.ActualY + Bounds.DesiredHeight && px >= trackX && px <= trackX + trackW)
            {
                _draggingHThumb = true;
                _dragStartCoord = px;
                _dragStartOffset = ScrollOffsetX;
                float ratio = Math.Clamp((px - trackX) / MathF.Max(1f, trackW), 0f, 1f);
                ScrollOffsetX = ratio * MaxScrollOffsetX;
                InvalidateArrange();
                return true;
            }
        }
        return false;
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
    {
        if (!isLeftButtonDown) return false;
        if (_draggingVThumb)
        {
            float trackH = MathF.Max(1f, ViewportHeight);
            float delta = (py - _dragStartCoord) / trackH * MathF.Max(trackH, ContentHeight);
            ScrollOffsetY = Math.Clamp(_dragStartOffset + delta, 0f, MaxScrollOffsetY);
            InvalidateArrange();
            return true;
        }
        if (_draggingHThumb)
        {
            float trackW = MathF.Max(1f, ViewportWidth);
            float delta = (px - _dragStartCoord) / trackW * MathF.Max(trackW, ContentWidth);
            ScrollOffsetX = Math.Clamp(_dragStartOffset + delta, 0f, MaxScrollOffsetX);
            InvalidateArrange();
            return true;
        }
        return false;
    }

    public override bool OnPointerUp(float px, float py, int button)
    {
        if (_draggingVThumb || _draggingHThumb)
        {
            _draggingVThumb = false;
            _draggingHThumb = false;
            return true;
        }
        return false;
    }

    public override VisualNode? HitTest(float px, float py)
    {
        if (!IsVisible) return null;
        if (px < Bounds.ActualX || px > Bounds.ActualX + Bounds.DesiredWidth ||
            py < Bounds.ActualY || py > Bounds.ActualY + Bounds.DesiredHeight)
        {
            return null;
        }
        if (ShowVerticalBar && px >= Bounds.ActualX + Bounds.DesiredWidth - ScrollBarThickness) return this;
        if (ShowHorizontalBar && py >= Bounds.ActualY + Bounds.DesiredHeight - ScrollBarThickness) return this;
        var childHit = _content?.HitTest(px, py);
        return childHit ?? this;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        base.Render(canvas);

        canvas.Save();
        _clipPath.Clear();
        _clipPath.AddRect(Bounds.ActualX, Bounds.ActualY, ViewportWidth + Padding.Horizontal, ViewportHeight + Padding.Vertical);
        canvas.ClipPath(_clipPath);
        _content?.Render(canvas);
        canvas.Restore();

        if (ShowVerticalBar)
        {
            float tx = Bounds.ActualX + Bounds.DesiredWidth - ScrollBarThickness;
            float ty = Bounds.ActualY;
            float th = ViewportHeight;
            _barPath.Clear();
            _barPath.AddRect(tx, ty, ScrollBarThickness, th);
            canvas.FillPath(_barPath, new Paint(new Rgba32(18, 22, 30, 210), PaintStyle.Fill));

            float ratio = th / MathF.Max(th, ContentHeight);
            float thumbH = Math.Clamp(th * ratio, 20f, th);
            float thumbY = ty + (MaxScrollOffsetY > 0 ? (ScrollOffsetY / MaxScrollOffsetY) * (th - thumbH) : 0f);
            _barPath.Clear();
            _barPath.AddRoundedRect(tx + 2f, thumbY, ScrollBarThickness - 4f, thumbH, 4f);
            canvas.FillPath(_barPath, new Paint((_draggingVThumb ? GlacierTheme.Accent : new Color4(80, 100, 130, 230)).ToRgba32(), PaintStyle.Fill));
        }

        if (ShowHorizontalBar)
        {
            float tx = Bounds.ActualX;
            float ty = Bounds.ActualY + Bounds.DesiredHeight - ScrollBarThickness;
            float tw = ViewportWidth;
            _barPath.Clear();
            _barPath.AddRect(tx, ty, tw, ScrollBarThickness);
            canvas.FillPath(_barPath, new Paint(new Rgba32(18, 22, 30, 210), PaintStyle.Fill));

            float ratio = tw / MathF.Max(tw, ContentWidth);
            float thumbW = Math.Clamp(tw * ratio, 20f, tw);
            float thumbX = tx + (MaxScrollOffsetX > 0 ? (ScrollOffsetX / MaxScrollOffsetX) * (tw - thumbW) : 0f);
            _barPath.Clear();
            _barPath.AddRoundedRect(thumbX, ty + 2f, thumbW, ScrollBarThickness - 4f, 4f);
            canvas.FillPath(_barPath, new Paint((_draggingHThumb ? GlacierTheme.Accent : new Color4(80, 100, 130, 230)).ToRgba32(), PaintStyle.Fill));
        }
    }
}
