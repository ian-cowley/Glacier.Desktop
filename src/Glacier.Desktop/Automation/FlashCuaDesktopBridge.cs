namespace Glacier.Desktop.Automation;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Headless;

/// <summary>
/// Execution summary for a single FlashCUA RIL command dispatched through <see cref="FlashCuaDesktopBridge"/>.
/// </summary>
public readonly record struct FlashCuaDispatchResult(
    bool Ok,
    string Verb,
    bool NeedsRender,
    bool IsDone,
    string? Error = null);

/// <summary>
/// Pure .NET 10 Native AOT bridge that translates FlashCUA RIL GUI commands
/// (<c>«click!x,y»</c>, <c>«double_click!x,y»</c>, <c>«right_click!x,y»</c>, <c>«move!x,y»</c>,
/// <c>«drag!x1,y1,x2,y2»</c>, <c>«type!text»</c>, <c>«key!name»</c>, <c>«hotkey!k1,k2»</c>,
/// <c>«scroll!dir,amt»</c>, <c>«wait!ms»</c>, <c>«done»</c>) directly into
/// <see cref="HeadlessWindow"/> input events and/or <see cref="UiInputRouter"/> dispatch.
/// </summary>
public sealed class FlashCuaDesktopBridge
{
    private readonly int _coordinateWidth;
    private readonly int _coordinateHeight;
    private readonly float _wheelDeltaPerUnit;
    private readonly Func<int, CancellationToken, Task>? _delayAsync;
    private ulong _timestampNs;

    public FlashCuaDesktopBridge(
        int coordinateWidth = 1000,
        int coordinateHeight = 1000,
        float wheelDeltaPerUnit = 40f,
        Func<int, CancellationToken, Task>? delayAsync = null)
    {
        _coordinateWidth = Math.Max(1, coordinateWidth);
        _coordinateHeight = Math.Max(1, coordinateHeight);
        _wheelDeltaPerUnit = wheelDeltaPerUnit;
        _delayAsync = delayAsync;
    }

    public async Task<FlashCuaDispatchResult> DispatchToHeadlessWindowAsync(
        HeadlessWindow window,
        string rawAction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!TrySplitAction(rawAction, out string verb, out string args, out string? err))
            return new FlashCuaDispatchResult(false, verb, false, false, err);

        int w = Math.Max(1, window.Size.Width);
        int h = Math.Max(1, window.Size.Height);

