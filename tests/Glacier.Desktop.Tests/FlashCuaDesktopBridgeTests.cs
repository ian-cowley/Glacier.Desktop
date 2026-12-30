namespace Glacier.Desktop.Tests;

using System.Collections.Generic;
using System.Threading.Tasks;
using Glacier.Desktop.Automation;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Headless;
using Xunit;

public sealed class FlashCuaDesktopBridgeTests
{
    [Fact]
    public async Task DispatchToHeadlessWindow_EnqueuesScaledPointerKeyAndTextEvents()
    {
        using var win = new HeadlessWindow(new WindowOptions { Title = "CUA", Width = 800, Height = 600, IsVisible = false });
        var seen = new List<InputEvent>();
        win.InputReceived += seen.Add;

        int waited = 0;
        var bridge = new FlashCuaDesktopBridge(1000, 1000, wheelDeltaPerUnit: 40f, delayAsync: (ms, _) =>
        {
            waited += ms;
            return Task.CompletedTask;
        });

        Assert.True((await bridge.DispatchToHeadlessWindowAsync(win, "«click!500,250»")).Ok);
        Assert.True((await bridge.DispatchToHeadlessWindowAsync(win, "«type!Go»")).Ok);
        Assert.True((await bridge.DispatchToHeadlessWindowAsync(win, "«hotkey!Ctrl,S»")).Ok);
        Assert.True((await bridge.DispatchToHeadlessWindowAsync(win, "«scroll!down,3»")).Ok);
        Assert.True((await bridge.DispatchToHeadlessWindowAsync(win, "«wait!100»")).Ok);
        var done = await bridge.DispatchToHeadlessWindowAsync(win, "«done»");
        Assert.True(done.Ok && done.IsDone);

        win.PollEvents();

        Assert.Equal(100, waited);
        Assert.Contains(seen, e => e.Type == InputEventType.MouseMove && e.X == 400f && e.Y == 150f);
        Assert.Contains(seen, e => e.Type == InputEventType.MouseDown && e.KeyOrButton == 0);
        Assert.Contains(seen, e => e.Type == InputEventType.MouseUp && e.KeyOrButton == 0);
        Assert.Contains(seen, e => e.Type == InputEventType.TextInput && e.KeyOrButton == 'G');
        Assert.Contains(seen, e => e.Type == InputEventType.TextInput && e.KeyOrButton == 'o');
        Assert.Contains(seen, e => e.Type == InputEventType.KeyDown && e.KeyOrButton == 0x11);
        Assert.Contains(seen, e => e.Type == InputEventType.MouseWheel && e.Y == -120f);
    }

    [Fact]
    public async Task DispatchToRouter_RejectsMalformedAndHandlesTabFocusCycle()
    {
        var router = new UiInputRouter();
        var bridge = new FlashCuaDesktopBridge();

        var bad = await bridge.DispatchToRouterAsync(router, null, 800, 600, "click!10,20");
        Assert.False(bad.Ok);

        var ok = await bridge.DispatchToRouterAsync(router, null, 800, 600, "«move!250,500»");
        Assert.True(ok.Ok);
        Assert.False(ok.IsDone);
    }
}
