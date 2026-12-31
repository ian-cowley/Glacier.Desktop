namespace Glacier.Desktop.Tests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Glacier.Desktop.Automation;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Headless;
using Xunit;

public sealed class GlacierDeskSafetyTests
{
    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    [Fact]
    public void MouseTakeoverGuard_AllowsInjectedMovesAndTripsOnExternalDelta()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 6, 0, 0, TimeSpan.Zero));
        var guard = new MouseTakeoverGuard(takeoverDeltaThresholdPx: 10f, injectionGraceWindow: TimeSpan.FromMilliseconds(200), timeProvider: clock);
        MouseTakeoverEvent? captured = null;
        guard.TakeoverTripped += evt => captured = evt;

        using (guard.BeginInjectedMove(100f, 200f))
        {
            Assert.True(guard.ObservePointerPosition(100f, 200f, isInjected: true));
            Assert.True(guard.ObservePointerPosition(104f, 202f, isInjected: false)); // minor jitter within threshold
        }

        // Advance past grace window and simulate physical user mouse grab (+45px).
        clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.False(guard.ObservePointerPosition(149f, 202f, isInjected: false));
        Assert.True(guard.IsTripped);
        Assert.NotNull(captured);
        Assert.True(captured!.Value.UserDeltaPx > 40f);

        Assert.Throws<ArgumentException>(() => guard.Reset(" "));
        guard.Reset("operator resumed after inspection");
        Assert.False(guard.IsTripped);
        Assert.True(guard.ObservePointerPosition(200f, 200f, isInjected: false));
    }

    [Fact]
    public void PolicyGate_EnforcesFailClosedClassificationAndSingleUseTokens()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 6, 0, 0, TimeSpan.Zero));
        var gate = new DeskActionPolicyGate(TimeSpan.FromSeconds(30), clock);

        Assert.True(gate.Evaluate("«click!500,500»").IsAllowed);
        Assert.Equal(DeskActionRisk.Safe, gate.Evaluate("«type!hello world»").Risk);

        // Unconditionally blocked patterns can never be bypassed even with a token.
        var rmRf = gate.Evaluate("«type!rm -rf /tmp/test»");
        Assert.Equal(DeskActionRisk.Blocked, rmRf.Risk);
        Assert.False(rmRf.IsAllowed);
        string bogusToken = gate.IssueApprovalToken("«type!rm -rf /tmp/test»", "attempt bypass");
        Assert.False(gate.Evaluate("«type!rm -rf /tmp/test»", bogusToken, consumeToken: true).IsAllowed);

        Assert.Equal(DeskActionRisk.Blocked, gate.Evaluate("«hotkey!Ctrl,Alt,Del»").Risk);
        Assert.Equal(DeskActionRisk.Blocked, gate.Evaluate("invalid-no-delims").Risk);

        // NeedsConfirmation requires exact single-use token.
        const string sendCmd = "«type!send payment $500»";
        var unapproved = gate.Evaluate(sendCmd);
        Assert.Equal(DeskActionRisk.NeedsConfirmation, unapproved.Risk);
        Assert.False(unapproved.IsAllowed);
        Assert.True(unapproved.RequiresApproval);

        string token = gate.IssueApprovalToken(sendCmd, "operator confirmed");
        // Token bound to exact command fingerprint.
        Assert.False(gate.Evaluate("«type!send payment $999»", token, consumeToken: true).IsAllowed);
        // Valid first use succeeds and consumes token.
        Assert.True(gate.Evaluate(sendCmd, token, consumeToken: true).IsAllowed);
        // Replay rejected.
        Assert.False(gate.Evaluate(sendCmd, token, consumeToken: true).IsAllowed);
    }

    [Fact]
    public async Task UndoJournal_ComputesInverseRilAndRollsBackToCheckpoint()
    {
        var journal = new DeskActionUndoJournal(maxEntries: 10);
        var reverted = new List<string>();

        journal.Record("type", "«type!alpha»", rollbackHook: _ => { reverted.Add("alpha"); return ValueTask.FromResult(true); });
        long cp = journal.CreateCheckpoint("before-scroll");
        journal.Record("scroll", "«scroll!down,3»", rollbackHook: _ => { reverted.Add("scroll"); return ValueTask.FromResult(true); });
        journal.Record("drag", "«drag!10,20,300,400»", rollbackHook: _ => { reverted.Add("drag"); return ValueTask.FromResult(true); });

        Assert.Equal(4, journal.Count);
        DeskUndoResult result = await journal.UndoToCheckpointAsync(cp);

        Assert.Equal(2, result.UndoneCount);
        Assert.Equal(2, result.HooksExecuted);
        Assert.Equal(0, result.HooksFailed);
        Assert.Equal(["drag", "scroll"], reverted);
        Assert.Contains("«drag!300,400,10,20»", result.InverseRilHints);
        Assert.Contains("«scroll!up,3»", result.InverseRilHints);
        Assert.Equal(2, journal.Count); // checkpoint + alpha remain
    }

    [Fact]
    public void VoiceTriggerGuard_EnforcesPushToTalkMusicSuppressionAutoMuteAndCircuitBreaker()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 6, 0, 0, TimeSpan.Zero));
        var guard = new DeskVoiceTriggerGuard(
            requirePushToTalk: true,
            suppressWhenSystemAudioPlaying: true,
            musicMinSustainedFrames: 6,
            musicMaxEnergyCv: 0.25f,
            idleAutoMuteTimeout: TimeSpan.FromSeconds(10),
            maxActionsPerSession: 2,
            maxTokensPerSession: 100,
            timeProvider: clock);

        // Push-to-talk default: refuses arm without PTT and refuses when system media is playing.
        Assert.False(guard.TryArm(pushToTalkPressed: false, isSystemAudioPlaying: false, out _));
        Assert.False(guard.TryArm(pushToTalkPressed: true, isSystemAudioPlaying: true, out _));
        Assert.True(guard.TryArm(pushToTalkPressed: true, isSystemAudioPlaying: false, out _));

        float[] speech = GenerateSine(16000, 320, freqHz: 420f, amplitude: 0.2f);
        VoiceFrameAnalysis ok = guard.AnalyzePcmFrame(speech, loopbackRms: 0f, isSystemAudioPlaying: false);
        Assert.True(ok.IsAccepted);
        Assert.Equal(VoiceTriggerDecision.AcceptedSpeech, ok.Decision);

        // Loopback bleed rejected when media plays.
        VoiceFrameAnalysis bleed = guard.AnalyzePcmFrame(speech, loopbackRms: 0.15f, isSystemAudioPlaying: true);
        Assert.False(bleed.IsAccepted);
        Assert.Equal(VoiceTriggerDecision.RejectedLoopbackBleed, bleed.Decision);

        // Continuous steady low-variance music bed rejected after sustained threshold.
        VoiceFrameAnalysis music = default;
        for (int i = 0; i < 8; i++)
            music = guard.AnalyzePcmFrame(speech, loopbackRms: 0f, isSystemAudioPlaying: false);
        Assert.False(music.IsAccepted);
        Assert.Equal(VoiceTriggerDecision.RejectedContinuousMusic, music.Decision);

        // Idle auto-mute timeout disarms cleanly.
        clock.Advance(TimeSpan.FromSeconds(11));
        VoiceFrameAnalysis muted = guard.AnalyzePcmFrame(speech);
        Assert.False(muted.IsAccepted);
        Assert.Equal(VoiceTriggerDecision.RejectedAutoMutedIdle, muted.Decision);
        Assert.False(guard.GetStatus().IsArmed);

        // Session action/token circuit breaker trips fail-closed.
        Assert.True(guard.TryConsumeBudget(actions: 1, estimatedTokens: 40, out _));
        Assert.True(guard.TryConsumeBudget(actions: 1, estimatedTokens: 40, out _));
        Assert.False(guard.TryConsumeBudget(actions: 1, estimatedTokens: 10, out _));
        Assert.True(guard.GetStatus().CircuitBreakerTripped);
        Assert.False(guard.TryArm(pushToTalkPressed: true, isSystemAudioPlaying: false, out _));
    }

    [Fact]
    public async Task FlashCuaDesktopBridge_GuardedDispatchEnforcesRailsAndRecordsUndo()
    {
        using var win = new HeadlessWindow(new WindowOptions { Title = "Desk", Width = 800, Height = 600, IsVisible = false });
        var guard = new MouseTakeoverGuard(takeoverDeltaThresholdPx: 10f);
        var gate = new DeskActionPolicyGate();
        var journal = new DeskActionUndoJournal();
        var bridge = new FlashCuaDesktopBridge();

        var safe = await bridge.DispatchGuardedToHeadlessWindowAsync(win, "«click!500,500»", guard, gate, journal);
        Assert.True(safe.Ok);
        Assert.Equal(1, journal.Count);

        var blocked = await bridge.DispatchGuardedToHeadlessWindowAsync(win, "«type!rm -rf /»", guard, gate, journal);
        Assert.False(blocked.Ok);
        Assert.Equal(1, journal.Count);

        guard.Trip("user moved mouse");
        var tripped = await bridge.DispatchGuardedToHeadlessWindowAsync(win, "«click!100,100»", guard, gate, journal);
        Assert.False(tripped.Ok);
        Assert.Equal(1, journal.Count);
    }

    private static float[] GenerateSine(int sampleRate, int count, float freqHz, float amplitude)
    {
        var buf = new float[count];
        for (int i = 0; i < count; i++)
            buf[i] = amplitude * MathF.Sin(2f * MathF.PI * freqHz * i / sampleRate);
        return buf;
    }
}
