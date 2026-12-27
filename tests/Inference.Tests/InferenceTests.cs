using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using GameAgent.Inference;

namespace Inference.Tests;

public sealed class InferenceTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ga-tests-").FullName;

    [Fact]
    public async Task FreshDirectoryDoesNotStartAnyDeviceOrDownload()
    {
        await using var ai = new LocalEngine(root);
        using var voice = new LocalSpeech(root);
        Assert.False(ai.IsInstalled);
        Assert.False(voice.IsInstalled);
        Assert.Null(ai.ServerId);
        Assert.Equal("", voice.End());
        voice.Cancel();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ai.StartAsync(default));
        Assert.Null(ai.ServerId);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void TranslateRelativeCornersToRectangle()
    {
        var answer = VisionPrompt.Parse("""{"text":"右上角","bbox_2d":[625,250,875,500]}""");
        Assert.Equal("右上角", answer.Text);
        Assert.Equal(new[] { .625, .25, .25, .25 }, answer.Box);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[1,2,3]")]
    [InlineData("[0,0,1000,1000]")]
    [InlineData("[100,200,80,250]")]
    [InlineData("[100,200,300,1001]")]
    [InlineData("[-1,2,60,100]")]
    [InlineData("[10,20,30,20]")]
    [InlineData("[10,20,30,\"100\"]")]
    [InlineData("[0,0,0.3,0.4]")]
    public void InvalidLocationStillPreservesAnswer(string value)
    {
        var answer = VisionPrompt.Parse($"{{\"text\":\"提示\",\"bbox_2d\":{value}}}");
        Assert.Equal("提示", answer.Text);
        Assert.Null(answer.Box);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"text\":\"\",\"bbox_2d\":null}")]
    [InlineData("{\"text\":true}")]
    public void NoBrokenJsonPassedToUi(string value) =>
        Assert.Throws<InvalidDataException>(() => VisionPrompt.Parse(value));

    private static readonly byte[] Bytes = Encoding.ASCII.GetBytes("offline-model");
    private static readonly Package Package = new("sample", Bytes.Length,
        Convert.ToHexStringLower(SHA256.HashData(Bytes)), "https://example.invalid/sample");

    [Fact]
    public async Task LocalOnlyNeverFetchesEvenIfPackageIsIncomplete()
    {
        using var client = new HttpClient(new RejectNetwork());
        var progress = new Progress<string>();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Downloads.FetchAsync(Package, root, progress, default, client, false));
        var file = Path.Combine(root, Package.Name);
        await File.WriteAllBytesAsync(file + ".part", Bytes);
        await Downloads.FetchAsync(Package, root, progress, default, client, false);
        Assert.Equal(Bytes, await File.ReadAllBytesAsync(file));
        await Downloads.FetchAsync(Package, root, progress, default, client, false);
    }

    private sealed class RejectNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct) =>
            throw new InvalidOperationException("Network disabled for this test.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PartialDownloadHandlesBothResumeAndRestart(bool supportsRange)
    {
        var part = Path.Combine(root, "sample.part");
        await File.WriteAllBytesAsync(part, Bytes[..4]);
        int times = 0;
        using var mock = new HttpClient(new Responses(request =>
        {
            times++;
            Assert.Equal("bytes=4-", request.Headers.Range?.ToString());
            var response = new HttpResponseMessage(supportsRange ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(supportsRange ? Bytes[4..] : Bytes)
            };
            if (supportsRange) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(4, Bytes.Length - 1, Bytes.Length);
            return response;
        }));
        await Downloads.FetchAsync(Package, root, new Progress<string>(), default, mock);
        Assert.True(await Package.MatchesAsync(Path.Combine(root, "sample"), default));
        Assert.False(File.Exists(part));
        await Downloads.FetchAsync(Package, root, new Progress<string>(), default, mock);
        Assert.Equal(1, times);
    }

    [Fact]
    public async Task RejectCorruptionWithCorrectLength()
    {
        using var mock = new HttpClient(new Responses(_ => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[Bytes.Length])
        }));
        await Assert.ThrowsAsync<IOException>(() => Downloads.FetchAsync(Package, root, new Progress<string>(), default, mock));
        Assert.False(Package.Present(root));
    }

    [Fact]
    public async Task CancellationKeepsPartialBytes()
    {
        var path = Path.Combine(root, "sample.part");
        await File.WriteAllBytesAsync(path, Bytes[..3]);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Downloads.FetchAsync(Package, root, new Progress<string>(), stopped.Token));
        Assert.Equal(Bytes[..3], await File.ReadAllBytesAsync(path));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class Responses(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(respond(request));
    }
}
