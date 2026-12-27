using System.Text.Json;
using GameAgent.Guides;
using GameAgent.Inference;
using static GameAgent.Session.Tests.TrackingSessionTests;

namespace GameAgent.Session.Tests;

public sealed class QuestionsTests
{
    private static readonly GuideEntry Entry = new("puzzle", "钟楼", ["钟楼入口"],
        "注意钟声的间隔。", "入口在第七面钟下。", ["钟楼"]);
    private static readonly Scene Current = new(Solid(800, 30), Solid(0, 10), Box, 42);
    private static byte[] Encode(Frame frame) => [frame.Bgra[0]];
    private static byte[] Forbidden(Frame _) => throw new InvalidOperationException("Unexpected image encoding");

    [Fact]
    public async Task ApiCannotBeUsedForLocalContextQuestions()
    {
        await using var api = new ApiModel("https://example.invalid/v1", "test", "");
        var info = new GameContext("private", null, null);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Questions(api, Encode).Ask("钟楼入口", Current, info, default));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ExternalTextNeverEncodesHistoryOrAcceptsCoordinates(bool includeImage, bool currentFrame)
    {
        await using var model = new Model();
        var scene = currentFrame ? Current : Current with { Latest = null };
        var reply = await new Questions(model, Forbidden)
            .AskExternal("  钟楼入口，只给提示  ", scene, "Magpie", includeImage, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal("钟楼入口，只给提示", model.Query);
        Assert.Empty(model.Prompt);
        Assert.Empty(model.Jpeg);
        Assert.Equal("Magpie · 文字", reply.Evidence);
        Assert.Equal("看这里", reply.Text);
        Assert.Equal(scene.Generation, reply.Generation);
        Assert.Null(reply.Box);
    }

    [Fact]
    public async Task ExternalImageContainsOnlyOneLatestFrameAndTheQuestion()
    {
        await using var model = new Model();
        var frames = new List<Frame>();
        var questions = new Questions(model, frame => { frames.Add(frame); return Encode(frame); });
        var reply = await questions.AskExternal("门在哪", Current, "Cloud", true, default);
        Assert.Same(Current.Latest, Assert.Single(frames));
        Assert.Equal("门在哪", model.Query);
        Assert.Equal(new byte[] { 30 }, model.Jpeg);
        Assert.Empty(model.Prompt);
        Assert.Equal(1, model.Calls);
        Assert.Equal("Cloud · 单帧", reply.Evidence);
        Assert.Equal(Current.Generation, reply.Generation);
        Assert.Equal(Box, reply.Box);
    }

    [Theory]
    [InlineData("刚才是什么", true)]
    [InlineData("之前的密码", true)]
    [InlineData("上一幕的塔", false)]
    public async Task ExternalImageHistoryRequestsStayLocal(string query, bool currentFrame)
    {
        await using var model = new Model();
        var scene = currentFrame ? Current : Current with { Latest = null };
        var reply = await new Questions(model, Forbidden).AskExternal(query, scene, "Cloud", true, default);
        Assert.Contains("历史画面", reply.Text);
        Assert.Contains("未发送", reply.Evidence);
        Assert.Null(reply.Box);
        Assert.Equal(0, model.Starts);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public async Task ExternalBlankImageDoesNotSendEvenTheQuestion(byte value)
    {
        await using var model = new Model();
        var scene = Current with { Latest = Solid(800, value) };
        var reply = await new Questions(model, Forbidden).AskExternal("门在哪", scene, "Cloud", true, default);
        Assert.Contains("画面", reply.Text);
        Assert.Contains("未发送", reply.Evidence);
        Assert.Null(reply.Box);
        Assert.Equal(0, model.Starts);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task ExternalBoxMustPassBoundsAndLocalAppearanceValidation()
    {
        await using var model = new Model();
        var questions = new Questions(model, Encode);
        var colorMismatch = await questions.AskExternal("绿色的门在哪", Current, "Cloud", true, default);
        Assert.Null(colorMismatch.Box);
        Assert.Contains("Cloud · 单帧", colorMismatch.Evidence);
        Assert.Contains("位置未通过画面验证", colorMismatch.Evidence);
        model.Answer = () => Task.FromResult(new ModelAnswer("看这里", [.9, .5, .4, .4]));
        var invalid = await questions.AskExternal("门在哪", Current, "Cloud", true, default);
        Assert.Null(invalid.Box);
        Assert.Equal("看这里", invalid.Text);
    }

    [Fact]
    public async Task ExternalCancellationOrInvalidQuestionPreventsTransmission()
    {
        using var stop = new CancellationTokenSource();
        await using var model = new Model();
        var questions = new Questions(model, frame => { stop.Cancel(); return Encode(frame); });
        foreach (var query in new[] { "   ", new string('q', 257) })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                questions.AskExternal(query, Current, "Cloud", true, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            questions.AskExternal("门在哪", Current, "Cloud", true, new CancellationToken(true)));
        Assert.Equal(0, model.Starts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            questions.AskExternal("门在哪", Current, "Cloud", true, stop.Token));
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task CancelingExternalRequestDoesNotWaitForUncooperativeProvider()
    {
        using var stop = new CancellationTokenSource();
        var slow = new TaskCompletionSource<ModelAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var model = new Model { Answer = () => slow.Task };
        var pending = new Questions(model, Encode).AskExternal("门在哪", Current, "Cloud", true, stop.Token);
        Assert.Equal(1, model.Calls);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(3)));
        slow.SetResult(new ModelAnswer("迟到了", null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public async Task BlankImageIsNotEvidenceOrAnExcuseToGuess(byte color)
    {
        await using var model = new Model();
        var frame = Current with { Latest = Solid(600, color) };
        var reply = await new Questions(model, Forbidden).Ask("密码是多少", frame, new Context(), default);
        Assert.Null(reply.Box);
        Assert.Equal("画面不可用", reply.Evidence);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData("给个提示")]
    [InlineData("请不要剧透")]
    [InlineData("只给方向")]
    [InlineData("只给线索")]
    [InlineData("别告诉我答案")]
    public async Task HintOnlyKeepsSolutionOutOfOfflineReplyAndVisualContext(string followUp)
    {
        await using var model = new Model { IsInstalled = false };
        var game = new Context(1);
        var direct = await new Questions(model, Forbidden).Ask("钟楼入口", Current, game, default);
        Assert.Equal(Entry.Answer, direct.Text);
        var offline = await new Questions(model, Forbidden).Ask(followUp, Current, game, default);
        Assert.Equal(Entry.Hint, offline.Text);
        Assert.Null(offline.Box);
        Assert.Equal(0, model.Starts);

        model.IsInstalled = true;
        var questions = new Questions(model, Encode);
        await questions.Ask("钟楼入口，直接说答案", Current, game, default);
        Assert.Contains(Entry.Answer, model.Prompt);
        await questions.Ask(followUp, Current, game, default);
        Assert.Contains(Entry.Hint, model.Prompt);
        Assert.DoesNotContain(Entry.Answer, model.Prompt);
    }

    [Theory]
    [InlineData("上一幕有线索吗")]
    [InlineData("之前的门在哪")]
    [InlineData("刚才看到了什么")]
    public async Task HistoryUsesOnlyPreviousPixelsAndNeverMarksCurrentScene(string query)
    {
        await using var model = new Model();
        var reply = await new Questions(model, Encode).Ask(query, Current, new Context(), default);
        Assert.Equal(new byte[] { 10 }, model.Jpeg);
        var input = model.Input;
        Assert.Equal("recent", input.GetProperty("frame").GetString());
        Assert.Equal(JsonValueKind.Null, input.GetProperty("selected").ValueKind);
        Assert.Null(reply.Box);
        Assert.Equal(Current.Generation, reply.Generation);
    }

    [Fact]
    public async Task MissingHistoryOrModelDoesNotSubstituteGuideOrCurrentPixels()
    {
        await using var model = new Model();
        var questions = new Questions(model, Forbidden);
        var noHistory = await questions.Ask("刚才的门", Current with { Previous = null }, new Context(1), default);
        Assert.DoesNotContain(Entry.Answer, noHistory.Text);
        Assert.Null(noHistory.Box);
        model.IsInstalled = false;
        var noModel = await questions.Ask("刚才的门", Current, new Context(1), default);
        Assert.DoesNotContain(Entry.Answer, noModel.Text);
        Assert.Null(noModel.Box);
        Assert.Equal(0, model.Starts);
    }

    [Fact]
    public async Task MissingEvidenceReturnsNoBoxAndDoesNotEncodeOrStartModel()
    {
        await using var model = new Model();
        var questions = new Questions(model, Forbidden);
        var empty = await questions.Ask("门在哪", new Scene(null, null, null, 7), new Context(), default);
        Assert.Null(empty.Box);
        Assert.Equal(7, empty.Generation);
        Assert.DoesNotContain(Entry.Answer, empty.Text);
        model.IsInstalled = false;
        var weak = await questions.Ask("门在哪", Current, new Context(.51), default);
        Assert.Null(weak.Box);
        Assert.DoesNotContain(Entry.Answer, weak.Text);
        Assert.Equal(0, model.Starts);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task CurrentQuestionSharesOnlyRequestedFrameSelectionAndBoundedFacts()
    {
        await using var model = new Model();
        var game = new Context(.33) { Facts = Enumerable.Range(0, 100).Select(i => $"F{i:000}").ToHashSet() };
        var reply = await new Questions(model, Encode).Ask("  门在哪  ", Current, game, default);
        Assert.Equal("门在哪", model.Query);
        Assert.Equal(new byte[] { 30 }, model.Jpeg);
        var input = model.Input;
        Assert.Equal("current", input.GetProperty("frame").GetString());
        Assert.Equal(JsonValueKind.Null, input.GetProperty("guide").ValueKind);
        Assert.DoesNotContain(Entry.Answer, model.Prompt);
        Assert.Equal(60, input.GetProperty("known").GetArrayLength());
        Assert.DoesNotContain("F099", model.Prompt);
        Assert.Equal(new[] { Box.X, Box.Y, Box.Width, Box.Height },
            input.GetProperty("selected").EnumerateArray().Select(x => x.GetDouble()).ToArray());
        Assert.Equal(Box, reply.Box);
        Assert.Equal(Current.Generation, reply.Generation);
    }

    [Fact]
    public async Task InvalidModelCoordinatesAreDiscardedWithoutLosingText()
    {
        await using var model = new Model();
        var questions = new Questions(model, Encode);
        double[][] boxes = [[], [.25, .25, .25], [double.NaN, .1, .2, .2], [.9, .1, .2, .2], [0, 0, 1, 1]];
        foreach (var box in boxes)
        {
            model.Answer = () => Task.FromResult(new ModelAnswer("只回复文字", box));
            var reply = await questions.Ask("门在哪", Current, new Context(), default);
            Assert.Null(reply.Box);
            Assert.Equal("只回复文字", reply.Text);
        }
    }

    [Fact]
    public async Task RejectsEmptyOrOversizedQuestionsBeforeEncoding()
    {
        await using var model = new Model();
        var questions = new Questions(model, Forbidden);
        foreach (var text in new[] { "   ", new string('q', 257) })
            await Assert.ThrowsAsync<ArgumentException>(() => questions.Ask(text, Current, new Context(), default));
        Assert.Equal(0, model.Starts);
    }

    [Fact]
    public async Task CancellationBeforeOrDuringStartupPreventsImageEncoding()
    {
        using var stop = new CancellationTokenSource();
        await using var model = new Model { OnStart = stop.Cancel };
        var questions = new Questions(model, Forbidden);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            questions.Ask("门在哪", Current, new Context(), new CancellationToken(true)));
        Assert.Equal(0, model.Starts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            questions.Ask("门在哪", Current, new Context(), stop.Token));
        Assert.Equal(1, model.Starts);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task CancellationDiscardsLateResponseEvenIfModelIgnoresToken()
    {
        using var stop = new CancellationTokenSource();
        var result = new TaskCompletionSource<ModelAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var model = new Model { Answer = () => result.Task };
        var pending = new Questions(model, Encode).Ask("门在哪", Current, new Context(), stop.Token);
        Assert.Equal(1, model.Calls);
        stop.Cancel();
        result.SetResult(new ModelAnswer("迟到的答案", [.25, .25, .25, .25]));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task ModelReplyFromPreviousSceneCannotSetCurrentMark()
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(1)));
        var request = session.BeginQuestion();
        var result = new TaskCompletionSource<ModelAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var model = new Model { Answer = () => result.Task };
        var pending = new Questions(model, Encode).Ask("门在哪", request, new Context(), default);
        Assert.True(session.Push(Solid(66, 224)));
        result.SetResult(new ModelAnswer("旧场景的入口", [.25, .25, .25, .25]));
        var reply = await pending;
        Assert.Equal(request.Generation, reply.Generation);
        Assert.NotEqual(session.Snapshot().Generation, reply.Generation);
        Assert.False(session.Ground(request, reply.Box!.Value));
        Assert.Null(session.Snapshot().Target);
    }

    [Fact]
    public async Task TurnIsScopedToOneRequestAndAddsNoScreenshot()
    {
        var turn = new TurnContext(new GameState("SolarSystem", Oxygen: 56), "要提示吗？", "玩家喜欢先观察");
        await using var model = new Model();
        var questions = new Questions(model, Forbidden);
        var reply = await questions.AskExternal("好啊", Current, "Cloud", false, default, turn);
        Assert.Empty(model.Jpeg);
        Assert.Contains("SolarSystem", model.Prompt);
        Assert.Contains("先观察", model.Prompt);
        Assert.Contains("要提示吗", model.Prompt);
        Assert.Contains("游戏状态 · 记忆", reply.Evidence);
        await questions.AskExternal("再次提问", Current, "Cloud", false, default);
        Assert.Empty(model.Prompt);
    }

    [Fact]
    public async Task HistoricalImageMustNotGetCurrentTelemetryOrOpening()
    {
        var turn = new TurnContext(new GameState("SolarSystem"), "要提示吗？", "玩家喜欢先观察");
        await using var model = new Model();
        var questions = new Questions(model, Encode);
        await questions.Ask("上一幕的船在哪", Current, new Context(), default, turn);
        Assert.DoesNotContain("SolarSystem", model.Prompt);
        Assert.DoesNotContain("要提示吗", model.Prompt);
        Assert.Contains("先观察", model.Prompt);
    }

    private sealed class Context(double score = 0) : IGameContext
    {
        public string Name => "本地测试";
        public IReadOnlySet<string>? Facts { get; init; }
        public IReadOnlyList<GuideHit> Find(string question) => score == 0 ? [] : [new(Entry, score)];
    }

    private sealed class Model : IVisionModel
    {
        public bool IsInstalled { get; set; } = true;
        public int Starts { get; private set; }
        public int Calls { get; private set; }
        public string Query { get; private set; } = "";
        public string Prompt { get; private set; } = "";
        public byte[] Jpeg { get; private set; } = [];
        public JsonElement Input => JsonSerializer.Deserialize<JsonElement>(Prompt[Prompt.IndexOf('{')..]);
        public Action? OnStart { get; init; }
        public Func<Task<ModelAnswer>> Answer { get; set; } = () =>
            Task.FromResult(new ModelAnswer("看这里", [.25, .25, .25, .25]));

        public Task InstallAsync(IProgress<string> progress, CancellationToken ct) =>
            throw new InvalidOperationException("No model installation allowed in tests.");

        public Task StartAsync(CancellationToken ct)
        {
            Starts++;
            OnStart?.Invoke();
            return Task.CompletedTask;
        }

        public Task<ModelAnswer> AskAsync(string question, string context, byte[] jpeg, CancellationToken ct)
        {
            Calls++;
            (Query, Prompt, Jpeg) = (question, context, jpeg);
            return Answer();
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
