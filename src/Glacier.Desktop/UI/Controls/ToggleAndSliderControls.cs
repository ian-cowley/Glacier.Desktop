namespace Glacier.Desktop.UI.Controls;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Interactive two-state or tri-state CheckBox control.
/// </summary>
public class CheckBox : VisualNode
{
    private bool? _isChecked = false;
    private string _text = string.Empty;
    private readonly VectorPath _boxPath = new(16);
    private readonly VectorPath _markPath = new(6);

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            bool? next = IsThreeState ? value : (value == true);
            if (_isChecked != next)
            {
                _isChecked = next;
                InvalidateVisual();
                CheckedChanged?.Invoke(_isChecked);
            }
        }
    }

    public bool IsThreeState { get; set; }
    public string Text { get => _text; set { _text = value ?? string.Empty; InvalidateMeasure(); } }
    public float FontSize { get; set; } = 13f;
    public event Action<bool?>? CheckedChanged;

    public CheckBox(string text = "", bool isChecked = false)
    {
        _text = text ?? string.Empty;
        _isChecked = isChecked;
        Focusable = true;
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;

    public void Toggle()
    {
        if (!IsEnabled) return;
        IsChecked = IsThreeState
            ? (_isChecked switch { false => true, true => null, null => false })
            : (_isChecked != true);
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0 || !IsEnabled) return false;
        Toggle();
        return true;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (virtualKey == 0x20 || virtualKey == 0x0D) { Toggle(); return true; }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var font = FontCache.Get(FontSize);
        float textW = string.IsNullOrEmpty(_text) ? 0f : font.MeasureText(_text.AsSpan()) + 8f;
        float rawW = !float.IsNaN(Width) && Width > 0 ? Width : 20f + textW + Margin.Horizontal;
        float rawH = !float.IsNaN(Height) && Height > 0 ? Height : MathF.Max(22f, FontSize * 1.4f) + Margin.Vertical;
        var (cw, ch) = ClampDesiredSize(rawW, rawH);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        float boxSize = 18f;
        float bx = Bounds.ActualX;
        float by = Bounds.ActualY + (Bounds.DesiredHeight - boxSize) * 0.5f;

        _boxPath.Clear();
        _boxPath.AddRoundedRect(bx, by, boxSize, boxSize, 4f);
        Color4 bg = _isChecked != false ? GlacierTheme.Accent : GlacierTheme.SurfaceInput;
        Color4 border = IsFocused ? GlacierTheme.BorderFocus : (_isChecked != false ? GlacierTheme.Accent : GlacierTheme.Border);
        canvas.FillPath(_boxPath, new Paint(bg.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_boxPath, new Paint(border.ToRgba32(), PaintStyle.Stroke, 1.5f));

        if (_isChecked == true)
        {
            _markPath.Clear();
            _markPath.MoveTo(bx + 4f, by + 9.5f);
            _markPath.LineTo(bx + 7.5f, by + 13f);
            _markPath.LineTo(bx + 14f, by + 5f);
            canvas.DrawPath(_markPath, new Paint(Rgba32.White, PaintStyle.Stroke, 2f));
        }
        else if (_isChecked is null)
        {
            _markPath.Clear();
            _markPath.AddLine(bx + 4f, by + 9f, bx + 14f, by + 9f);
            canvas.DrawPath(_markPath, new Paint(Rgba32.White, PaintStyle.Stroke, 2f));
        }

        if (!string.IsNullOrEmpty(_text))
        {
            var font = FontCache.Get(FontSize);
            canvas.DrawText(_text.AsSpan(), bx + boxSize + 8f, Bounds.ActualY + (Bounds.DesiredHeight + FontSize * 0.75f) * 0.5f, font,
                new Paint((IsEnabled ? GlacierTheme.TextPrimary : GlacierTheme.TextDisabled).ToRgba32(), PaintStyle.Fill));
        }
    }
}

/// <summary>
/// Mutual-exclusion RadioButton control scoped by <see cref="GroupName"/> within its parent container.
/// </summary>
public class RadioButton : VisualNode
{
    private bool _isChecked;
    private string _text = string.Empty;
    private readonly VectorPath _ringPath = new(16);

