namespace Glacier.Desktop.UI.Controls;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Top-level desktop menu bar containing root menu items ("File", "Edit", etc.) with pooled paths and cached fonts.
/// </summary>
public class MenuBar : FlexRow
{
    private MenuItem? _openMenu;

    public MenuItem? OpenMenu
    {
        get => _openMenu;
        set
        {
            if (_openMenu != value)
            {
                if (_openMenu != null) _openMenu.IsOpen = false;
                _openMenu = value;
                if (_openMenu != null) _openMenu.IsOpen = true;
                InvalidateVisual();
            }
        }
    }

    public MenuDropDown? ActiveDropDown => OpenMenu?.DropDown;

    public MenuBar() : base(spacing: 2f)
    {
        BackgroundColor = Color4.HeaderBackground;
        Padding = new Thickness(6f, 3f);
        Height = 28f;
    }

    public MenuItem AddMenu(string header)
    {
        var item = new MenuItem(header) { IsTopLevel = true, MenuBar = this };
        Add(item);
        return item;
    }

    public void CloseMenu() => OpenMenu = null;

    public void ToggleMenu(MenuItem item)
    {
        if (OpenMenu == item) CloseMenu();
        else
        {
            OpenMenu = item;
            item.EnsureDropDown();
        }
    }
}

public class MenuItem : VisualNode
{
    private readonly List<MenuItem> _items = new();
    private readonly VectorPath _sepPath = new(4);
    private readonly VectorPath _bgPath = new(4);

    public string Header { get; set; } = string.Empty;
    public string? Shortcut { get; set; }
    public bool IsSeparator { get; set; }
    public Action? OnClick { get; set; }
    public IReadOnlyList<MenuItem> Items => _items;
    public bool HasChildren => _items.Count > 0;

    public bool IsTopLevel { get; set; }
    public MenuBar? MenuBar { get; set; }
    public bool IsOpen { get; set; }
    public bool IsHovered { get; set; }

    public MenuDropDown? DropDown { get; private set; }

    public MenuItem(string header, Action? onClick = null)
    {
        Header = header;
        OnClick = onClick;
        Padding = new Thickness(8f, 3f);
    }

    public override CursorKind GetPreferredCursor(float px, float py) => IsSeparator ? CursorKind.Arrow : CursorKind.Hand;

    public MenuItem Add(string header, Action? onClick = null, string? shortcut = null)
    {
        var child = new MenuItem(header, onClick)
        {
            Shortcut = shortcut,
            MenuBar = MenuBar
        };
        _items.Add(child);
        EnsureDropDown();
        return child;
    }

    public void AddSeparator()
    {
        _items.Add(new MenuItem(string.Empty) { IsSeparator = true, MenuBar = MenuBar });
        EnsureDropDown();
    }

    public void EnsureDropDown()
    {
        if (_items.Count > 0 && DropDown == null)
        {
            DropDown = new MenuDropDown(this);
        }
    }

    public void PerformClick()
    {
        if (IsTopLevel && HasChildren && MenuBar != null)
        {
            MenuBar.ToggleMenu(this);
        }
        else if (!IsSeparator)
        {
            OnClick?.Invoke();
            MenuBar?.CloseMenu();
        }
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        if (IsSeparator)
        {
            Bounds.DesiredWidth = availableWidth;
            Bounds.DesiredHeight = 8f;
            DirtyFlags &= ~VisualDirtyFlags.Measure;
            return;
        }

        var font = FontCache.Get(12f);
        float w = font.MeasureText(Header.AsSpan());
        Bounds.DesiredWidth = w + Padding.Horizontal + 4f;
        Bounds.DesiredHeight = IsTopLevel ? 22f : 26f;
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible) return;

        if (IsSeparator)
        {
            _sepPath.Clear();
            float sy = Bounds.ActualY + 4f;
            _sepPath.AddLine(Bounds.ActualX + 8f, sy, Bounds.ActualX + Bounds.DesiredWidth - 8f, sy);
            canvas.DrawPath(_sepPath, new Paint(new Rgba32(55, 65, 85, 255), PaintStyle.Stroke, 1f));
            return;
        }

