namespace Glacier.Desktop.Automation;

using System;
using System.Runtime.CompilerServices;
using Glacier.Desktop.Automation.MacOs;
using Glacier.Desktop.Automation.Windows;

/// <summary>
/// Cross-platform OS mouse buttons for <see cref="IOsInputDriver"/>.
/// </summary>
public enum OsMouseButton : byte
{
    Left = 0,
    Right = 1,
    Middle = 2,
}

/// <summary>
/// Physical screen-space cursor position in desktop pixels.
/// </summary>
public readonly record struct OsCursorPoint(float X, float Y);

/// <summary>
/// Fail-closed configuration for live OS input drivers.
/// Live injection is strictly disabled unless BOTH <see cref="DryRun"/> is <c>false</c>
/// AND <see cref="AllowLiveOsInjection"/> is <c>true</c>.
/// </summary>
public sealed class OsInputDriverOptions
{
    public bool DryRun { get; init; } = true;
    public bool AllowLiveOsInjection { get; init; } = false;

    public bool IsLiveInjectionAllowed => !DryRun && AllowLiveOsInjection;
}

/// <summary>
/// Pure .NET 10 Native AOT cross-platform screen capture contract returning packed BGRA32 pixels.
/// </summary>
public interface IScreenCapturer : IDisposable
{
    string BackendName { get; }
    int Width { get; }
    int Height { get; }

    /// <summary>
    /// Captures the primary display as tightly packed BGRA32 pixels into <paramref name="destination"/>.
    /// Returns <c>false</c> if capture is unavailable or destination is too small.
    /// </summary>
    bool CaptureBgra32(Span<byte> destination, out int width, out int height);
}

/// <summary>
/// Pure .NET 10 Native AOT cross-platform OS input driver contract.
/// Implementations default to <see cref="DryRun"/> = <c>true</c> and <see cref="AllowLiveOsInjection"/> = <c>false</c>.
/// </summary>
public interface IOsInputDriver : IDisposable
{
    string BackendName { get; }
    bool DryRun { get; }
    bool AllowLiveOsInjection { get; }

    OsCursorPoint GetCursorPosition();
    bool SendMouseMove(float x, float y);
    bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1);
    bool SendScroll(float deltaX, float deltaY);
    bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false);
    bool SendUnicodeText(string text);
}

/// <summary>
/// Fail-closed safety wrapper enforcing <see cref="DeskActionPolicyGate"/>,
/// <see cref="MouseTakeoverGuard"/> (fed by live <see cref="IOsInputDriver.GetCursorPosition"/>),
/// <see cref="DeskActionUndoJournal"/>, and explicit opt-in <see cref="AllowLiveOsInjection"/>.
/// </summary>
public sealed class GuardedOsInputDriver : IOsInputDriver
{
    private readonly IOsInputDriver _inner;
    private readonly MouseTakeoverGuard _takeoverGuard;
    private readonly DeskActionPolicyGate _policyGate;
    private readonly DeskActionUndoJournal _undoJournal;

    public string BackendName => $"Guarded({_inner.BackendName})";
    public bool DryRun => _inner.DryRun;
    public bool AllowLiveOsInjection => _inner.AllowLiveOsInjection;
    public MouseTakeoverGuard TakeoverGuard => _takeoverGuard;
    public DeskActionPolicyGate PolicyGate => _policyGate;
    public DeskActionUndoJournal UndoJournal => _undoJournal;
    public string? LastBlockReason { get; private set; }

    public GuardedOsInputDriver(
        IOsInputDriver inner,
        MouseTakeoverGuard? takeoverGuard = null,
        DeskActionPolicyGate? policyGate = null,
        DeskActionUndoJournal? undoJournal = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _takeoverGuard = takeoverGuard ?? new MouseTakeoverGuard();
        _policyGate = policyGate ?? new DeskActionPolicyGate();
        _undoJournal = undoJournal ?? new DeskActionUndoJournal();
    }

    public OsCursorPoint GetCursorPosition()
    {
        OsCursorPoint pt = _inner.GetCursorPosition();
        _takeoverGuard.ObservePointerPosition(pt.X, pt.Y, isInjected: false);
        return pt;
    }

    public bool SendMouseMove(float x, float y)
    {
        if (!CheckPreconditions($"«move!{ClampCoord(x)},{ClampCoord(y)}»"))
            return false;

        using var scope = _takeoverGuard.BeginInjectedMove(x, y);
        bool ok = _inner.SendMouseMove(x, y);
        if (ok)
            _undoJournal.Record("move", $"«move!{ClampCoord(x)},{ClampCoord(y)}»");
        return ok;
    }