    public string GroupName { get; set; } = "Default";
    public string Text { get => _text; set { _text = value ?? string.Empty; InvalidateMeasure(); } }
    public float FontSize { get; set; } = 13f;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            if (value && Parent != null)
            {
                int n = Parent.GetVisualChildCount();
                for (int i = 0; i < n; i++)
                {
                    if (Parent.GetVisualChild(i) is RadioButton other && !ReferenceEquals(other, this) && string.Equals(other.GroupName, GroupName, StringComparison.Ordinal))
                    {
                        other.IsChecked = false;
                    }
                }
            }
            InvalidateVisual();
            CheckedChanged?.Invoke(_isChecked);
        }
    }

    public event Action<bool>? CheckedChanged;

    public RadioButton(string text = "", string groupName = "Default", bool isChecked = false)
    {
        _text = text ?? string.Empty;
        GroupName = groupName;
        _isChecked = isChecked;
        Focusable = true;
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;
    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1) { if (button == 0 && IsEnabled) { IsChecked = true; return true; } return false; }
    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers) { if (virtualKey == 0x20 || virtualKey == 0x0D) { IsChecked = true; return true; } return false; }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var font = FontCache.Get(FontSize);
        float textW = string.IsNullOrEmpty(_text) ? 0f : font.MeasureText(_text.AsSpan()) + 8f;
        var (cw, ch) = ClampDesiredSize(!float.IsNaN(Width) && Width > 0 ? Width : 20f + textW, !float.IsNaN(Height) && Height > 0 ? Height : MathF.Max(22f, FontSize * 1.4f));
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        float r = 9f;
        float cx = Bounds.ActualX + r;
        float cy = Bounds.ActualY + Bounds.DesiredHeight * 0.5f;

        _ringPath.Clear();
        _ringPath.AddCircle(cx, cy, r);
        canvas.FillPath(_ringPath, new Paint(GlacierTheme.SurfaceInput.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_ringPath, new Paint((IsFocused || _isChecked ? GlacierTheme.Accent : GlacierTheme.Border).ToRgba32(), PaintStyle.Stroke, 1.5f));

        if (_isChecked)
        {
            _ringPath.Clear();
            _ringPath.AddCircle(cx, cy, 4.5f);
            canvas.FillPath(_ringPath, new Paint(GlacierTheme.Accent.ToRgba32(), PaintStyle.Fill));
        }

        if (!string.IsNullOrEmpty(_text))
        {
            var font = FontCache.Get(FontSize);
            canvas.DrawText(_text.AsSpan(), Bounds.ActualX + 24f, Bounds.ActualY + (Bounds.DesiredHeight + FontSize * 0.75f) * 0.5f, font,
                new Paint(GlacierTheme.TextPrimary.ToRgba32(), PaintStyle.Fill));
        }
    }
}

/// <summary>
/// Pill-shaped binary toggle switch control.
/// </summary>
public class ToggleSwitch : VisualNode
{
    private bool _isOn;
    private readonly VectorPath _trackPath = new(24);
    private readonly VectorPath _knobPath = new(16);

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn != value)
            {
                _isOn = value;
                InvalidateVisual();
                Toggled?.Invoke(_isOn);
            }
        }
    }

    public string Label { get; set; } = string.Empty;
    public event Action<bool>? Toggled;

    public ToggleSwitch(string label = "", bool isOn = false)
    {
        Label = label ?? string.Empty;
        _isOn = isOn;
        Focusable = true;
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;
    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1) { if (button == 0 && IsEnabled) { IsOn = !IsOn; return true; } return false; }
    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers) { if (virtualKey == 0x20 || virtualKey == 0x0D) { IsOn = !IsOn; return true; } return false; }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float labelW = string.IsNullOrEmpty(Label) ? 0f : FontCache.Get(13f).MeasureText(Label.AsSpan()) + 10f;
        var (cw, ch) = ClampDesiredSize(!float.IsNaN(Width) && Width > 0 ? Width : 44f + labelW, !float.IsNaN(Height) && Height > 0 ? Height : 24f);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        float trackW = 40f;
        float trackH = 22f;
        float tx = Bounds.ActualX;
        float ty = Bounds.ActualY + (Bounds.DesiredHeight - trackH) * 0.5f;

        _trackPath.Clear();
        _trackPath.AddRoundedRect(tx, ty, trackW, trackH, trackH * 0.5f);
        canvas.FillPath(_trackPath, new Paint((_isOn ? GlacierTheme.Accent : GlacierTheme.SurfaceElevated).ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_trackPath, new Paint((IsFocused ? GlacierTheme.BorderFocus : GlacierTheme.Border).ToRgba32(), PaintStyle.Stroke, 1f));

        float knobCx = _isOn ? tx + trackW - 11f : tx + 11f;
        _knobPath.Clear();
        _knobPath.AddCircle(knobCx, ty + trackH * 0.5f, 8f);
        canvas.FillPath(_knobPath, new Paint(Rgba32.White, PaintStyle.Fill));

        if (!string.IsNullOrEmpty(Label))
        {
            canvas.DrawText(Label.AsSpan(), tx + trackW + 10f, Bounds.ActualY + (Bounds.DesiredHeight + 10f) * 0.5f, FontCache.Get(13f),
                new Paint(GlacierTheme.TextPrimary.ToRgba32(), PaintStyle.Fill));
        }
    }
}