        if (IsHovered || IsOpen)
        {
            _bgPath.Clear();
            _bgPath.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight);
            Rgba32 highlightBg = IsTopLevel ? new Rgba32(45, 55, 75, 255) : new Rgba32(35, 75, 130, 240);
            canvas.FillPath(_bgPath, new Paint(highlightBg, PaintStyle.Fill));
        }

        var font = FontCache.Get(12f, bold: IsHovered || IsOpen);
        var fontColor = (IsHovered || IsOpen) ? Color4.GlacierBlue.ToRgba32() : Color4.White.ToRgba32();
        var paint = new Paint(fontColor, PaintStyle.Fill);

        float ty = Bounds.ActualY + (Bounds.DesiredHeight + 8f) * 0.5f;
        canvas.DrawText(Header.AsSpan(), Bounds.ActualX + Padding.Left, ty, font, paint);

        if (!string.IsNullOrEmpty(Shortcut) && !IsTopLevel)
        {
            var scFont = FontCache.Get(11f);
            var scPaint = new Paint(new Rgba32(140, 155, 175, 255), PaintStyle.Fill);
            float scW = scFont.MeasureText(Shortcut.AsSpan());
            canvas.DrawText(Shortcut.AsSpan(), Bounds.ActualX + Bounds.DesiredWidth - Padding.Right - scW, ty, scFont, scPaint);
        }
    }
}

public class MenuDropDown : VisualNode
{
    private readonly MenuItem _owner;
    private readonly VectorPath _rectPath = new(16);

    public MenuItem Owner => _owner;
    public IReadOnlyList<MenuItem> Items => _owner.Items;

    public MenuDropDown(MenuItem owner)
    {
        _owner = owner;
        BackgroundColor = new Color4(24, 28, 38, 255);
    }

    public void UpdateLayout()
    {
        float startX = _owner.Bounds.ActualX;
        float startY = _owner.Bounds.ActualY + _owner.Bounds.DesiredHeight + 2f;

        float maxW = 210f;
        var font = FontCache.Get(12f);

        for (int i = 0; i < _owner.Items.Count; i++)
        {
            var item = _owner.Items[i];
            if (item.IsSeparator) continue;
            float textW = font.MeasureText(item.Header.AsSpan());
            float scW = !string.IsNullOrEmpty(item.Shortcut) ? font.MeasureText(item.Shortcut.AsSpan()) + 24f : 0f;
            maxW = MathF.Max(maxW, textW + scW + 40f);
        }

        float curY = startY + 4f;
        for (int i = 0; i < _owner.Items.Count; i++)
        {
            var item = _owner.Items[i];
            float itemH = item.IsSeparator ? 8f : 26f;
            item.Bounds.ActualX = startX + 4f;
            item.Bounds.ActualY = curY;
            item.Bounds.DesiredWidth = maxW - 8f;
            item.Bounds.DesiredHeight = itemH;
            curY += itemH + 2f;
        }

        Bounds.ActualX = startX;
        Bounds.ActualY = startY;
        Bounds.DesiredWidth = maxW;
        Bounds.DesiredHeight = (curY - startY) + 4f;
    }

    public override VisualNode? HitTest(float px, float py)
    {
        UpdateLayout();
        if (px >= Bounds.ActualX && px <= Bounds.ActualX + Bounds.DesiredWidth &&
            py >= Bounds.ActualY && py <= Bounds.ActualY + Bounds.DesiredHeight)
        {
            for (int i = 0; i < _owner.Items.Count; i++)
            {
                var item = _owner.Items[i];
                if (item.IsSeparator) continue;
                if (px >= item.Bounds.ActualX && px <= item.Bounds.ActualX + item.Bounds.DesiredWidth &&
                    py >= item.Bounds.ActualY && py <= item.Bounds.ActualY + item.Bounds.DesiredHeight)
                {
                    return item;
                }
            }
            return this;
        }
        return null;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        UpdateLayout();

        _rectPath.Clear();
        _rectPath.AddRoundedRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight, 4f);

        canvas.FillPath(_rectPath, new Paint(BackgroundColor.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_rectPath, new Paint(Color4.BorderColor.ToRgba32(), PaintStyle.Stroke, 1f));

        for (int i = 0; i < _owner.Items.Count; i++)
        {
            _owner.Items[i].Render(canvas);
        }
    }
}
