using GameAgent.Vision;

namespace GameAgent.Session.Tests;

public sealed class TaskBoardTests
{
    // Three independent inputs: foreground ticks, producer timestamps and captured frames.
    // No timer, thread, external process or game is needed to reproduce a sequence.
    private readonly TaskBoard board = new();
    private long tick = 20_000;
    private long stamp = 1_700_000_000_000;
    private static readonly GameState Low = new("SolarSystem", Mode: "foot", Health: 8, Oxygen: 12, Fuel: 7);
    private static readonly Region Button = new(.25, .25, .5, .5);

    public TaskBoardTests() => board.Advance(tick, true);

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void RecoveryCaptionNeedsFreshEvidenceAndAnUncorrectedAlert(bool quiet, bool corrected, bool show)
    {
        board.Monitor("oxygen", 20);
        Confirm(Low);
        Expect("oxygen");
        if (quiet) board.Mute(5);
        if (corrected) board.Correct();
        var ok = Low with { Oxygen = 92 };
        Sample(ok);
        Assert.Null(board.LatestRecovery);
        Sample(ok);
        var once = board.LatestRecovery;
        Assert.Equal(show, once != null);
        if (show) Assert.Contains("92%", once!.Message);
        board.Mute(0);
        Confirm(ok);
        Assert.Same(once, board.LatestRecovery);
    }

    [Fact]
    public void WatchOverlayDisappearsOnSuspendMuteCancelAndChange()
    {
        var frame = new Frame(new byte[64*48*4], 64, 48, 10);
        Assert.True(board.Watch(frame, Button));
        Assert.Equal(Button, board.WatchAnchor);
        board.Suspend();
        Assert.Null(board.WatchAnchor);
        board.Advance(++tick, true);
        board.Mute(2);
        Assert.Null(board.WatchAnchor);
        board.Mute(0);
        Assert.Equal(Button, board.WatchAnchor);
        board.Cancel("light");
        Assert.Null(board.WatchAnchor);
        Assert.True(board.Watch(frame, Button));
        board.ViewChanged();
        Assert.Null(board.WatchAnchor);
    }

    [Theory]
    [InlineData("ship", 500)]
    [InlineData("foot", 10)]
    public void NewContextCannotReceiveACorrectionForAPreviousReading(string mode, int seconds)
    {
        board.Monitor("oxygen", 20);
        Confirm(Low with { LoopSeconds = 420 });
        var old = Expect("oxygen");
        Sample(Low with { LoopSeconds = seconds, Mode = mode });
        Assert.False(board.CanCorrect);
        Assert.False(board.Current(old));
        board.Correct();
        Play(4000);
        Sample(Low with { LoopSeconds = seconds + 1, Mode = mode });
        Expect("oxygen");
    }

    private void Play(int milliseconds)
    {
        while (milliseconds > 0)
        {
            int step = Math.Min(500, milliseconds);
            board.Advance(tick += step, true);
            milliseconds -= step;
        }
    }

    private void Sample(GameState? data, long elapsed = 500) =>
        board.ObserveState(data, stamp += elapsed);

    private void Confirm(GameState data)
    {
        Sample(data);
        Sample(data);
    }

    private Notice Expect(string key)
    {
        var notice = Assert.IsType<Notice>(board.Take(true));
        Assert.Equal(key, notice.Key);
        Assert.True(board.Current(notice));
        Assert.False(string.IsNullOrWhiteSpace(notice.Proof));
        return notice;
    }

