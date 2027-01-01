namespace Glacier.Desktop.Tests;

using System;
using System.Diagnostics;
using Glacier.Desktop.Automation;
using Glacier.Desktop.Automation.MacOs;
using Glacier.Desktop.Automation.Windows;
using Xunit;
using Xunit.Abstractions;

public sealed class OsDeskDriverTests(ITestOutputHelper output)
{
    private sealed class FakeOsInputDriver(OsInputDriverOptions options) : IOsInputDriver
    {
        public string BackendName => "FakeOsInput";
        public bool DryRun => options.DryRun;
        public bool AllowLiveOsInjection => options.AllowLiveOsInjection;
        public OsCursorPoint Cursor { get; set; } = new(100f, 100f);
        public int Calls { get; private set; }

        public OsCursorPoint GetCursorPosition() => Cursor;
        public bool SendMouseMove(float x, float y) { if (!options.IsLiveInjectionAllowed) return false; Calls++; Cursor = new(x, y); return true; }
        public bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1) { if (!options.IsLiveInjectionAllowed) return false; Calls++; Cursor = new(x, y); return true; }
        public bool SendScroll(float deltaX, float deltaY) { if (!options.IsLiveInjectionAllowed) return false; Calls++; return true; }
        public bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false) { if (!options.IsLiveInjectionAllowed) return false; Calls++; return true; }
        public bool SendUnicodeText(string text) { if (!options.IsLiveInjectionAllowed) return false; Calls++; return true; }
        public void Dispose() { }
    }

    [Fact]
    public void DriverOptions_DefaultToFailClosedDryRun()
    {
        var opts = new OsInputDriverOptions();
        Assert.True(opts.DryRun);
        Assert.False(opts.AllowLiveOsInjection);
        Assert.False(opts.IsLiveInjectionAllowed);

        Assert.False(new OsInputDriverOptions { DryRun = false, AllowLiveOsInjection = false }.IsLiveInjectionAllowed);
        Assert.False(new OsInputDriverOptions { DryRun = true, AllowLiveOsInjection = true }.IsLiveInjectionAllowed);
        Assert.True(new OsInputDriverOptions { DryRun = false, AllowLiveOsInjection = true }.IsLiveInjectionAllowed);
    }

    [Fact]
    public void Win32AndMacOsDrivers_RefuseAllWritesInDefaultDryRunMode()
    {
        using var win = new Win32InputDriver();
        Assert.True(win.DryRun);
        Assert.False(win.AllowLiveOsInjection);
        Assert.False(win.SendMouseMove(10, 10));
        Assert.False(win.SendMouseClick(10, 10));
        Assert.False(win.SendScroll(0, -120));
        Assert.False(win.SendKey(0x0D, true));
        Assert.False(win.SendUnicodeText("never sent"));

        using var mac = new MacOsInputDriver();
        Assert.True(mac.DryRun);
        Assert.False(mac.AllowLiveOsInjection);
        Assert.False(mac.SendMouseMove(10, 10));
        Assert.False(mac.SendMouseClick(10, 10));
        Assert.False(mac.SendScroll(0, -120));
        Assert.False(mac.SendKey(36, true));
        Assert.False(mac.SendUnicodeText("never sent"));
    }

    [Fact]
    public void GuardedOsInputDriver_EnforcesDryRunPolicyGateTakeoverAndUndo()
    {
        // DryRun inner rejects live sends.
        var dryInner = new FakeOsInputDriver(new OsInputDriverOptions());
        using var guardedDry = new GuardedOsInputDriver(dryInner);
        Assert.False(guardedDry.SendMouseClick(200, 200));
        Assert.Equal(0, dryInner.Calls);
        Assert.Contains("DryRun", guardedDry.LastBlockReason, StringComparison.OrdinalIgnoreCase);

        // Opted-in live fake driver allows safe actions, blocks destructive text, trips on cursor jump.
        var liveInner = new FakeOsInputDriver(new OsInputDriverOptions { DryRun = false, AllowLiveOsInjection = true });
        var clock = new ManualClock(new DateTimeOffset(2027, 1, 1, 7, 30, 0, TimeSpan.Zero));
        var takeover = new MouseTakeoverGuard(takeoverDeltaThresholdPx: 10f, injectionGraceWindow: TimeSpan.FromMilliseconds(100), timeProvider: clock);
        using var guardedLive = new GuardedOsInputDriver(liveInner, takeoverGuard: takeover);

        Assert.True(guardedLive.SendMouseClick(200, 200));
        Assert.Equal(1, liveInner.Calls);
        Assert.Equal(1, guardedLive.UndoJournal.Count);

        Assert.False(guardedLive.SendUnicodeText("rm -rf /tmp/boom"));
        Assert.Equal(1, liveInner.Calls);
        Assert.Contains("Blocked", guardedLive.LastBlockReason, StringComparison.OrdinalIgnoreCase);

        // External user cursor movement past grace window trips kill-switch immediately.
        clock.Advance(TimeSpan.FromMilliseconds(300));
        liveInner.Cursor = new(600f, 600f);
        Assert.False(guardedLive.SendMouseClick(220, 220));
        Assert.True(takeover.IsTripped);
        Assert.Equal(1, liveInner.Calls);
    }

    [Fact]
    public void LiveScreenCapturer_ReadOnlyNonDestructiveCaptureOnCurrentOs()
    {
        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("Skipping Win32 live capture check on non-Windows host.");
            return;
        }

        using IScreenCapturer capturer = OsDeskDriverFactory.CreateScreenCapturer(preferDxgi: true);
        int w = capturer.Width;
        int h = capturer.Height;
        Assert.True(w > 0 && h > 0, $"Expected positive desktop resolution, got {w}x{h}");

        byte[] frame1 = new byte[checked(w * h * 4)];
        byte[] frame2 = new byte[checked(w * h * 4)];

        var sw = Stopwatch.StartNew();
        bool ok1 = capturer.CaptureBgra32(frame1, out int w1, out int h1);
        double cap1Ms = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        bool ok2 = capturer.CaptureBgra32(frame2, out int w2, out int h2);
        double cap2Ms = sw.Elapsed.TotalMilliseconds;

        using IOsInputDriver dryInput = OsDeskDriverFactory.CreateInputDriver();
        OsCursorPoint cursor = dryInput.GetCursorPosition();

        Assert.True(ok1 && ok2, $"Live screen capture failed on backend {capturer.BackendName}");
        Assert.True(w1 > 0 && h1 > 0 && w2 == w1 && h2 == h1);
        output.WriteLine($"Backend={capturer.BackendName} Resolution={w1}x{h1} Cap1={cap1Ms:F2}ms Cap2={cap2Ms:F2}ms Cursor=({cursor.X},{cursor.Y}) DryRun={dryInput.DryRun}");
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
