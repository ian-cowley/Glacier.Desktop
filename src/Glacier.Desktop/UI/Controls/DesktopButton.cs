namespace Glacier.Desktop.UI.Controls;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Hardware-accelerated desktop button supporting click events, rounded corners, focus rings, and zero-alloc rendering.
/// </summary>
public class DesktopButton : VisualNode
{
    private string _text = "Button";
    private float _fontSize = 13f;

    public string Text
    {
        get => _text;
        set { _text = value ?? string.Empty; InvalidateMeasure(); }
    }

    public float FontSize
    {
        get => _fontSize;
        set { _fontSize = MathF.Max(1f, value); InvalidateMeasure(); }
    }

    public Color4 TextColor { get; set; } = Color4.White;
    public Color4 BorderColor { get; set; } = Color4.BorderColor;
    public Color4 HoverBackgroundColor { get; set; } = new Color4(45, 55, 75, 255);
    public Color4 HoverBorderColor { get; set; } = Color4.GlacierBlue;
    public Color4 PressedBackgroundColor { get; set; } = new Color4(30, 70, 110, 255);
    public float CornerRadius { get; set; } = 6f;
    public bool IsHovered { get; set; }
    public bool IsPressed { get; set; }
    public Action? OnClick { get; set; }
    private VectorPath? _rectPath;

    public DesktopButton(string text = "Button", Action? onClick = null)
    {
        _text = text ?? "Button";
        OnClick = onClick;
        BackgroundColor = Color4.PanelBackground;
        Padding = new Thickness(14f, 6f);
        Focusable = true;
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (!IsEnabled || button != 0) return false;
        IsPressed = true;
        InvalidateVisual();
        PerformClick();
        return true;
    }

    public override bool OnPointerUp(float px, float py, int button)
    {
        if (IsPressed)
        {
            IsPressed = false;
            InvalidateVisual();
            return true;
        }
        return false;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (!IsEnabled) return false;
        if (virtualKey == 0x20 || virtualKey == 0x0D) // Space or Enter
        {
            PerformClick();
            return true;
        }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var font = FontCache.Get(_fontSize, bold: true);
        float textW = font.MeasureText(_text.AsSpan());
        float rawW = !float.IsNaN(Width) && Width > 0 ? Width : textW + Padding.Horizontal + Margin.Horizontal;
        float rawH = !float.IsNaN(Height) && Height > 0 ? Height : _fontSize + Padding.Vertical + Margin.Vertical + 10f;
        var (cw, ch) = ClampDesiredSize(rawW, rawH);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible || Opacity <= 0.001f) return;

        Color4 currentBg = !IsEnabled
            ? GlacierTheme.SurfaceBase
            : (IsPressed ? PressedBackgroundColor : (IsHovered ? HoverBackgroundColor : BackgroundColor));
        Color4 currentBorder = !IsEnabled
            ? GlacierTheme.Border
            : ((IsFocused || IsHovered || IsPressed) ? HoverBorderColor : BorderColor);

        _rectPath ??= new VectorPath(24);
        _rectPath.Clear();
        _rectPath.AddRoundedRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight, CornerRadius);

        canvas.FillPath(_rectPath, new Paint(ApplyOpacity(currentBg).ToRgba32(), PaintStyle.Fill));

        float strokeWidth = (IsHovered || IsFocused) ? 1.5f : 1f;
        canvas.DrawPath(_rectPath, new Paint(ApplyOpacity(currentBorder).ToRgba32(), PaintStyle.Stroke, strokeWidth));

        if (!string.IsNullOrEmpty(_text))
        {
            var font = FontCache.Get(_fontSize, bold: true);
            Color4 tc = IsEnabled ? TextColor : GlacierTheme.TextDisabled;
            var textPaint = new Paint(ApplyOpacity(tc).ToRgba32(), PaintStyle.Fill);

            float textW = font.MeasureText(_text.AsSpan());
            float textX = Bounds.ActualX + (Bounds.DesiredWidth - textW) * 0.5f;
            float textY = Bounds.ActualY + (Bounds.DesiredHeight + _fontSize * 0.75f) * 0.5f;
            canvas.DrawText(_text.AsSpan(), textX, textY, font, textPaint);
        }
    }

    public void PerformClick()
    {
        if (IsEnabled)
        {
            OnClick?.Invoke();
        }
    }
}
