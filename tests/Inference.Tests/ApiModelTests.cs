using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GameAgent.Inference;

namespace Inference.Tests;

public sealed class ApiModelTests
{
    private const string Endpoint = "https://gateway.invalid";
    private const string Model = "vendor/model-v1";
    private const string Secret = "test-only-credential";
    private const string ChatOk = """{"choices":[{"message":{"content":"OK"}}]}""";
    private const string Structured = """{"text":"看右边。","bbox_2d":[625,250,875,500]}""";
    private static readonly byte[] Image = [0xff, 0xd8, 0xff, 0xd9];

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> run)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return run(request, token);
        }
    }

    private static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("https://example.invalid", false, "https://example.invalid/v1/chat/completions")]
    [InlineData("https://example.invalid/v1/", true, "https://example.invalid/v1/responses")]
    [InlineData("https://example.invalid/service", false, "https://example.invalid/service/chat/completions")]
    [InlineData("https://example.invalid/service/v1/responses", true, "https://example.invalid/service/v1/responses")]
    [InlineData("http://localhost:8080", true, "http://127.0.0.1:8080/v1/responses")]
    [InlineData("http://127.0.0.1:8090/chat/completions/", false, "http://127.0.0.1:8090/chat/completions")]
    [InlineData("http://[::1]:9090/", false, "http://[::1]:9090/v1/chat/completions")]
    public async Task ResolvesBoundEndpointWithoutNetwork(string address, bool responses, string expected)
    {
        var handler = new Handler((_, _) => throw new Exception("Unexpected outbound call."));
        await using var client = new ApiModel(address, Model, "", responses, handler);
        Assert.Equal(expected, client.Endpoint.AbsoluteUri);
        await client.StartAsync(default);
        await client.InstallAsync(new Progress<string>(), default);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("http://example.invalid")]
    [InlineData("http://localhost.example.invalid:80")]
    [InlineData("http://192.168.1.3")]
    [InlineData("http://[2001:db8::1]")]
    [InlineData("http://0.0.0.0")]
    [InlineData("http://127.0.0.1@evil.invalid")]
    [InlineData("https://user:key@example.invalid")]
    [InlineData("https://example.invalid/endpoint?key=test-only-credential")]
    [InlineData("https://example.invalid/#test-only-credential")]
    [InlineData("https://example.invalid/v1/responses")]
    [InlineData("file:///C:/Windows")]
    [InlineData("https://example.invalid\r\nLocation: elsewhere")]
    [InlineData("/v1/chat/completions")]
    public void RejectsAmbiguousOrUnsafeAddress(string address)
    {
        var error = Assert.Throws<ArgumentException>(() => new ApiModel(address, Model, Secret));
        Assert.DoesNotContain(Secret, error.ToString());
    }

    [Fact]
    public void RejectsMalformedConfigurationBeforeAnyRequest()
    {
        Assert.Throws<ArgumentException>(() => new ApiModel(Endpoint, " ", ""));
        Assert.Throws<ArgumentException>(() => new ApiModel(Endpoint, Model, "key\r\nX: bad"));
        Assert.Throws<ArgumentException>(() => new ApiModel(Endpoint + "/v1/chat/completions", Model, "", true));
        Assert.Throws<ArgumentException>(() => new ApiModel(Endpoint + "/" + Secret, Model, Secret));
        Assert.Throws<ArgumentException>(() => new ApiModel(Endpoint, Secret, Secret));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothProtocolsCarryOnlyTheProvidedImageAndQuestion(bool responses)
    {
        var handler = new Handler(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(Endpoint + (responses ? "/v1/responses" : "/v1/chat/completions"), request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer " + Secret, request.Headers.Authorization?.ToString());
            string body = await request.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Secret, body);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Assert.Equal(Model, root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.False(root.GetProperty("stream").GetBoolean());
            Assert.False(root.TryGetProperty("tools", out _));
            var message = responses ? root.GetProperty("input")[0] : root.GetProperty("messages")[1];
            Assert.Equal("user", message.GetProperty("role").GetString());
            var parts = message.GetProperty("content");
            Assert.Equal(2, parts.GetArrayLength());
            Assert.Equal(responses ? "input_text" : "text", parts[0].GetProperty("type").GetString());
            var text = parts[0].GetProperty("text").GetString();
            Assert.Contains("只给提示", text);
            Assert.Contains("测试参考", text);
            Assert.Equal(responses ? "input_image" : "image_url", parts[1].GetProperty("type").GetString());
            var url = parts[1].GetProperty("image_url");
            Assert.Equal("data:image/jpeg;base64," + Convert.ToBase64String(Image),
                responses ? url.GetString() : url.GetProperty("url").GetString());
            return Reply(responses
                ? """{"status":"completed","output":[{"type":"reasoning"},{"type":"message","role":"assistant","content":[{"type":"output_text","text":"{\"text\":\"看右边。\",\"bbox_2d\":[625,250,875,500]}"}]}]}"""
                : JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = "```json\n" + Structured + "\n```" } } } }));
        });
        await using var client = new ApiModel(Endpoint, Model, Secret, responses, handler);
        var answer = await client.AskAsync("只给提示", "测试参考", Image, default);
        Assert.Equal("看右边。", answer.Text);
        Assert.Equal(new[] { .625, .25, .25, .25 }, answer.Box);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProbeSendsFixedTextAndTextQuestionsNeverCarryMarkers(bool responses)
    {
        List<string> texts = [];
        var handler = new Handler(async (request, ct) =>
        {
            Assert.Null(request.Headers.Authorization);
            var body = await request.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain("image_url", body);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            texts.Add(responses
                ? root.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!
                : root.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!);
            return Reply(responses
                ? JsonSerializer.Serialize(new { output_text = Structured })
                : JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Structured } } } }));
        });
        await using var client = new ApiModel("http://127.0.0.1:18000", Model, "", responses, handler);
        var answer = await client.AskAsync("问题", "", [], default);
        await client.CheckAsync(default);
        Assert.Equal(new[] { "问题", "请只回复 OK。" }, texts);
        Assert.Equal("看右边。", answer.Text);
        Assert.Null(answer.Box);
    }

    [Fact]
    public async Task AcceptsPlainTextWithoutTryingToExtractCoordinates()
    {
        var handler = new Handler((_, _) => Task.FromResult(Reply(ChatOk)));
        await using var client = new ApiModel(Endpoint, Model, Secret, false, handler);
        Assert.Equal(new ModelAnswer("OK", null), await client.AskAsync("问题", "", Image, default));
    }

    [Theory]
    [InlineData(401, false, "test-only-credential")]
    [InlineData(429, false, "test-only-credential")]
    [InlineData(500, true, "test-only-credential")]
    [InlineData(200, true, """{"status":"incomplete","output_text":"test-only-credential"}""")]
    [InlineData(200, true, """{"output_text":"test-only-credential"}""")]
    [InlineData(200, false, """{"choices":[{"message":{"content":"test-only-credential"}}]}""")]
    [InlineData(200, false, """{"choices":[]}""")]
    [InlineData(200, true, """{"error":{"message":"test-only-credential"}}""")]
    [InlineData(200, false, "test-only-credential malformed")]
    public async Task FailuresAreSanitizedAndNeverRetried(int status, bool responses, string body)
    {
        var handler = new Handler((_, _) => Task.FromResult(Reply(body, (HttpStatusCode)status)));
        await using var client = new ApiModel(Endpoint, Model, Secret, responses, handler);
        var error = await Record.ExceptionAsync(() => client.CheckAsync(default));
        Assert.True(error is IOException or InvalidDataException);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.Null(error.InnerException);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task BoundsRequestAndResponseSizes()
    {
        var handler = new Handler((_, _) => Task.FromResult(Reply(new string('x', 512 * 1024 + 1))));
        await using var client = new ApiModel(Endpoint, Model, Secret, false, handler);
        await Assert.ThrowsAsync<ArgumentException>(() => client.AskAsync("问题", "", new byte[8 * 1024 * 1024 + 1], default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.AskAsync("问题", new string('x', 8193), [], default));
        Assert.Equal(0, handler.Calls);
        await Assert.ThrowsAsync<IOException>(() => client.CheckAsync(default));
        Assert.Equal(1, handler.Calls);
        await using var failing = new ApiModel(Endpoint, Model, Secret, false,
            new Handler((_, _) => throw new IOException(Secret)));
        var error = await Assert.ThrowsAsync<IOException>(() => failing.CheckAsync(default));
        Assert.DoesNotContain(Secret, error.ToString());
    }

    [Fact]
    public async Task DistinguishesTimeoutFromUserCancellation()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(async (_, token) =>
        {
            if (started.TrySetResult()) await Task.Delay(Timeout.Infinite, token);
            throw new TaskCanceledException(Secret);
        });
        await using var client = new ApiModel(Endpoint, Model, Secret, true, handler);
        using var user = new CancellationTokenSource();
        var pending = client.CheckAsync(user.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        user.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var error = await Assert.ThrowsAsync<TimeoutException>(() => client.CheckAsync(default));
        Assert.DoesNotContain(Secret, error.ToString());
    }

    [Fact]
    public async Task RealLocalGatewayCannotRedirectTheRequest()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var root = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        await using var client = new ApiModel(root, Model, Secret);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reply = client.CheckAsync(timeout.Token);
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        Assert.Equal("POST /v1/chat/completions HTTP/1.1", await reader.ReadLineAsync(timeout.Token));
        int length = 0;
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line)
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                length = int.Parse(line.Split(':')[1]);
        Assert.InRange(length, 1, 4096);
        Assert.Equal(length, await reader.ReadBlockAsync(new char[length], timeout.Token));
        string redirect = $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {root}/other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(redirect), timeout.Token);
        var error = await Assert.ThrowsAsync<IOException>(() => reply);
        Assert.Contains("重定向", error.Message);
        Assert.False(listener.Pending());
    }
}