        switch (verb)
        {
            case "done":
                return new FlashCuaDispatchResult(true, verb, false, true);
            case "wait":
                if (!TryParseBoundedInt(args, 1, 5, out int ms))
                    return Fail(verb, "Invalid wait duration.");
                await DelayCoreAsync(ms, cancellationToken).ConfigureAwait(false);
                return new FlashCuaDispatchResult(true, verb, false, false);
            case "move":
                if (!TryParsePair(args, out int mx, out int my)) return Fail(verb, "Invalid move coordinates.");
                window.EnqueueInput(new InputEvent(InputEventType.MouseMove, 0, ScaleX(mx, w), ScaleY(my, h), NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "click":
            case "right_click":
            case "double_click":
                if (!TryParsePair(args, out int cx, out int cy)) return Fail(verb, $"Invalid {verb} coordinates.");
                float px = ScaleX(cx, w), py = ScaleY(cy, h);
                int btn = verb == "right_click" ? 1 : 0;
                int clicks = verb == "double_click" ? 2 : 1;
                window.EnqueueInput(new InputEvent(InputEventType.MouseMove, 0, px, py, NextTs()));
                for (int i = 0; i < clicks; i++)
                {
                    window.EnqueueInput(new InputEvent(InputEventType.MouseDown, btn, px, py, NextTs()));
                    window.EnqueueInput(new InputEvent(InputEventType.MouseUp, btn, px, py, NextTs()));
                }
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "drag":
                if (!TryParseQuad(args, out int x1, out int y1, out int x2, out int y2)) return Fail(verb, "Invalid drag coordinates.");
                float sx = ScaleX(x1, w), sy = ScaleY(y1, h), ex = ScaleX(x2, w), ey = ScaleY(y2, h);
                window.EnqueueInput(new InputEvent(InputEventType.MouseMove, 0, sx, sy, NextTs()));
                window.EnqueueInput(new InputEvent(InputEventType.MouseDown, 0, sx, sy, NextTs()));
                window.EnqueueInput(new InputEvent(InputEventType.MouseMove, 0, ex, ey, NextTs()));
                window.EnqueueInput(new InputEvent(InputEventType.MouseUp, 0, ex, ey, NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "scroll":
                if (!TryParseScroll(args, out float dx, out float dy)) return Fail(verb, "Invalid scroll command.");
                window.EnqueueInput(new InputEvent(InputEventType.MouseWheel, 0, dx, dy, NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "type":
                if (string.IsNullOrEmpty(args) || ContainsDisallowedTypeChar(args)) return Fail(verb, "Invalid type text.");
                foreach (var rune in args.EnumerateRunes())
                    window.EnqueueInput(new InputEvent(InputEventType.TextInput, rune.Value, 0f, 0f, NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "key":
                if (!TryMapVirtualKey(args, out int vk, out _)) return Fail(verb, $"Unsupported key '{args}'.");
                window.EnqueueInput(new InputEvent(InputEventType.KeyDown, vk, 0f, 0f, NextTs()));
                window.EnqueueInput(new InputEvent(InputEventType.KeyUp, vk, 0f, 0f, NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            case "hotkey":
                if (!TryResolveHotkey(args, out var keys, out _)) return Fail(verb, $"Invalid hotkey '{args}'.");
                for (int i = 0; i < keys.Count; i++)
                    window.EnqueueInput(new InputEvent(InputEventType.KeyDown, keys[i], 0f, 0f, NextTs()));
                for (int i = keys.Count - 1; i >= 0; i--)
                    window.EnqueueInput(new InputEvent(InputEventType.KeyUp, keys[i], 0f, 0f, NextTs()));
                return new FlashCuaDispatchResult(true, verb, true, false);
            default:
                return Fail(verb, $"Unknown FlashCUA verb '{verb}'.");
        }
    }

    public async Task<FlashCuaDispatchResult> DispatchToRouterAsync(
        UiInputRouter router,
        VisualNode? root,
        int viewportWidth,
        int viewportHeight,
        string rawAction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(router);
        if (!TrySplitAction(rawAction, out string verb, out string args, out string? err))
            return new FlashCuaDispatchResult(false, verb, false, false, err);

        int w = Math.Max(1, viewportWidth);
        int h = Math.Max(1, viewportHeight);
        bool dirty = false;

        switch (verb)
        {
            case "done":
                return new FlashCuaDispatchResult(true, verb, false, true);
            case "wait":
                if (!TryParseBoundedInt(args, 1, 5, out int ms)) return Fail(verb, "Invalid wait duration.");
                await DelayCoreAsync(ms, cancellationToken).ConfigureAwait(false);
                return new FlashCuaDispatchResult(true, verb, false, false);
            case "move":
                if (!TryParsePair(args, out int mx, out int my)) return Fail(verb, "Invalid move coordinates.");
                dirty = router.HandlePointerMove(root, ScaleX(mx, w), ScaleY(my, h), isLeftButtonDown: false);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "click":
            case "right_click":
            case "double_click":
                if (!TryParsePair(args, out int cx, out int cy)) return Fail(verb, $"Invalid {verb} coordinates.");
                float px = ScaleX(cx, w), py = ScaleY(cy, h);
                int btn = verb == "right_click" ? 1 : 0;
                int clicks = verb == "double_click" ? 2 : 1;
                dirty |= router.HandlePointerMove(root, px, py, false);
                for (int i = 0; i < clicks; i++)
                {
                    dirty |= router.HandlePointerDown(root, px, py, btn, i + 1);
                    dirty |= router.HandlePointerUp(px, py, btn);
                }
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "drag":
                if (!TryParseQuad(args, out int x1, out int y1, out int x2, out int y2)) return Fail(verb, "Invalid drag coordinates.");
                float sx = ScaleX(x1, w), sy = ScaleY(y1, h), ex = ScaleX(x2, w), ey = ScaleY(y2, h);
                dirty |= router.HandlePointerMove(root, sx, sy, false);
                dirty |= router.HandlePointerDown(root, sx, sy, 0, 1);
                dirty |= router.HandlePointerMove(root, ex, ey, true);
                dirty |= router.HandlePointerUp(ex, ey, 0);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "scroll":
                if (!TryParseScroll(args, out _, out float dy)) return Fail(verb, "Invalid scroll command.");
                dirty = router.HandlePointerWheel(root, w * 0.5f, h * 0.5f, dy);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "type":
                if (string.IsNullOrEmpty(args) || ContainsDisallowedTypeChar(args)) return Fail(verb, "Invalid type text.");
                foreach (var rune in args.EnumerateRunes())
                    dirty |= router.HandleTextInput(rune.Value);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "key":
                if (!TryMapVirtualKey(args, out int vk, out InputModifiers mod)) return Fail(verb, $"Unsupported key '{args}'.");
                dirty |= router.HandleKeyDown(root, vk, mod);
                dirty |= router.HandleKeyUp(vk, InputModifiers.None);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            case "hotkey":
                if (!TryResolveHotkey(args, out var keys, out InputModifiers mods)) return Fail(verb, $"Invalid hotkey '{args}'.");
                for (int i = 0; i < keys.Count; i++)
                    dirty |= router.HandleKeyDown(root, keys[i], mods);
                for (int i = keys.Count - 1; i >= 0; i--)
                    dirty |= router.HandleKeyUp(keys[i], InputModifiers.None);
                return new FlashCuaDispatchResult(true, verb, dirty, false);
            default:
                return Fail(verb, $"Unknown FlashCUA verb '{verb}'.");
        }
    }

    public async Task<FlashCuaDispatchResult> DispatchGuardedToHeadlessWindowAsync(
        HeadlessWindow window,
        string rawAction,
        MouseTakeoverGuard? takeoverGuard = null,
        DeskActionPolicyGate? policyGate = null,
        DeskActionUndoJournal? undoJournal = null,
        string? approvalToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (takeoverGuard is not null && takeoverGuard.IsTripped)
            return Fail(ExtractVerbSafe(rawAction), takeoverGuard.TripReason ?? "Mouse takeover kill-switch is tripped.");

        if (policyGate is not null)
        {
            DeskPolicyDecision decision = policyGate.Evaluate(rawAction, approvalToken, consumeToken: true);
            if (!decision.IsAllowed)
                return Fail(ExtractVerbSafe(rawAction), $"Policy {decision.Risk} ({decision.RuleId}): {decision.Reason}");
        }

        using MouseTakeoverGuard.InjectedMoveScope scope = TryBeginInjectedScope(
            takeoverGuard,
            rawAction,
            Math.Max(1, window.Size.Width),
            Math.Max(1, window.Size.Height));

        FlashCuaDispatchResult result = await DispatchToHeadlessWindowAsync(window, rawAction, cancellationToken).ConfigureAwait(false);
        if (result.Ok && !result.IsDone && undoJournal is not null)
            undoJournal.Record(result.Verb, rawAction, target: window.Title);
        return result;
    }

    public async Task<FlashCuaDispatchResult> DispatchGuardedToRouterAsync(
        UiInputRouter router,
        VisualNode? root,
        int viewportWidth,
        int viewportHeight,
        string rawAction,
        MouseTakeoverGuard? takeoverGuard = null,
        DeskActionPolicyGate? policyGate = null,
        DeskActionUndoJournal? undoJournal = null,
        string? approvalToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(router);

        if (takeoverGuard is not null && takeoverGuard.IsTripped)
            return Fail(ExtractVerbSafe(rawAction), takeoverGuard.TripReason ?? "Mouse takeover kill-switch is tripped.");

        if (policyGate is not null)
        {
            DeskPolicyDecision decision = policyGate.Evaluate(rawAction, approvalToken, consumeToken: true);
            if (!decision.IsAllowed)
                return Fail(ExtractVerbSafe(rawAction), $"Policy {decision.Risk} ({decision.RuleId}): {decision.Reason}");
        }

        using MouseTakeoverGuard.InjectedMoveScope scope = TryBeginInjectedScope(
            takeoverGuard,
            rawAction,
            Math.Max(1, viewportWidth),
            Math.Max(1, viewportHeight));

        FlashCuaDispatchResult result = await DispatchToRouterAsync(router, root, viewportWidth, viewportHeight, rawAction, cancellationToken).ConfigureAwait(false);
        if (result.Ok && !result.IsDone && undoJournal is not null)
            undoJournal.Record(result.Verb, rawAction);
        return result;
    }

    private MouseTakeoverGuard.InjectedMoveScope TryBeginInjectedScope(
        MouseTakeoverGuard? guard,
        string rawAction,
        int viewportWidth,
        int viewportHeight)
    {
        if (guard is null || !TrySplitAction(rawAction, out string verb, out string args, out _))
            return default;

        if (verb is "move" or "click" or "right_click" or "double_click" && TryParsePair(args, out int x, out int y))
            return guard.BeginInjectedMove(ScaleX(x, viewportWidth), ScaleY(y, viewportHeight));

        if (verb == "drag" && TryParseQuad(args, out _, out _, out int x2, out int y2))
            return guard.BeginInjectedMove(ScaleX(x2, viewportWidth), ScaleY(y2, viewportHeight));

        return default;
    }

    private static string ExtractVerbSafe(string? rawAction) =>
        TrySplitAction(rawAction, out string verb, out _, out _) ? verb : string.Empty;

    private float ScaleX(int x, int viewportWidth) => Math.Clamp(x / (float)_coordinateWidth, 0f, 1f) * viewportWidth;
    private float ScaleY(int y, int viewportHeight) => Math.Clamp(y / (float)_coordinateHeight, 0f, 1f) * viewportHeight;
    private ulong NextTs() => Interlocked.Increment(ref _timestampNs);

    private Task DelayCoreAsync(int ms, CancellationToken ct)
    {
        int clamped = Math.Clamp(ms, 0, 10_000);
        if (clamped == 0) return Task.CompletedTask;
        return _delayAsync is not null ? _delayAsync(clamped, ct) : Task.Delay(clamped, ct);
    }

    private static FlashCuaDispatchResult Fail(string verb, string error) =>
        new(false, verb, false, false, error);

    private static bool TrySplitAction(string? raw, out string verb, out string args, out string? error)
    {
        verb = string.Empty;
        args = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) { error = "Empty FlashCUA action."; return false; }

        ReadOnlySpan<char> s = raw.AsSpan().Trim();
        if (s.Length < 3 || s[0] != '«' || s[^1] != '»')
        {
            error = "FlashCUA action must be wrapped in '«...»'.";
            return false;
        }

        ReadOnlySpan<char> body = s[1..^1];
        if (body.SequenceEqual("done")) { verb = "done"; return true; }

        int bang = body.IndexOf('!');
        if (bang <= 0 || bang == body.Length - 1) { error = "Malformed FlashCUA action body."; return false; }

        verb = body[..bang].ToString();
        args = body[(bang + 1)..].ToString();
        return true;
    }

    private static bool TryParsePair(string args, out int x, out int y)
    {
        x = y = 0;
        string[] parts = args.Split(',');
        return parts.Length == 2 &&
               TryParseBoundedInt(parts[0], 1, 4, out x) &&
               TryParseBoundedInt(parts[1], 1, 4, out y);
    }

    private static bool TryParseQuad(string args, out int x1, out int y1, out int x2, out int y2)
    {
        x1 = y1 = x2 = y2 = 0;
        string[] parts = args.Split(',');
        return parts.Length == 4 &&
               TryParseBoundedInt(parts[0], 1, 4, out x1) &&
               TryParseBoundedInt(parts[1], 1, 4, out y1) &&
               TryParseBoundedInt(parts[2], 1, 4, out x2) &&
               TryParseBoundedInt(parts[3], 1, 4, out y2);
    }

    private bool TryParseScroll(string args, out float dx, out float dy)
    {
        dx = dy = 0f;
        string[] parts = args.Split(',');
        if (parts.Length != 2 || !TryParseBoundedInt(parts[1], 1, 4, out int amt))
            return false;

        float mag = amt * _wheelDeltaPerUnit;
        switch (parts[0])
        {
            case "up": dy = mag; return true;
            case "down": dy = -mag; return true;
            case "right": dx = mag; return true;
            case "left": dx = -mag; return true;
            default: return false;
        }
    }

    private static bool TryParseBoundedInt(ReadOnlySpan<char> s, int minDigits, int maxDigits, out int val)
    {
        val = 0;
        if (s.Length < minDigits || s.Length > maxDigits) return false;
        for (int i = 0; i < s.Length; i++)
            if (s[i] is < '0' or > '9') return false;
        return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out val);
    }

    private static bool ContainsDisallowedTypeChar(string s)
    {
        for (int i = 0; i < s.Length; i++)
            if (s[i] is '«' or '»' || s[i] < 0x20) return true;
        return false;
    }

    private static bool TryResolveHotkey(string args, out List<int> vks, out InputModifiers mods)
    {
        vks = [];
        mods = InputModifiers.None;
        string[] parts = args.Split(',');
        if (parts.Length == 0) return false;
        foreach (string p in parts)
        {
            if (!TryMapVirtualKey(p, out int vk, out InputModifiers m)) return false;
            mods |= m;
            vks.Add(vk);
        }
        return true;
    }

    public static bool TryMapVirtualKey(string key, out int virtualKey, out InputModifiers modifier)
    {
        virtualKey = 0;
        modifier = InputModifiers.None;
        if (string.IsNullOrEmpty(key)) return false;

        if (key.Length == 1)
        {
            char c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = c;
                return true;
            }
        }

        switch (key.ToLowerInvariant())
        {
            case "enter": case "return": virtualKey = 0x0D; return true;
            case "tab": virtualKey = 0x09; return true;
            case "esc": case "escape": virtualKey = 0x1B; return true;
            case "backspace": virtualKey = 0x08; return true;
            case "space": virtualKey = 0x20; return true;
            case "ctrl": case "control": case "lctrl": virtualKey = 0x11; modifier = InputModifiers.Control; return true;
            case "shift": case "lshift": virtualKey = 0x10; modifier = InputModifiers.Shift; return true;
            case "alt": case "lalt": virtualKey = 0x12; modifier = InputModifiers.Alt; return true;
            case "win": case "super": case "meta": virtualKey = 0x5B; modifier = InputModifiers.Super; return true;
            case "left": virtualKey = 0x25; return true;
            case "up": virtualKey = 0x26; return true;
            case "right": virtualKey = 0x27; return true;
            case "down": virtualKey = 0x28; return true;
            case "delete": case "del": virtualKey = 0x2E; return true;
            default: return false;
        }
    }
}
