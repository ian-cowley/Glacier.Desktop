namespace Glacier.Desktop.UI.Controls;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Drop-down selection ComboBox with <see cref="PopupOverlayHost"/> overlay support,
/// keyboard navigation, and hover highlighting.
/// </summary>
public class ComboBox : VisualNode
{
    private readonly List<string> _items = new();
    private int _selectedIndex = -1;
    private readonly VectorPath _path = new(24);
    private ComboDropDownOverlay? _dropDown;

    public IList<string> Items => _items;
    public float FontSize { get; set; } = 13f;
    public string HintText { get; set; } = "Select...";
    public bool IsOpen { get; set; }
    public PopupOverlayHost? PopupHost { get; set; }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int next = (_items.Count == 0) ? -1 : Math.Clamp(value, -1, _items.Count - 1);
            if (_selectedIndex != next)
            {
                _selectedIndex = next;
                InvalidateVisual();
                SelectionChanged?.Invoke(_selectedIndex, SelectedItem);
            }
        }
    }

    public string? SelectedItem => (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : null;
    public event Action<int, string?>? SelectionChanged;

    public ComboBox()
    {
        BackgroundColor = GlacierTheme.SurfaceElevated;
        Padding = new Thickness(10f, 6f);
        Focusable = true;
        Height = 32f;
    }

    public ComboDropDownOverlay EnsureDropDown() => _dropDown ??= new ComboDropDownOverlay(this);

    public override CursorKind GetPreferredCursor(float px, float py) => IsEnabled ? CursorKind.Hand : CursorKind.Arrow;

    public void ToggleOpen()
    {
        if (!IsEnabled || _items.Count == 0) return;
        IsOpen = !IsOpen;
        var dd = EnsureDropDown();
        if (IsOpen) PopupHost?.Show(dd);
        else PopupHost?.Close(dd);
        InvalidateVisual();
    }

    public void CloseDropDown()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (_dropDown != null) PopupHost?.Close(_dropDown);
        InvalidateVisual();
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0 || !IsEnabled) return false;
        ToggleOpen();
        return true;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (_items.Count == 0) return false;
        switch (virtualKey)
        {
            case 0x26: SelectedIndex = Math.Max(0, _selectedIndex - 1); return true; // Up
            case 0x28: SelectedIndex = Math.Min(_items.Count - 1, _selectedIndex + 1); return true; // Down
            case 0x20: case 0x0D: ToggleOpen(); return true;
            case 0x1B: CloseDropDown(); return true;
        }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float rawW = !float.IsNaN(Width) && Width > 0 ? Width : 200f;
        float rawH = !float.IsNaN(Height) && Height > 0 ? Height : 32f;
        var (cw, ch) = ClampDesiredSize(rawW, rawH);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        _path.Clear();
        _path.AddRoundedRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight, 5f);
        canvas.FillPath(_path, new Paint(BackgroundColor.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_path, new Paint((IsFocused || IsOpen ? GlacierTheme.BorderFocus : GlacierTheme.Border).ToRgba32(), PaintStyle.Stroke, 1.2f));

        string text = SelectedItem ?? HintText;
        Color4 tc = SelectedItem != null ? GlacierTheme.TextPrimary : GlacierTheme.TextDisabled;
        var font = FontCache.Get(FontSize);
        canvas.DrawText(text.AsSpan(), Bounds.ActualX + Padding.Left, Bounds.ActualY + (Bounds.DesiredHeight + FontSize * 0.75f) * 0.5f, font,
            new Paint(tc.ToRgba32(), PaintStyle.Fill));

        // Downward chevron
        float cx = Bounds.ActualX + Bounds.DesiredWidth - 16f;
        float cy = Bounds.ActualY + Bounds.DesiredHeight * 0.5f - 2f;
        _path.Clear();
        _path.MoveTo(cx - 4f, cy);
        _path.LineTo(cx, cy + 4f);
        _path.LineTo(cx + 4f, cy);
        canvas.DrawPath(_path, new Paint(GlacierTheme.TextSecondary.ToRgba32(), PaintStyle.Stroke, 1.5f));
    }
}

public sealed class ComboDropDownOverlay : VisualNode
{
    private readonly ComboBox _owner;
    private readonly VectorPath _path = new(16);
    private int _hoveredIndex = -1;
    private const float ItemHeight = 28f;

    public ComboDropDownOverlay(ComboBox owner)
    {
        _owner = owner;
        BackgroundColor = new Color4(24, 29, 40, 255);
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        Bounds.DesiredWidth = MathF.Max(120f, _owner.Bounds.DesiredWidth);
        Bounds.DesiredHeight = MathF.Min(260f, _owner.Items.Count * ItemHeight + 6f);
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        Bounds.ActualX = _owner.Bounds.ActualX;
        Bounds.ActualY = _owner.Bounds.ActualY + _owner.Bounds.DesiredHeight + 2f;
        Bounds.DesiredWidth = MathF.Max(120f, _owner.Bounds.DesiredWidth);
        Bounds.DesiredHeight = MathF.Min(260f, _owner.Items.Count * ItemHeight + 6f);
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
    {
        int idx = (int)MathF.Floor((py - (Bounds.ActualY + 3f)) / ItemHeight);
        int next = (idx >= 0 && idx < _owner.Items.Count) ? idx : -1;
        if (_hoveredIndex != next)
        {
            _hoveredIndex = next;
            return true;
        }
        return false;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0) return false;
        int idx = (int)MathF.Floor((py - (Bounds.ActualY + 3f)) / ItemHeight);
        if (idx >= 0 && idx < _owner.Items.Count)
        {
            _owner.SelectedIndex = idx;
            _owner.CloseDropDown();
            return true;
        }
        return false;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible) return;
        _path.Clear();
        _path.AddRoundedRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight, 5f);
        canvas.FillPath(_path, new Paint(BackgroundColor.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_path, new Paint(GlacierTheme.Border.ToRgba32(), PaintStyle.Stroke, 1f));

        var font = FontCache.Get(_owner.FontSize);
        float maxVisible = MathF.Floor((Bounds.DesiredHeight - 6f) / ItemHeight);
        int count = Math.Min(_owner.Items.Count, (int)maxVisible);

        for (int i = 0; i < count; i++)
        {
            float iy = Bounds.ActualY + 3f + i * ItemHeight;
            if (i == _owner.SelectedIndex || i == _hoveredIndex)
            {
                _path.Clear();
                _path.AddRect(Bounds.ActualX + 3f, iy, Bounds.DesiredWidth - 6f, ItemHeight);
                Color4 bg = i == _owner.SelectedIndex ? GlacierTheme.AccentMuted : GlacierTheme.SurfaceHover;
                canvas.FillPath(_path, new Paint(bg.ToRgba32(), PaintStyle.Fill));
            }
            canvas.DrawText(_owner.Items[i].AsSpan(), Bounds.ActualX + 10f, iy + 19f, font,
                new Paint(GlacierTheme.TextPrimary.ToRgba32(), PaintStyle.Fill));
        }
    }
}
