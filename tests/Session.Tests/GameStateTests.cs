using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GameAgent.Session.Tests;

public class GameStateTests
{
    private const string Json = """{"pid":315,"process":"OuterWilds","scene":"SolarSystem","version":1,"timestampMs":50982,"mode":"ship","location":"TimberHearth","oxygen":23.5,"fuel":82,"health":99,"paused":false,"loopSeconds":104,"unused":"private"}""";
    private static StateSample? Parse(string json) => GameStateApi.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void MatchRequiresSameProcessAndFreshFrame()
    {
        var sample = Assert.IsType<StateSample>(Parse(Json));
        Assert.True(sample.Matches(315, "OUTERWILDS", 51000, 51025));
        Assert.False(sample.Matches(316, "OuterWilds", 51000, 51025));
        Assert.False(sample.Matches(315, "Another", 51000, 51025));
        Assert.False(sample.Matches(315, "OuterWilds", 50000, 51025));
        Assert.False(sample.Matches(315, "OuterWilds", 51000, 53000));
        Assert.False(sample.Matches(315, "OuterWilds", 51000, 50000));
        Assert.Equal(24, sample.Data.Oxygen);
        var prompt = new TurnContext(sample.Data, "你想自己试试吗？", "只给方向").Prompt();
        Assert.Contains("TimberHearth", prompt);
        Assert.Contains("24%", prompt);
        Assert.Contains("只给方向", prompt);
        Assert.Contains("自己试试", prompt);
        Assert.DoesNotContain("315", prompt);
        Assert.DoesNotContain("private", prompt);
        Assert.DoesNotContain("OuterWilds", prompt);
    }

    [Theory]
    [InlineData("23.5","101")]
    [InlineData("23.5","-1")]
    [InlineData("23.5","1e999")]
    [InlineData("ship","bad\\ncommand")]
    [InlineData("ship","<script>")]
    [InlineData("315","315,\"pid\":1")]
    [InlineData("315","0")]
    [InlineData("315","[]")]
    [InlineData("SolarSystem"," ")]
    [InlineData("false","1")]
    [InlineData("version","schema")]
    public void RejectMalformedOutput(string source, string value)
        => Assert.Null(Parse(Json.Replace(source, value)));

    [Fact]
    public void BoundedInputAndLocalPorts()
    {
        Assert.Null(GameStateApi.Parse(new byte[8193]));
        Assert.Null(Parse("{}"));
        Assert.Null(Parse("null"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameStateApi(80));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameStateApi(99999));
        Assert.Empty(new TurnContext(null,null).Prompt());
    }

    [Theory]
    [InlineData(200, "application/json",true)]
    [InlineData(200, "text/html",false)]
    [InlineData(302, "application/json",false)]
    public async Task ReadOnlyLoopback(int status,string mime,bool accepts)
    {
        using var server = new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var state = new GameStateApi(((IPEndPoint)server.LocalEndpoint).Port);
        var response = state.ReadAsync(cancellation.Token);
        using var socket = await server.AcceptTcpClientAsync(cancellation.Token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        Assert.Equal("GET /v1/state HTTP/1.1", await reader.ReadLineAsync(cancellation.Token));
        var headers = new List<string>();
        while (await reader.ReadLineAsync(cancellation.Token) is { Length: >0 } header) headers.Add(header);
        Assert.Contains("X-Xunji-Client: 1",headers);
        Assert.DoesNotContain(headers,h => h.Contains("OuterWilds") || h.Contains("Authorization"));
        var reply = $"HTTP/1.1 {status} Response\r\nContent-Type: {mime}\r\nContent-Length: {Json.Length}\r\nLocation: /unexpected\r\nConnection: close\r\n\r\n{Json}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply),cancellation.Token);
        Assert.Equal(accepts,await response != null);
        Assert.False(server.Pending());
    }

    [Fact]
    public void ForegroundOnlyAndNoRepeatedIdleNags()
    {
        var schedule = new ConversationCues();
        Assert.Null(schedule.Observe(1,false,null,45));
        schedule.Suspend();
        Assert.Null(schedule.Observe(90000,false,null,45));
        Assert.Null(schedule.Observe(98000,false,null,45));
        Assert.Equal(ConversationCue.Arrival,schedule.Observe(102000,false,null,45));
        Assert.Null(schedule.Observe(110000,true,null,45));
        Assert.Null(schedule.Observe(111000,true,null,45));
        Assert.Equal(ConversationCue.NewView,schedule.Observe(148000,true,null,45));
        Assert.Null(schedule.Observe(152000,false,null,45));
        Assert.Equal(ConversationCue.Pause,schedule.Observe(272000,false,null,45));
        Assert.Null(schedule.Observe(278000,false,null,45));
        Assert.Null(schedule.Observe(578000,false,null,45));
        schedule.Quiet(580000,120,true);
        Assert.Null(schedule.Observe(580001,false,null,120));
        Assert.Null(schedule.Observe(699999,true,null,120));
        Assert.Equal(ConversationCue.Pause,schedule.Observe(700001,false,null,120));
    }

    [Fact]
    public void PauseAndRecoveryBeforeWarningAgain()
    {
        var schedule = new ConversationCues();
        var low = new GameState("SolarSystem",Oxygen: 12);
        Assert.Null(schedule.Observe(100,false,low,45));
        Assert.Null(schedule.Observe(5000,false,low with { Paused = true },45));
        Assert.Null(schedule.Observe(5100,false,low,45));
        Assert.Equal(ConversationCue.Oxygen,schedule.Observe(9000,false,low,45));
        Assert.Null(schedule.Observe(9500,false,low,45));
        Assert.Null(schedule.Observe(57000,false,low,45));
        Assert.Null(schedule.Observe(65000,false,low with { Oxygen = 85 },45));
        Assert.Equal(ConversationCue.Oxygen,schedule.Observe(70000,false,low,45));
    }
}