    public bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1)
    {
        string verb = button == OsMouseButton.Right ? "right_click" : (clicks >= 2 ? "double_click" : "click");
        string ril = $"«{verb}!{ClampCoord(x)},{ClampCoord(y)}»";
        if (!CheckPreconditions(ril))
            return false;

        using var scope = _takeoverGuard.BeginInjectedMove(x, y);
        bool ok = _inner.SendMouseClick(x, y, button, clicks);
        if (ok)
            _undoJournal.Record(verb, ril);
        return ok;
    }

    public bool SendScroll(float deltaX, float deltaY)
    {
        string dir = MathF.Abs(deltaY) >= MathF.Abs(deltaX)
            ? (deltaY >= 0f ? "up" : "down")
            : (deltaX >= 0f ? "right" : "left");
        int amt = Math.Clamp((int)MathF.Round(MathF.Max(MathF.Abs(deltaX), MathF.Abs(deltaY))), 1, 9999);
        string ril = $"«scroll!{dir},{amt}»";
        if (!CheckPreconditions(ril))
            return false;

        bool ok = _inner.SendScroll(deltaX, deltaY);
        if (ok)
            _undoJournal.Record("scroll", ril);
        return ok;
    }

    public bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false)
    {
        string ril = $"«key!{virtualKey}»";
        if (!CheckPreconditions(ril))
            return false;

        bool ok = _inner.SendKey(virtualKey, isDown, isExtended);
        if (ok && isDown)
            _undoJournal.Record("key", ril);
        return ok;
    }

    public bool SendUnicodeText(string text)
    {
        string ril = $"«type!{text}»";
        if (!CheckPreconditions(ril))
            return false;

        bool ok = _inner.SendUnicodeText(text);
        if (ok)
            _undoJournal.Record("type", ril);
        return ok;
    }

    public bool SendUnicodeTextApproved(string text, string approvalToken)
    {
        string ril = $"«type!{text}»";
        if (!CheckPreconditions(ril, approvalToken))
            return false;

        bool ok = _inner.SendUnicodeText(text);
        if (ok)
            _undoJournal.Record("type", ril);
        return ok;
    }

    private bool CheckPreconditions(string ril, string? approvalToken = null)
    {
        // Always feed the live physical cursor coordinate into MouseTakeoverGuard before acting.
        OsCursorPoint livePos = _inner.GetCursorPosition();
        if (!_takeoverGuard.ObservePointerPosition(livePos.X, livePos.Y, isInjected: false))
        {
            LastBlockReason = _takeoverGuard.TripReason ?? "Mouse takeover kill-switch tripped.";
            return false;
        }

        DeskPolicyDecision policy = _policyGate.Evaluate(ril, approvalToken, consumeToken: true);
        if (!policy.IsAllowed)
        {
            LastBlockReason = $"Policy {policy.Risk} ({policy.RuleId}): {policy.Reason}";
            return false;
        }

        if (_inner.DryRun || !_inner.AllowLiveOsInjection)
        {
            LastBlockReason = "DryRun mode active (AllowLiveOsInjection opt-in required).";
            return false;
        }

        LastBlockReason = null;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ClampCoord(float v) => Math.Clamp((int)MathF.Round(v), 0, 9999);

    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// Platform-selecting factory returning real Native AOT OS capture and input drivers.
/// </summary>
public static class OsDeskDriverFactory
{
    public static IScreenCapturer CreateScreenCapturer(bool preferDxgi = true)
    {
        if (OperatingSystem.IsWindows())
            return new Win32ScreenCapturer(preferDxgi);
        if (OperatingSystem.IsMacOS())
            return new MacOsScreenCapturer();
        return new NullScreenCapturer();
    }

    public static IOsInputDriver CreateInputDriver(OsInputDriverOptions? options = null)
    {
        OsInputDriverOptions opts = options ?? new OsInputDriverOptions();
        if (OperatingSystem.IsWindows())
            return new Win32InputDriver(opts);
        if (OperatingSystem.IsMacOS())
            return new MacOsInputDriver(opts);
        return new NullOsInputDriver(opts);
    }

    private sealed class NullScreenCapturer : IScreenCapturer
    {
        public string BackendName => "Unsupported";
        public int Width => 0;
        public int Height => 0;
        public bool CaptureBgra32(Span<byte> destination, out int width, out int height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class NullOsInputDriver(OsInputDriverOptions options) : IOsInputDriver
    {
        public string BackendName => "NullInput";
        public bool DryRun => options.DryRun;
        public bool AllowLiveOsInjection => options.AllowLiveOsInjection;
        public OsCursorPoint GetCursorPosition() => default;
        public bool SendMouseMove(float x, float y) => false;
        public bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1) => false;
        public bool SendScroll(float deltaX, float deltaY) => false;
        public bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false) => false;
        public bool SendUnicodeText(string text) => false;
        public void Dispose() { }
    }
}
