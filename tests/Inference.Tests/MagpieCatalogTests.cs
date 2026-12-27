using System.Net;
using System.Text;
using GameAgent.Inference;

namespace Inference.Tests;

public sealed class MagpieCatalogTests
{
    private const string Default = "http://127.0.0.1:3425/v1";
    private const string Secret = "magpie-fake-secret";

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> run) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(run(request));
        }
    }

    [Fact]
    public void DetectionOnlyAcceptsNumericLocalConfigWithARealPort()
    {
        var temp = Directory.CreateTempSubdirectory("magpie-tests-");
        try
        {
            Assert.Equal(Default, MagpieCatalog.DetectEndpoint(temp.FullName));
            string root = temp.CreateSubdirectory(".config/magpie").FullName;
            string file = Path.Combine(root, "gateway.json");
            var valid = """{"addr":"127.0.0.1:18888","secret":"do-not-read","url":"https://example.invalid"}""";
            File.WriteAllText(file, valid, Encoding.UTF8);
            Assert.Equal("http://127.0.0.1:18888/v1", MagpieCatalog.DetectEndpoint(temp.FullName));
            Assert.Equal(valid, File.ReadAllText(file));
            string[] rejected =
            [
                """{"addr":"127.0.0.1:0"}""", """{"addr":"127.0.0.1:65536"}""",
                """{"addr":"127.0.0.1:2@other.invalid"}""", """{"addr":"0.0.0.0:8080"}""",
                """{"addr":"localhost:8080"}""", """{"addr":"example.invalid:8090"}""",
                """{"addr":"127.0.0.1:5","addr":"127.0.0.1:6"}""", """{"addr":1}""", "null", "{",
                valid + new string(' ', 65536)
            ];
            foreach (var body in rejected)
            {
                File.WriteAllText(file, body);
                Assert.Equal(Default, MagpieCatalog.DetectEndpoint(temp.FullName));
            }
        }
        finally { temp.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("http://127.0.0.1:18888/v1", "", "http://127.0.0.1:18888/v1/models")]
    [InlineData("http://[::1]:8888/v1/", Secret, "http://[::1]:8888/v1/models")]
    public async Task ListsCompleteIdsInOrderAndOnlyReportsInputCapabilities(string root, string key, string url)
    {
        var handler = new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(url, request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Equal(key.Length == 0 ? null : "Bearer " + key, request.Headers.Authorization?.ToString());
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"data":[
                      {"id":"workbuddy/vendor/my-model","modalities":{"input":["text","image"],"output":["text"]}},
                      {"id":"codex/gpt-test","native_endpoints":["/v1/responses"],"other":"do-not-store"},
                      {"id":"workbuddy/text","modalities":{"input":["text"],"output":["image"]}},
                      {"id":"third/unchecked","modalities":{"input":[]}},
                      {"id":"third/malformed","modalities":{"input":true}},
                      {"id":"","secret":"do-not-store"},null,{"bad":"data"},{"id":"bad\nline"}
                    ]}
                    """)
            };
        });
        var catalog = await MagpieCatalog.ListAsync(root, key, default, handler);
        Assert.Equal(new MagpieModel[]
        {
            new("workbuddy/vendor/my-model", true), new("codex/gpt-test", null, true), new("workbuddy/text", false),
            new("third/unchecked", null), new("third/malformed", null)
        }, catalog);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task UsesTheAdvertisedProtocolBeforeTheProviderDefault()
    {
        var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("""
          {"data":[{"id":"codex/other","native_endpoints":["/v1/chat/completions"]},
                   {"id":"other/model","native_endpoints":["/unknown","/v1/responses"]},
                   {"id":"codex/default"},{"id":"workbuddy/auto"}]}
          """) });
        var rows = await MagpieCatalog.ListAsync(Default, "", default, handler);
        Assert.Equal(new[] { false, true, true, false }, rows.Select(r => r.PreferResponses));
    }

    [Theory]
    [InlineData("http://localhost:3425/v1")]
    [InlineData("https://gateway.invalid/v1")]
    [InlineData("http://127.0.0.1:3425/v1?key=x")]
    [InlineData("http://127.0.0.1:3425/v1/responses")]
    [InlineData("http://127.0.0.1:3425/check/../v1")]
    [InlineData("http://127.0.0.1:3425")]
    [InlineData("http://127.0.0.1:65536/v1")]
    [InlineData("http://127.0.0.1@remote.invalid/v1")]
    public async Task RejectsForeignAddressesAndPathsBeforeAnyRequest(string address)
    {
        var handler = new Handler(_ => throw new Exception("Unexpected request"));
        await Assert.ThrowsAsync<ArgumentException>(() => MagpieCatalog.ListAsync(address, Secret, default, handler));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(307)]
    [InlineData(403)]
    [InlineData(500)]
    [InlineData(200)]
    public async Task ErrorsDoNotExposeProviderData(int status)
    {
        var handler = new Handler(_ => new((HttpStatusCode)status)
        {
            Content = new StringContent(Secret), ReasonPhrase = Secret
        });
        var err = await Record.ExceptionAsync(() => MagpieCatalog.ListAsync(Default, Secret, default, handler));
        Assert.True(err is IOException or InvalidDataException);
        Assert.DoesNotContain(Secret, err.ToString());
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RejectsLargeResponsesAndHonorsCancellation()
    {
        var handler = new Handler(_ => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[4 * 1024 * 1024 + 1])
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MagpieCatalog.ListAsync(Default, Secret, new CancellationToken(true), handler));
        Assert.Equal(0, handler.Calls);
        await Assert.ThrowsAsync<IOException>(() => MagpieCatalog.ListAsync(Default, Secret, default, handler));
        Assert.Equal(1, handler.Calls);
    }
}