/// <summary>
/// Continuous or tick-snapped range Slider control with pointer drag and keyboard navigation.
/// </summary>
public class Slider : VisualNode
{
    private double _minimum;
    private double _maximum = 100.0;
    private double _value;
    private bool _dragging;
    private readonly VectorPath _path = new(24);

    public double Minimum { get => _minimum; set { _minimum = value; Value = _value; } }
    public double Maximum { get => _maximum; set { _maximum = Math.Max(_minimum + 1e-6, value); Value = _value; } }
    public double TickFrequency { get; set; }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, _minimum, _maximum);
            if (TickFrequency > 0.0)
            {
                clamped = _minimum + Math.Round((clamped - _minimum) / TickFrequency) * TickFrequency;
                clamped = Math.Clamp(clamped, _minimum, _maximum);
            }
            if (Math.Abs(_value - clamped) > 1e-9)
            {
                _value = clamped;
                InvalidateVisual();
                ValueChanged?.Invoke(_value);
            }
        }
    }

    public event Action<double>? ValueChanged;

    public Slider(double minimum = 0.0, double maximum = 100.0, double value = 0.0)
    {
        _minimum = minimum;
        _maximum = Math.Max(minimum + 1e-6, maximum);
        Value = value;
        Focusable = true;
        Height = 26f;
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;

    private void UpdateFromPointer(float px)
    {
        float pad = 8f;
        float trackW = MathF.Max(1f, Bounds.DesiredWidth - pad * 2f);
        double frac = Math.Clamp((px - (Bounds.ActualX + pad)) / trackW, 0.0, 1.0);
        Value = _minimum + frac * (_maximum - _minimum);
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0 || !IsEnabled) return false;
        _dragging = true;
        UpdateFromPointer(px);
        return true;
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
    {
        if (!_dragging || !isLeftButtonDown) return false;
        UpdateFromPointer(px);
        return true;
    }

    public override bool OnPointerUp(float px, float py, int button)
    {
        if (_dragging) { _dragging = false; return true; }
        return false;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        double step = TickFrequency > 0 ? TickFrequency : (_maximum - _minimum) * 0.05;
        switch (virtualKey)
        {
            case 0x25: case 0x28: Value -= step; return true;
            case 0x27: case 0x26: Value += step; return true;
            case 0x24: Value = _minimum; return true;
            case 0x23: Value = _maximum; return true;
        }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var (cw, ch) = ClampDesiredSize(!float.IsNaN(Width) && Width > 0 ? Width : 180f, !float.IsNaN(Height) && Height > 0 ? Height : 26f);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        float pad = 8f;
        float trackW = MathF.Max(1f, Bounds.DesiredWidth - pad * 2f);
        float trackH = 4f;
        float tx = Bounds.ActualX + pad;
        float cy = Bounds.ActualY + Bounds.DesiredHeight * 0.5f;

        _path.Clear();
        _path.AddRoundedRect(tx, cy - trackH * 0.5f, trackW, trackH, 2f);
        canvas.FillPath(_path, new Paint(GlacierTheme.Border.ToRgba32(), PaintStyle.Fill));

        float frac = (float)((_value - _minimum) / Math.Max(1e-9, _maximum - _minimum));
        float fillW = trackW * frac;
        if (fillW > 0.5f)
        {
            _path.Clear();
            _path.AddRoundedRect(tx, cy - trackH * 0.5f, fillW, trackH, 2f);
            canvas.FillPath(_path, new Paint(GlacierTheme.Accent.ToRgba32(), PaintStyle.Fill));
        }

        _path.Clear();
        _path.AddCircle(tx + fillW, cy, 7f);
        canvas.FillPath(_path, new Paint(Rgba32.White, PaintStyle.Fill));
        canvas.DrawPath(_path, new Paint((IsFocused ? GlacierTheme.BorderFocus : GlacierTheme.Accent).ToRgba32(), PaintStyle.Stroke, 2f));
    }
}
