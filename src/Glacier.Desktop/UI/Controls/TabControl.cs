namespace Glacier.Desktop.UI.Controls;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

public sealed class TabItem
{
    public string Header { get; set; }
    public VisualNode? Content { get; set; }
    public bool CanClose { get; set; }

    public TabItem(string header, VisualNode? content = null, bool canClose = false)
    {
        Header = header ?? string.Empty;
        Content = content;
        CanClose = canClose;
    }
}

/// <summary>
/// Tabbed page container with closeable tab headers and active content host.
/// </summary>
public class TabControl : VisualNode
{
    private readonly List<TabItem> _tabs = new();
    private int _selectedIndex = -1;
    private readonly VectorPath _path = new(16);

    public IReadOnlyList<TabItem> Tabs => _tabs;
    public float TabStripHeight { get; set; } = 32f;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int next = _tabs.Count == 0 ? -1 : Math.Clamp(value, 0, _tabs.Count - 1);
            if (_selectedIndex != next)
            {
                _selectedIndex = next;
                InvalidateMeasure();
                SelectionChanged?.Invoke(_selectedIndex, SelectedTab);
            }
        }
    }

    public TabItem? SelectedTab => (_selectedIndex >= 0 && _selectedIndex < _tabs.Count) ? _tabs[_selectedIndex] : null;

    public event Action<int, TabItem?>? SelectionChanged;
    public event Action<TabItem>? TabClosed;

    public TabControl()
    {
        BackgroundColor = GlacierTheme.SurfaceBase;
    }

    public override int GetVisualChildCount() => SelectedTab?.Content != null ? 1 : 0;
    public override VisualNode GetVisualChild(int index) =>
        index == 0 && SelectedTab?.Content != null ? SelectedTab.Content : throw new ArgumentOutOfRangeException(nameof(index));

    public TabItem AddTab(string header, VisualNode? content = null, bool canClose = false)
    {
        var tab = new TabItem(header, content, canClose);
        if (content != null) content.Parent = this;
        _tabs.Add(tab);
        if (_selectedIndex < 0) _selectedIndex = 0;
        InvalidateMeasure();
        return tab;
    }

    public bool CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return false;
        var tab = _tabs[index];
        if (tab.Content != null) tab.Content.Parent = null;
        _tabs.RemoveAt(index);
        if (_tabs.Count == 0) _selectedIndex = -1;
        else if (_selectedIndex >= _tabs.Count) _selectedIndex = _tabs.Count - 1;
        InvalidateMeasure();
        TabClosed?.Invoke(tab);
        return true;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        SelectedTab?.Content?.Measure(Bounds.DesiredWidth, MathF.Max(0f, Bounds.DesiredHeight - TabStripHeight));
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        base.Arrange(finalBounds);
        SelectedTab?.Content?.Arrange(new LayoutBox(
            Bounds.DesiredWidth,
            MathF.Max(0f, Bounds.DesiredHeight - TabStripHeight),
            Bounds.ActualX,
            Bounds.ActualY + TabStripHeight));
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (button != 0 || py > Bounds.ActualY + TabStripHeight) return false;

        float curX = Bounds.ActualX + 4f;
        var font = FontCache.Get(12f);
        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            float tabW = font.MeasureText(tab.Header.AsSpan()) + (tab.CanClose ? 38f : 24f);
            if (px >= curX && px <= curX + tabW)
            {
                if (tab.CanClose && px >= curX + tabW - 20f)
                {
                    CloseTab(i);
                }
                else
                {
                    SelectedIndex = i;
                }
                return true;
            }
            curX += tabW + 2f;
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
        if (py <= Bounds.ActualY + TabStripHeight) return this;
        return SelectedTab?.Content?.HitTest(px, py) ?? this;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible) return;
        base.Render(canvas);

        // Tab strip background
        _path.Clear();
        _path.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, TabStripHeight);
        canvas.FillPath(_path, new Paint(GlacierTheme.SurfaceHeader.ToRgba32(), PaintStyle.Fill));

        float curX = Bounds.ActualX + 4f;
        var font = FontCache.Get(12f);
        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            float tabW = font.MeasureText(tab.Header.AsSpan()) + (tab.CanClose ? 38f : 24f);
            bool active = i == _selectedIndex;

            _path.Clear();
            _path.AddRoundedRect(curX, Bounds.ActualY + 3f, tabW, TabStripHeight - 3f, 4f);
            canvas.FillPath(_path, new Paint((active ? GlacierTheme.SurfaceElevated : GlacierTheme.SurfaceHeader).ToRgba32(), PaintStyle.Fill));
            if (active)
            {
                _path.Clear();
                _path.AddRect(curX, Bounds.ActualY + TabStripHeight - 2f, tabW, 2f);
                canvas.FillPath(_path, new Paint(GlacierTheme.Accent.ToRgba32(), PaintStyle.Fill));
            }

            canvas.DrawText(tab.Header.AsSpan(), curX + 10f, Bounds.ActualY + 20f, font,
                new Paint((active ? GlacierTheme.TextPrimary : GlacierTheme.TextSecondary).ToRgba32(), PaintStyle.Fill));

            if (tab.CanClose)
            {
                canvas.DrawText("x".AsSpan(), curX + tabW - 14f, Bounds.ActualY + 20f, font,
                    new Paint(GlacierTheme.TextSecondary.ToRgba32(), PaintStyle.Fill));
            }

            curX += tabW + 2f;
        }

        SelectedTab?.Content?.Render(canvas);
    }
}