    private static Frame FrameAt(long time, bool bright = false, int width = 96)
    {
        const int height = 64;
        var pixels = new byte[4 * width * height];
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 4)
            {
                bool button = x >= width / 4 && x < 3 * width / 4 && y >= 16 && y < 48;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(button && bright ? 190 : 35);
                pixels[i + 3] = 255;
            }
        return new Frame(pixels, width, height, time);
    }

    private void ConfirmLight(long start = 0)
    {
        Assert.True(board.Watch(FrameAt(start), Button));
        foreach (int t in new[] { 100, 300, 500 }) board.ObserveLight(FrameAt(start + t, true));
    }

    [Fact]
    public void ThresholdIsStrictAndLatestValueIsReported()
    {
        board.Monitor("oxygen", 20);
        Confirm(Low with { Oxygen = 20 });
        Assert.Null(board.Take(true));
        Sample(Low);
        Assert.Null(board.Take(true));
        Sample(Low with { Oxygen = 9 });
        var notice = Expect("oxygen");
        Assert.Contains("9%", notice.Text);
        Assert.Contains("20%", notice.Text);
    }

    [Fact]
    public void DuplicateOutOfOrderAndTightlySpacedSamplesCannotConfirmAnAlert()
    {
        board.Monitor("fuel", 10);
        Sample(Low);
        for (int i = 0; i < 10; i++) board.ObserveState(Low, stamp);
        board.ObserveState(Low, stamp - 500);
        Sample(Low, 299);
        Assert.Null(board.Take(true));
        Sample(Low, 1);
        Expect("fuel");
    }

    [Fact]
    public void ConfirmationCannotBridgeAnInterruptedFeed()
    {
        board.Monitor("oxygen", 20);
        Sample(Low);
        Sample(Low, 1801);
        Assert.Null(board.Take(true));
        Sample(Low, 1800);
        Expect("oxygen");
    }

    [Fact]
    public void FreshContradictionInsideDebounceWithdrawsAQueuedAlert()
    {
        board.Monitor("health", 10);
        Confirm(Low);
        Assert.Null(board.Take(false));
        Sample(Low with { Health = 70 }, 100);
        Assert.Null(board.Take(true));
        Sample(Low);
        Assert.Null(board.Take(true));
        Sample(Low);
        Expect("health");
    }

    [Fact]
    public void FastFirstCounterexampleBreaksConsecutiveLowSampleRequirement()
    {
        board.Monitor("fuel", 10);
        Sample(Low);
        Sample(Low with { Fuel = 10 }, 50);
        Sample(Low);
        Assert.Null(board.Take(true));
        Sample(Low);
        Expect("fuel");
    }

    [Theory]
    [InlineData("no state")]
    [InlineData("no timestamp")]
    [InlineData("missing field")]
    [InlineData("menu")]
    [InlineData("paused")]
    public void UnavailableEvidenceClearsBothPendingAndPartialGaugeConfirmation(string reason)
    {
        board.Monitor("oxygen", 20);
        Confirm(Low);
        switch (reason)
        {
            case "no state": Sample(null); break;
            case "no timestamp": board.ObserveState(Low, null); break;
            case "missing field": Sample(Low with { Oxygen = null }); break;
            case "menu": Sample(Low with { Mode = "menu" }); break;
            case "paused": Sample(Low with { Paused = true }); break;
        }
        Assert.Null(board.Take(true));
        Sample(Low);
        Assert.Null(board.Take(true));
        Sample(Low);
        Expect("oxygen");
    }

    [Fact]
    public void MissingOneGaugeDoesNotInvalidateAnother()
    {
        board.Monitor("oxygen", 20);
        board.Monitor("health", 10);
        Sample(Low);
        Sample(Low with { Oxygen = null });
        Expect("health");
    }

    [Fact]
    public void PilotAndSuitFuelAreNeverCombined()
    {
        board.Monitor("fuel", 10);
        Sample(Low);
        var ship = Low with { Mode = "ship" };
        Sample(ship);
        Assert.Null(board.Take(true));
        Sample(ship);
        var alert = Expect("fuel");
        Play(3500);
        Sample(Low);
        Assert.False(board.Current(alert));
        Assert.Null(board.Take(true));
        Sample(Low);
        Expect("fuel");
    }

    [Fact]
    public void NoRepeatUntilTwoConfirmedRecoveriesWithHysteresis()
    {
        board.Monitor("oxygen", 20);
        Confirm(Low);
        var first = Expect("oxygen");
        Play(4000);
        Confirm(Low with { Oxygen = 22 });
        Assert.False(board.Current(first));
        Sample(Low with { Oxygen = 23 });
        Confirm(Low);
        Assert.Null(board.Take(true));
        Confirm(Low with { Oxygen = 23 });
        Confirm(Low);
        var second = Expect("oxygen");
        Assert.True(second.Id > first.Id);
        Assert.Single(board.Events, x => x.Origin == "状态复核");
    }

    [Fact]
    public void CorrectionNeedsRecoveryAndDoesNotCountAsARecovery()
    {
        board.Monitor("oxygen", 100);
        Confirm(Low);
        var previous = Expect("oxygen");
        board.Correct();
        Assert.False(board.CanCorrect);
        Assert.False(board.Current(previous));
        board.Correct();
        Play(3500);
        Confirm(Low);
        Assert.Null(board.Take(true));
        Confirm(Low with { Oxygen = 100 });
        Confirm(Low);
        Expect("oxygen");
        Assert.Contains("确认恢复 0 次", board.Summary());
        Assert.Contains("纠正 1 次", board.Summary());
    }

    [Fact]
    public void ReplacingAnExistingWatchRemovesItsOldAlertAndEvidence()
    {
        board.Monitor("oxygen", 30);
        Confirm(Low);
        var old = Expect("oxygen");
        board.Monitor("oxygen", 10);
        Assert.False(board.Current(old));
        Assert.False(board.CanCorrect);
        Assert.Single(board.Rows());
        Play(3500);
        Confirm(Low);
        Assert.Null(board.Take(true));
        Confirm(Low with { Oxygen = 0 });
        Expect("oxygen");
    }

    [Fact]
    public void WrongGaugeNameOrThresholdLeavesExistingWatchIntact()
    {
        board.Monitor("health", 12);
        board.Monitor("shield", 10);
        board.Monitor("health", 0);
        board.Monitor("health", 101);
        Assert.Equal(1, board.Count);
        Assert.True(board.Watching("health"));
        Assert.False(board.Watching("shield"));
        Confirm(Low);
        Assert.Contains("12%", Expect("health").Text);
    }

    [Fact]
    public void ReturningFromBackgroundNeedsTwoNewSamples()
    {
        board.Monitor("oxygen", 20);
        Confirm(Low);
        board.Advance(tick, false);
        Assert.False(board.Active);
        Confirm(Low);
        Assert.Null(board.Take(true));
        board.Advance(tick += 60000, true);
        Assert.Equal(0, board.Played);
        Sample(Low);
        Assert.Null(board.Take(true));
        Sample(Low);
        Expect("oxygen");
    }

    [Fact]
    public void ForegroundCountdownIgnoresSleepingClockJumpsRewindsAndRemoteTimestamps()
    {
        board.SetTimer(5, "看地图");
        Play(2000);
        board.Advance(tick += 60_000, true);
        board.Advance(tick -= 2000, true);
        Sample(Low, 86400000);
        board.Advance(tick, false);
        board.Advance(tick += 7200000, true);
        Assert.Equal(2000, board.Played);
        Play(2999);
        Assert.Contains("00:01", board.Status());
        Assert.Null(board.Take(true));
        Play(1);
        Assert.Contains("看地图", Expect("timer").Text);
        Assert.Equal(0, board.Count);
        Play(5000);
        Assert.Null(board.Take(true));
    }

    [Fact]
    public void ValidTimerReplacesPreviousDeadlineAndText()
    {
        board.SetTimer(5, "原定");
        Play(4000);
        board.SetTimer(6, "改期");
        Play(1000);
        Assert.Null(board.Take(true));
        Assert.DoesNotContain("原定", board.Status());
        Play(5000);
        Assert.Contains("改期", Expect("timer").Text);
    }

    [Fact]
    public void InvalidTimerDoesNotOverwriteValidRequest()
    {
        board.SetTimer(7200, "最晚");
        Assert.Contains("120:00", board.Status());
        board.SetTimer(5, "保留此条");
        board.SetTimer(4, "太短");
        board.SetTimer(7201, "太长");
        board.SetTimer(8, new string('字', 97));
        Play(5000);
        Assert.Contains("保留此条", Expect("timer").Text);
    }

    [Fact]
    public void QuietPeriodAgesWithPlayTimeWhileTimerStillRuns()
    {
        board.SetTimer(5, "");
        board.Mute(10);
        Play(5000);
        Assert.True(board.Quiet);
        Assert.Null(board.Take(true));
        board.Suspend();
        board.Advance(tick += 30000, true);
        Assert.Equal(5000, board.SilentRemaining);
        board.Mute(-1);
        board.Mute(7201);
        Play(4999);
        Assert.Null(board.Take(true));
        Play(1);
        Assert.False(board.Quiet);
        Assert.Equal(0, board.SilentRemaining);
        Assert.Contains("时间到了", Expect("timer").Text);
    }

    [Fact]
    public void MutedAlertIsDiscardedIfItsConditionNoLongerHolds()
    {
        board.Monitor("oxygen", 20);
        board.Mute(60);
        Confirm(Low);
        Assert.Null(board.Take(true));
        Sample(Low with { Oxygen = 30 });
        board.Mute(0);
        Assert.Null(board.Take(true));
        Confirm(Low);
        Expect("oxygen");
    }

    [Fact]
    public void SimultaneousLowsUseSafetyPriorityWithoutTalkingOverUserOrRepeating()
    {
        board.Monitor("fuel", 20);
        board.Monitor("health", 20);
        board.Monitor("oxygen", 20);
        board.SetTimer(5, "回去");
        Play(5000);
        Confirm(Low);
        Assert.Null(board.Take(false));
        Assert.False(board.CanCorrect);
        var first = Expect("oxygen");
        foreach (string key in new[] { "health", "fuel", "timer" })
        {
            for (int i = 0; i < 6; i++) { Play(500); Sample(Low); }
            Play(499);
            Assert.Null(board.Take(true));
            Play(1);
            Sample(Low);
            Expect(key);
            Assert.False(board.Current(first));
        }
        Play(3500);
        Confirm(Low);
        Assert.Null(board.Take(true));
    }

    [Fact]
    public void QueuedGaugeRecheckedDuringGapLetsTimerThroughAfterRecovery()
    {
        board.SetTimer(5, "继续");
        board.Monitor("health", 20);
        board.Monitor("fuel", 20);
        Play(5000);
        Confirm(Low);
        Expect("health");
        Sample(Low with { Fuel = 90 });
        Play(3500);
        Expect("timer");
    }

    [Fact]
    public void CancellingOneTaskKeepsTheOthersAndInvalidatesItsCorrection()
    {
        board.Monitor("oxygen", 20);
        board.SetTimer(5, "还在");
        Confirm(Low);
        var first = Expect("oxygen");
        board.Cancel("oxygen");
        board.Cancel("unknown");
        Assert.False(board.CanCorrect);
        Assert.False(board.Current(first));
        Assert.Equal("timer", Assert.Single(board.Rows()).Key);
        Play(5000);
        Expect("timer");
    }

    [Fact]
    public void CancelAllDropsDueAndPendingAlertsButKeepsGameGoal()
    {
        board.SetGoal("找洞口");
        board.Monitor("fuel", 50);
        board.SetTimer(5, "返回");
        Play(5000);
        ConfirmLight();
        Confirm(Low);
        Assert.Equal(3, board.Count);
        board.Cancel("all");
        Assert.Equal(0, board.Count);
        Assert.Empty(board.Rows());
        Assert.Null(board.Take(true));
        Assert.Equal("找洞口", board.Goal);
    }

    [Fact]
    public void SceneSwitchClearsOldRegionAndPartialGaugeConfirmation()
    {
        board.Monitor("oxygen", 20);
        Sample(Low);
        ConfirmLight();
        var next = Low with { Scene = "Next" };
        Sample(next);
        Assert.False(board.WatchingLight);
        Assert.Null(board.Take(true));
        Sample(next);
        Expect("oxygen");
    }

    [Fact]
    public void NewLoopRearmsTheSameWatchButDoesNotCompleteThePlayersGoal()
    {
        board.SetGoal("着陆");
        board.Monitor("health", 15);
        Confirm(Low with { LoopSeconds = 680 });
        var old = Expect("health");
        Play(3500);
        Sample(Low with { LoopSeconds = 678 });
        Assert.Null(board.Take(true));
        Sample(Low with { LoopSeconds = 1 });
        Assert.False(board.Current(old));
        Assert.Null(board.Take(true));
        Sample(Low with { LoopSeconds = 2 });
        Expect("health");
        Assert.Single(board.Events, x => x.Message.Contains("循环重新开始"));
        Assert.Equal("着陆", board.Goal);
        Assert.Contains("完成目标 0 个", board.Summary());
    }

    [Fact]
    public void OnlyStableLocationsAreLoggedAndRepeatedSamplesAreIgnored()
    {
        var start = Low with { Location = "TimberHearth" };
        var end = Low with { Location = "Ship" };
        Sample(start);
        board.ObserveState(start, stamp);
        Sample(end);
        Assert.DoesNotContain(board.Events, e => e.Origin == "区域");
        Confirm(end);
        Assert.Equal("Ship", Assert.Single(board.Events, e => e.Origin == "区域").Message);
        Confirm(start);
        Assert.Equal(new[] { "Ship", "TimberHearth" },
            board.Events.Where(e => e.Origin == "区域").Select(e => e.Message));
    }

    [Fact]
    public void LightNeedsSeveralFramesAndOutranksADueTimer()
    {
        board.SetTimer(5, "休息");
        Assert.True(board.Watch(FrameAt(0), Button));
        for (int i = 0; i < 5; i++) board.ObserveLight(FrameAt(100, true));
        board.ObserveLight(FrameAt(300, true));
        Assert.Null(board.Take(true));
        board.ObserveLight(FrameAt(500, true));
        Play(5000);
        var first = Expect("light");
        board.ObserveLight(FrameAt(650));
        board.ObserveLight(FrameAt(850));
        Assert.False(board.Current(first));
        Assert.Contains("确认恢复 1 次", board.Summary());
        Play(3500);
        Expect("timer");
    }

    [Fact]
    public void AButtonThatWentDarkWhileMutedIsNotAnnouncedAfterwards()
    {
        board.Mute(10);
        ConfirmLight();
        board.ObserveLight(FrameAt(650));
        board.ObserveLight(FrameAt(850));
        board.Mute(0);
        Assert.Null(board.Take(true));
        Assert.Contains("确认恢复 0 次", board.Summary());
        foreach (int t in new[] { 1000, 1200, 1400 }) board.ObserveLight(FrameAt(t, true));
        Expect("light");
    }

    [Fact]
    public void InvalidSelectionOrLostResolutionCannotProduceLightAlert()
    {
        Assert.False(board.Watch(FrameAt(0), new Region(0, 0, .01, .01)));
        Assert.False(board.WatchingLight);
        ConfirmLight();
        board.ObserveLight(FrameAt(700, true, 144));
        Assert.False(board.WatchingLight);
        Assert.Null(board.Take(true));
    }

    [Fact]
    public void CorrectingLightRequiresReselectionAndViewChangesRevokeIt()
    {
        ConfirmLight();
        var previous = Expect("light");
        board.Correct();
        Assert.False(board.Current(previous));
        Assert.False(board.WatchingLight);
        ConfirmLight(1000);
        board.ViewChanged();
        Assert.False(board.WatchingLight);
        Play(3500);
        Assert.Null(board.Take(true));
        Assert.Contains("转场 1 次", board.Summary());
    }

    [Fact]
    public void NewCaptureRestoresOnlyGoalAndCompletionRequiresPlayerConfirmation()
    {
        board.SetGoal("回到飞船");
        board.SetTimer(5, "起飞");
        board.Mute(60);
        Confirm(Low with { Location = "Ship" });
        Assert.Contains("待继续 · 回到飞船", board.Recap());
        var next = new TaskBoard();
        next.SetGoal(board.Goal, restored: true);
        Assert.Equal("上次目标", Assert.Single(next.Events).Origin);
        Assert.False(next.Quiet);
        Assert.Equal(0, next.Count);
        Assert.Contains("完成目标 0 个", next.Recap());
        next.SetGoal("");
        next.SetGoal("");
        Assert.Contains("完成目标 1 个", next.Recap());
        Assert.Single(next.Events, e => e.Origin == "玩家确认");
    }

    [Fact]
    public void TimelineAndRecapAreBoundedAndStampedInForegroundTime()
    {
        Assert.Empty(board.Events);
        for (int i = 1; i <= 60; i++)
        {
            Play(1000);
            board.Log("记录", $"条目[{i}]");
        }
        Assert.Equal(48, board.Events.Count);
        Assert.Equal("00:13", board.Events[0].Stamp);
        Assert.Equal("01:00", board.Events[^1].Stamp);
        Assert.Equal(8, board.Timeline().Split('\n').Length);
        Assert.DoesNotContain("条目[52]", board.Timeline());
        Assert.Contains("条目[53]", board.Timeline());
        Assert.DoesNotContain("条目[57]", board.Recap());
        Assert.Contains("条目[58]", board.Recap());
    }
}
