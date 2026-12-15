namespace Glacier.Desktop.Windowing;

using System;

/// <summary>
/// Physical and logical display scaling metrics aligned conceptually with Glacier.Mobile.Rendering.DisplayMetrics.
/// </summary>
public readonly record struct DisplayScaleInfo(
    float DpiScale = 1.0f,
    uint DpiX = 96,
    uint DpiY = 96,
    int TargetRefreshRateHz = 60,
    bool HdrCapable = false,
    float MaxLuminanceNits = 80.0f)
{
    public static readonly DisplayScaleInfo Standard96Dpi = new(1.0f, 96, 96, 60, false, 80.0f);

    public float FrameIntervalSeconds => TargetRefreshRateHz > 0 ? 1.0f / TargetRefreshRateHz : 1.0f / 60.0f;

    public int ToPhysicalPixels(float logicalDips) => Math.Max(1, (int)MathF.Round(logicalDips * Math.Max(0.25f, DpiScale)));
    public float ToLogicalDips(int physicalPixels) => physicalPixels / Math.Max(0.25f, DpiScale);
}

/// <summary>
/// Optional DPI-aware capability interface implemented by platform windows that track fractional monitor scaling.
/// </summary>
public interface IDpiAwareWindow : IWindow
{
    /// <summary>Current fractional DPI scale factor (e.g. 1.0, 1.25, 1.5, 1.75, 2.0).</summary>
    float DpiScale { get; }

    /// <summary>Client area dimensions in snapped physical pixels.</summary>
    WindowSize PhysicalSize { get; }

    /// <summary>Detailed display scale and color metrics for the monitor hosting this window.</summary>
    DisplayScaleInfo DisplayInfo { get; }

    /// <summary>Raised when the window moves to a monitor with a different fractional DPI scale.</summary>
    event Action<float>? DpiChanged;
}
