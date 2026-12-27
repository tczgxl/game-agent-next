using System.Text.Json;
using GameAgent.Inference;

namespace Inference.Tests;

public sealed class RoutingTests
{
    private sealed class InstalledModelFactAttribute : FactAttribute
    {
        public InstalledModelFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GA_TEST_MODELS")))
                Skip = "Set GA_TEST_MODELS to an already installed model folder.";
        }
    }

    [InstalledModelFact]
    public async Task InstalledModelAnswersWithoutAnImage()
    {
        await using var engine = new LocalEngine(Environment.GetEnvironmentVariable("GA_TEST_MODELS")!) { AllowDownloads = false };
        Assert.True(engine.IsInstalled);
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var answer = await engine.AskAsync("我的下一个目标是什么？只需回答地名。", "本局记录的下一个目标是到达南门。", [], ct.Token);
        Assert.Null(answer.Box);
        Assert.Contains("南门", answer.Text);
    }

    [Fact]
    public void SessionModelIdsAvoidCredentialsAndReservedRoutes()
    {
        Assert.True(RoutingPolicy.ValidSessionModel("foo/Qwen-3.6:latest", "test-secret"));
        Assert.False(RoutingPolicy.ValidSessionModel("test-secret", "test-secret"));
        Assert.False(RoutingPolicy.ValidSessionModel("sk-abc123", ""));
        Assert.False(RoutingPolicy.ValidSessionModel("local", ""));
        Assert.False(RoutingPolicy.ValidSessionModel("windows", ""));
        Assert.False(RoutingPolicy.ValidSessionModel("foo\nbar", ""));
        Assert.False(RoutingPolicy.ValidSessionModel("", ""));
    }

    [Fact]
    public void RegularAndSpeechQuestionsCanResolveToDifferentModels()
    {
        var p = new RoutingPolicy();
        Assert.Equal("base", p.Resolve(false, false, false, null, "", "base", false));
        Assert.Equal("local", p.Resolve(false, false, false, null, "", null, false));
        p.Models[ModelChannel.Dialog] = "dialog";
        Assert.Equal("dialog", p.Resolve(false, false, false, null, "", "base", false));
        p.Models[ModelChannel.Text] = "typed";
        p.Models[ModelChannel.Speech] = "transcribed";
        Assert.Equal("typed", p.Resolve(false, false, false, null, "", "base", false));
        Assert.Equal("transcribed", p.Resolve(true, false, false, null, "", "base", false));
        Assert.Equal("pinned", p.Resolve(true, false, false, null, "pinned", "base", false));
    }

    [Fact]
    public void VisualIntentWinsOnlyWithAnEnabledFrame()
    {
        var p = new RoutingPolicy();
        p.Models[ModelChannel.State] = "state";
        p.Models[ModelChannel.Box] = "box";
        p.Models[ModelChannel.Label] = "label";
        p.Models[ModelChannel.Image] = "vision";
        Assert.Equal("box", p.Resolve(false, true, true, ModelChannel.Box, "", "base", false));
        Assert.Equal("label", p.Resolve(false, true, true, ModelChannel.Label, "", "base", false));
        Assert.Equal("vision", p.Resolve(false, true, true, null, "", "base", false));
        Assert.Equal("state", p.Resolve(false, false, true, ModelChannel.Label, "", "base", false));
        p.Disabled.Add(ModelChannel.Label);
        Assert.Equal("vision", p.Resolve(false, true, true, ModelChannel.Label, "", "base", false));
        p.Disabled.Add(ModelChannel.Image);
        Assert.Equal("state", p.Resolve(false, true, true, ModelChannel.Box, "", "base", false));
        p.Disabled.Add(ModelChannel.State);
        Assert.Equal("base", p.Resolve(false, true, true, ModelChannel.Box, "", "base", false));
    }

    [Theory]
    [InlineData(ModelChannel.Text)]
    [InlineData(ModelChannel.Image)]
    [InlineData(ModelChannel.Box)]
    [InlineData(ModelChannel.State)]
    [InlineData(ModelChannel.Dialog)]
    public void LocalOnlyCannotBeOverridden(ModelChannel pinned)
    {
        var p = new RoutingPolicy();
        p.Models[pinned] = RoutingPolicy.Local;
        Assert.Equal("local", p.Resolve(false, true, true, ModelChannel.Box, "pinned", "base", false));
    }

    [Fact]
    public void FullDisplayAndLocalGameBlockExternalInference()
    {
        var p = new RoutingPolicy();
        p.Models[ModelChannel.Image] = "provider";
        Assert.Equal("local", p.Resolve(false, true, true, ModelChannel.Label, "pinned", "base", true));
        Assert.Equal("local", p.Resolve(true, true, true, ModelChannel.Box, "local", "base", false));
    }

    [Fact]
    public void UnavailableExternalModelsAndDisabledChannelsFailClosed()
    {
        var p = new RoutingPolicy();
        Assert.Throws<InvalidOperationException>(() => p.Resolve(false, false, false, null, "pinned", null, false));
        p.Models[ModelChannel.State] = "state";
        Assert.Throws<InvalidOperationException>(() => p.Resolve(false, false, true, null, "", null, false));
        p.Disabled.Add(ModelChannel.Text);
        Assert.Throws<InvalidOperationException>(() => p.Resolve(false, false, false, null, "", "base", false));
        Assert.Equal("base", p.Resolve(true, false, false, null, "", "base", false));
    }

    [Fact]
    public void ReloadPreservesOnlyLocalChoices()
    {
        var p = new RoutingPolicy();
        p.Disabled.Add(ModelChannel.Image);
        p.Models[ModelChannel.Text] = RoutingPolicy.Local;
        p.Models[ModelChannel.Label] = "external/name";
        p.Models[ModelChannel.Voice] = RoutingPolicy.SystemVoice;
        var body = JsonSerializer.Serialize(p.LocalPreferences());
        Assert.DoesNotContain("external", body);
        var reload = JsonSerializer.Deserialize<RoutingPolicy>(body)!.LocalPreferences();
        Assert.False(reload.Enabled(ModelChannel.Image));
        Assert.Equal("local", reload.Choice(ModelChannel.Text));
        Assert.Equal("windows", reload.Choice(ModelChannel.Voice));
        Assert.Equal("", reload.Choice(ModelChannel.Label));
    }

    [Fact]
    public void LocalTextRequestContainsNoImageAndKeepsContext()
    {
        var data = JsonSerializer.SerializeToElement(VisionPrompt.Request("local", "怎么走", "只给提示", []));
        var content = data.GetProperty("messages")[1].GetProperty("content").GetString();
        Assert.Contains("只给提示", content);
        Assert.Contains("怎么走", content);
        Assert.DoesNotContain("image_url", data.GetRawText());
        Assert.DoesNotContain("base64", data.GetRawText());
    }

    private sealed class PromptRecorder : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Payloads.Add(await request.Content!.ReadAsStringAsync(ct));
            return new(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"OK"}}]}""")
            };
        }
    }

    [Fact]
    public async Task AugmentedApiPromptCanExceedTypedQuestionLimitWithoutAddingAnImage()
    {
        var recorder = new PromptRecorder();
        await using var api = new ApiModel("https://test.invalid", "model", "", false, recorder);
        string prompt = new('问', 4096);
        string context = new('记', 8192);
        var answer = await api.AskAsync(prompt, context, [], default);
        Assert.Equal("OK", answer.Text);
        await Assert.ThrowsAsync<ArgumentException>(() => api.AskAsync(prompt + "?", context, [], default));
        await Assert.ThrowsAsync<ArgumentException>(() => api.AskAsync(prompt, context + "!", [], default));
        var body = Assert.Single(recorder.Payloads);
        using var wire = JsonDocument.Parse(body);
        var sent = wire.RootElement.GetProperty("messages")[1].GetProperty("content").GetString();
        Assert.Contains(prompt, sent);
        Assert.Contains(context, sent);
        Assert.DoesNotContain("image_url", body);
    }
}
