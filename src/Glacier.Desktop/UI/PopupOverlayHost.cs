namespace Glacier.Desktop.UI;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Graphics;

/// <summary>
/// Manages modal and dropdown overlay visuals (ComboBox popups, DialogOverlays, Tooltips)
/// rendered above the primary visual tree.
/// </summary>
public sealed class PopupOverlayHost
{
    private readonly List<VisualNode> _overlays = new();

    public IReadOnlyList<VisualNode> Overlays => _overlays;
    public bool HasOverlays => _overlays.Count > 0;

    public void Show(VisualNode overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        if (!_overlays.Contains(overlay))
        {
            _overlays.Add(overlay);
        }
    }

    public bool Close(VisualNode overlay) => _overlays.Remove(overlay);

    public void CloseAll() => _overlays.Clear();

    public VisualNode? TopMost => _overlays.Count > 0 ? _overlays[^1] : null;

    public VisualNode? HitTest(float px, float py)
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            var hit = _overlays[i].HitTest(px, py);
            if (hit != null) return hit;
        }
        return null;
    }

    public void Render(IGraphicsCanvas canvas, float viewportW, float viewportH)
    {
        for (int i = 0; i < _overlays.Count; i++)
        {
            var ov = _overlays[i];
            if (!ov.IsVisible) continue;
            ov.Measure(viewportW, viewportH);
            ov.Arrange(new LayoutBox(viewportW, viewportH, 0f, 0f));
            ov.Render(canvas);
        }
    }
}
