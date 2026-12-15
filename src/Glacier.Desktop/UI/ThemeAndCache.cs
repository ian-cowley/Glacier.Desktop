namespace Glacier.Desktop.UI;

using System;
using System.Collections.Concurrent;
using Glacier.Graphics.Text;
using Glacier.Graphics.Vector;

/// <summary>
/// Thread-safe cache of <see cref="Font"/> instances eliminating per-frame allocations inside controls.
/// </summary>
public static class FontCache
{
    private readonly record struct FontKey(int SizeTenths, string FamilyName, bool Bold, bool Italic);

    private static readonly ConcurrentDictionary<FontKey, Font> s_cache = new();

    public static Font Get(float size, string familyName = "Sans-Serif", bool bold = false, bool italic = false)
    {
        int sizeTenths = Math.Max(1, (int)MathF.Round(size * 10f));
        var key = new FontKey(sizeTenths, familyName ?? "Sans-Serif", bold, italic);
        return s_cache.GetOrAdd(key, static k => new Font(k.SizeTenths * 0.1f, k.FamilyName, k.Bold, k.Italic));
    }
}

/// <summary>
/// Zero-allocation vector geometry helpers for UI chrome and widget rendering.
/// </summary>
public static class VectorPathExtensions
{
    public static void AddRoundedRect(this VectorPath path, float x, float y, float width, float height, float radius)
    {
        if (radius <= 0.1f || width <= 0f || height <= 0f)
        {
            path.AddRect(x, y, MathF.Max(0f, width), MathF.Max(0f, height));
            return;
        }

        float r = MathF.Min(radius, MathF.Min(width, height) * 0.5f);
        const float kappa = 0.55228475f;
        float k = r * kappa;

        float right = x + width;
        float bottom = y + height;

        path.MoveTo(x + r, y);
        path.LineTo(right - r, y);
        path.CubicTo(right - r + k, y, right, y + r - k, right, y + r);
        path.LineTo(right, bottom - r);
        path.CubicTo(right, bottom - r + k, right - r + k, bottom, right - r, bottom);
        path.LineTo(x + r, bottom);
        path.CubicTo(x + r - k, bottom, x, bottom - r + k, x, bottom - r);
        path.LineTo(x, y + r);
        path.CubicTo(x, y + r - k, x + r - k, y, x + r, y);
        path.Close();
    }
}

/// <summary>
/// Centralized dark-mode Glacier UI palette and metric tokens.
/// </summary>
public static class GlacierTheme
{
    public static readonly Color4 SurfaceBase = Color4.DarkBackground;
    public static readonly Color4 SurfaceElevated = Color4.PanelBackground;
    public static readonly Color4 SurfaceHeader = Color4.HeaderBackground;
    public static readonly Color4 SurfaceHover = new(40, 50, 66, 255);
    public static readonly Color4 SurfacePressed = new(26, 62, 102, 255);
    public static readonly Color4 SurfaceInput = new(14, 18, 24, 255);
    public static readonly Color4 Accent = Color4.GlacierBlue;
    public static readonly Color4 AccentMuted = new(35, 95, 155, 255);
    public static readonly Color4 Border = Color4.BorderColor;
    public static readonly Color4 BorderFocus = Color4.GlacierBlue;
    public static readonly Color4 TextPrimary = Color4.White;
    public static readonly Color4 TextSecondary = Color4.TextMuted;
    public static readonly Color4 TextDisabled = new(100, 112, 130, 255);
    public static readonly Color4 SelectionBg = new(32, 92, 168, 210);
    public static readonly Color4 Danger = new(239, 68, 68, 255);
    public static readonly Color4 Success = new(34, 197, 94, 255);
}
