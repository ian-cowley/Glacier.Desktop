namespace Glacier.Desktop.UI;

using System;
using Glacier.Desktop.Layout;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

[Flags]
public enum VisualDirtyFlags : byte
{
    None = 0,
    Measure = 1 << 0,
    Arrange = 1 << 1,
    Visual = 1 << 2,
    Subtree = 1 << 3,
    All = Measure | Arrange | Visual | Subtree
}

public enum CursorKind : byte
{
    Arrow = 0,
    Hand = 1,
    IBeam = 2,
    SizeWE = 3,
    SizeNS = 4
}

/// <summary>
/// Retained visual element in the Glacier.Desktop UI visual tree with dirty-subtree invalidation,
/// min/max constraints, clipping, focus/tabbing, and Flex/Grid <see cref="Layout.LayoutStyle"/>.
/// </summary>
public abstract class VisualNode
{
    public LayoutBox Bounds;
    private Thickness _margin = Thickness.Zero;
    private Thickness _padding = Thickness.Zero;
    private Color4 _backgroundColor = Color4.Transparent;
    private bool _isVisible = true;
    private bool _isEnabled = true;
    private bool _isFocused;
    private float _minWidth;
    private float _maxWidth = float.PositiveInfinity;
    private float _minHeight;
    private float _maxHeight = float.PositiveInfinity;
    private float _opacity = 1.0f;
    private int _zIndex;
    private bool _clipToBounds;
    private LayoutStyle? _layoutStyle;
    private LayoutCache? _layoutCache;

    public VisualDirtyFlags DirtyFlags { get; protected set; } = VisualDirtyFlags.All;

    public Thickness Margin
    {
        get => _margin;
        set { if (_margin != value) { _margin = value; InvalidateMeasure(); } }
    }

    public Thickness Padding
    {
        get => _padding;
        set { if (_padding != value) { _padding = value; InvalidateMeasure(); } }
    }

    public Color4 BackgroundColor
    {
        get => _backgroundColor;
        set { if (_backgroundColor != value) { _backgroundColor = value; InvalidateVisual(); } }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set { if (_isVisible != value) { _isVisible = value; InvalidateMeasure(); } }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { if (_isEnabled != value) { _isEnabled = value; InvalidateVisual(); } }
    }

    public bool Focusable { get; set; }
    public int TabIndex { get; set; }

    public bool IsFocused
    {
        get => _isFocused;
        internal set
        {
            if (_isFocused != value)
            {
                _isFocused = value;
                if (value) OnGotFocus(); else OnLostFocus();
                InvalidateVisual();
            }
        }
    }

    public float MinWidth
    {
        get => _minWidth;
        set { _minWidth = MathF.Max(0f, value); InvalidateMeasure(); }
    }

    public float MaxWidth
    {
        get => _maxWidth;
        set { _maxWidth = MathF.Max(0f, value); InvalidateMeasure(); }
    }

    public float MinHeight
    {
        get => _minHeight;
        set { _minHeight = MathF.Max(0f, value); InvalidateMeasure(); }
    }

    public float MaxHeight
    {
        get => _maxHeight;
        set { _maxHeight = MathF.Max(0f, value); InvalidateMeasure(); }
    }

    public bool ClipToBounds
    {
        get => _clipToBounds;
        set { if (_clipToBounds != value) { _clipToBounds = value; InvalidateVisual(); } }
    }

    public float Opacity
    {
        get => _opacity;
        set { _opacity = Math.Clamp(value, 0f, 1f); InvalidateVisual(); }
    }

    public int ZIndex
    {
        get => _zIndex;
        set { if (_zIndex != value) { _zIndex = value; InvalidateArrange(); } }
    }

    public LayoutStyle LayoutStyle
    {
        get => _layoutStyle ??= new LayoutStyle();
        set { _layoutStyle = value; InvalidateMeasure(); }
    }

    internal bool HasLayoutStyle => _layoutStyle is not null;
    internal LayoutCache LayoutCache => _layoutCache ??= new LayoutCache();

    public VisualNode? Parent { get; internal set; }

    protected float _explicitWidth = float.NaN;
    protected float _explicitHeight = float.NaN;
    private VectorPath? _bgPath;

    public float Width
    {
        get => _explicitWidth;
        set
        {
            _explicitWidth = value;
            Bounds.DesiredWidth = value;
            InvalidateMeasure();
        }
    }

    public float Height
    {
        get => _explicitHeight;
        set
        {
            _explicitHeight = value;
            Bounds.DesiredHeight = value;
            InvalidateMeasure();
        }
    }

    public float ActualX => Bounds.ActualX;
    public float ActualY => Bounds.ActualY;
    public float ActualWidth => Bounds.DesiredWidth;
    public float ActualHeight => Bounds.DesiredHeight;

