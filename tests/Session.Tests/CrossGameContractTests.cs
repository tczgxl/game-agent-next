using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GameAgent.Session.Tests;

// Synthetic inputs only. Each test owns a fresh loopback port. No game or player data is consulted.
public sealed class CrossGameContractTests
{
    private const long Stamp = 1_800_000_000_000;
    private const uint LobbyPid = 41001;
    private const uint MatchPid = 41002;
    private const string Lobby = "LeagueClientUx";
    private const string Match = "League of Legends";

    private static async Task<StateSample?> ReadSynthetic(object payload)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var api = new GameStateApi(((IPEndPoint)server.LocalEndpoint).Port);
        var token = timeout.Token;
        var body = JsonSerializer.SerializeToUtf8Bytes(payload);
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        var pending = api.ReadAsync(token);
        using var socket = await server.AcceptTcpClientAsync(token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        Assert.Equal("GET /v1/state HTTP/1.1", await reader.ReadLineAsync(token));
        var headers = new List<string>();
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header) headers.Add(header);
        Assert.Contains("X-Xunji-Client: 1", headers);
        Assert.DoesNotContain(headers, h => h.Contains("Authorization", StringComparison.OrdinalIgnoreCase)
            || h.Contains(Lobby) || h.Contains(Match) || h.Contains("OuterWilds"));
        await stream.WriteAsync(response, token);
        await stream.WriteAsync(body, token);
        return await pending;
    }

    [Theory]
    [InlineData(Lobby, "大厅", "客户端")]
    [InlineData(Match, "游戏中", "训练")]
    [InlineData("OuterWilds", "SolarSystem", "ship")]
    public async Task SharedV1AcceptsMappedStateWithoutForwardingPrivateFields(string process, string scene, string mode)
    {
        var sample = Assert.IsType<StateSample>(await ReadSynthetic(new
        {
            version = 1, pid = 41010, process, timestampMs = Stamp, scene, mode,
            summonerName = "SyntheticName", chat = "SyntheticMessage", currentGold = 3109,
            extra = new { raw = "SyntheticPrivateData" }
        }));
        Assert.True(sample.Matches(41010, process, Stamp, Stamp + 100));
        Assert.Equal(new GameState(scene, Mode: mode), sample.Data);
        var prompt = new TurnContext(sample.Data, null).Prompt();
        Assert.Contains(scene, prompt);
        Assert.Contains(mode, prompt);
        Assert.DoesNotContain(process, prompt);
        Assert.DoesNotContain("Synthetic", prompt);
        Assert.DoesNotContain("3109", prompt);
        Assert.DoesNotContain("41010", prompt);
    }

    [Fact]
    public async Task LobbyAndMatchCannotReuseEachOthersFramesOrProcessIds()
    {
        var lobby = Assert.IsType<StateSample>(await ReadSynthetic(new
        {
            version = 1, pid = LobbyPid, process = Lobby, scene = "大厅", timestampMs = Stamp
        }));
        var match = Assert.IsType<StateSample>(await ReadSynthetic(new
        {
            version = 1, pid = MatchPid, process = Match, scene = "游戏中", timestampMs = Stamp,
            health = 65, loopSeconds = 125
        }));
        Assert.True(lobby.Matches(LobbyPid, Lobby, Stamp, Stamp));
        Assert.True(match.Matches(MatchPid, Match, Stamp, Stamp));
        Assert.Null(lobby.Data.Health);
        Assert.Equal(65, match.Data.Health);
        Assert.False(lobby.Matches(MatchPid, Match, Stamp, Stamp));
        Assert.False(match.Matches(LobbyPid, Lobby, Stamp, Stamp));
        Assert.False(match.Matches(MatchPid, Lobby, Stamp, Stamp));
        Assert.False(match.Matches(LobbyPid, Match, Stamp, Stamp));
        Assert.False(match.Matches(MatchPid, "OuterWilds", Stamp, Stamp));
        Assert.False(match.Matches(MatchPid, "ZERO Sievert", Stamp, Stamp));
        Assert.False(match.Matches(MatchPid, Match, Stamp, Stamp + 1501));
        Assert.False(match.Matches(MatchPid, Match, Stamp - 451, Stamp));
        Assert.False(match.Matches(MatchPid, Match, Stamp + 1201, Stamp + 1201));
    }

    [Fact]
    public async Task UnadaptedRiotShapedJsonIsNotAnXunjiState()
    {
        var raw = new
        {
            activePlayer = new { championStats = new { currentHealth = 640, maxHealth = 800 } },
            gameData = new { gameMode = "PRACTICETOOL", gameTime = 120 },
            allPlayers = Array.Empty<object>()
        };
        Assert.Null(await ReadSynthetic(raw));
        Assert.Null(await ReadSynthetic(new
        {
            version = 1, pid = MatchPid, process = Match, timestampMs = Stamp, raw.gameData, raw.activePlayer
        }));
    }

    [Theory]
    [InlineData(Lobby)]
    [InlineData(Match)]
    [InlineData("OuterWilds")]
    public void OtherGamesCanUseLoopbackButNeverZeroLog(string process)
    {
        var policy = new GamePolicy(Feed: GameFeed.Loopback, ReadState: true, ShareState: false, External: false);
        Assert.True(policy.AllowsFeed(process, false, true, true));
        Assert.False(policy.AllowsFeed(process, true, true, true));
        Assert.False(policy.AllowsFeed(process, false, false, true));
        Assert.False(policy.AllowsFeed(process, false, true, false));
        Assert.False((policy with { ReadState = false }).AllowsFeed(process, false, true, true));
        Assert.False((policy with { Feed = GameFeed.ZeroLog }).AllowsFeed(process, false, true, true));
    }
}