    public void InvalidateMeasure()
    {
        DirtyFlags |= VisualDirtyFlags.Measure | VisualDirtyFlags.Arrange | VisualDirtyFlags.Visual;
        _layoutCache?.Invalidate();
        PropagateSubtreeDirty();
    }

    public void InvalidateArrange()
    {
        DirtyFlags |= VisualDirtyFlags.Arrange | VisualDirtyFlags.Visual;
        PropagateSubtreeDirty();
    }

    public void InvalidateVisual()
    {
        DirtyFlags |= VisualDirtyFlags.Visual;
        PropagateSubtreeDirty();
    }

    public void ClearDirtyFlags()
    {
        DirtyFlags = VisualDirtyFlags.None;
    }

    private void PropagateSubtreeDirty()
    {
        var p = Parent;
        while (p != null)
        {
            if ((p.DirtyFlags & VisualDirtyFlags.Subtree) != 0)
            {
                break;
            }
            p.DirtyFlags |= VisualDirtyFlags.Subtree;
            p = p.Parent;
        }
    }

    protected (float Width, float Height) ClampDesiredSize(float w, float h)
    {
        float cw = Math.Clamp(MathF.Max(0f, w), _minWidth, MathF.Max(_minWidth, _maxWidth));
        float ch = Math.Clamp(MathF.Max(0f, h), _minHeight, MathF.Max(_minHeight, _maxHeight));
        return (cw, ch);
    }

    protected Color4 ApplyOpacity(Color4 color)
    {
        if (_opacity >= 0.999f) return color;
        byte a = (byte)Math.Clamp((int)MathF.Round(color.A * _opacity), 0, 255);
        return new Color4(color.R, color.G, color.B, a);
    }

    public virtual int GetVisualChildCount() => 0;
    public virtual VisualNode GetVisualChild(int index) => throw new ArgumentOutOfRangeException(nameof(index));

    public virtual void Measure(float availableWidth, float availableHeight)
    {
        float w = !float.IsNaN(_explicitWidth) && _explicitWidth > 0 ? _explicitWidth : availableWidth - Margin.Horizontal;
        float h = !float.IsNaN(_explicitHeight) && _explicitHeight > 0 ? _explicitHeight : availableHeight - Margin.Vertical;
        var (cw, ch) = ClampDesiredSize(w, h);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public virtual void Arrange(in LayoutBox finalBounds)
    {
        Bounds.ActualX = finalBounds.ActualX + Margin.Left;
        Bounds.ActualY = finalBounds.ActualY + Margin.Top;
        float w = !float.IsNaN(_explicitWidth) && _explicitWidth > 0
            ? _explicitWidth
            : MathF.Max(0f, finalBounds.DesiredWidth - Margin.Horizontal);
        float h = !float.IsNaN(_explicitHeight) && _explicitHeight > 0
            ? _explicitHeight
            : MathF.Max(0f, finalBounds.DesiredHeight - Margin.Vertical);
        var (cw, ch) = ClampDesiredSize(w, h);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
        DirtyFlags &= ~VisualDirtyFlags.Arrange;
    }

    public virtual void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible || _opacity <= 0.001f) return;

        if (BackgroundColor.A > 0)
        {
            _bgPath ??= new VectorPath(4);
            _bgPath.Clear();
            _bgPath.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight);
            canvas.FillPath(_bgPath, new Paint(ApplyOpacity(BackgroundColor).ToRgba32(), PaintStyle.Fill));
        }
    }

    public virtual VisualNode? HitTest(float px, float py)
    {
        if (!IsVisible) return null;
        if (px >= Bounds.ActualX && px <= Bounds.ActualX + Bounds.DesiredWidth &&
            py >= Bounds.ActualY && py <= Bounds.ActualY + Bounds.DesiredHeight)
        {
            return this;
        }
        return null;
    }

    public virtual CursorKind GetPreferredCursor(float px, float py) => CursorKind.Arrow;

    public virtual bool OnPointerDown(float px, float py, int button, int clickCount = 1) => false;
    public virtual bool OnPointerMove(float px, float py, bool isLeftButtonDown) => false;
    public virtual bool OnPointerUp(float px, float py, int button) => false;
    public virtual bool OnPointerWheel(float px, float py, float deltaY) => false;
    public virtual bool OnKeyDown(int virtualKey, Windowing.InputModifiers modifiers) => false;
    public virtual bool OnKeyUp(int virtualKey, Windowing.InputModifiers modifiers) => false;
    public virtual bool OnTextInput(int codePoint) => false;
    public virtual bool OnImeComposition(string? text, bool isCommit) => false;
    public virtual (float X, float Y, float Height)? GetCaretScreenRect() => null;

    protected virtual void OnGotFocus() { }
    protected virtual void OnLostFocus() { }
}
