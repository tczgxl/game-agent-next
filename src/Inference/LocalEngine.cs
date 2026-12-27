using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace GameAgent.Inference;

public sealed class LocalEngine(string directory) : IVisionModel, IAsyncDisposable
{
    private readonly string root = Path.GetFullPath(directory);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource closing = new();
    private Process? server;
    private SafeFileHandle? job;
    private HttpClient? client;
    private string alias = "";

    private string ServerPath => Path.Combine(root, InstalledArchive.Runtime.Folder, "llama-server.exe");
    public bool IsInstalled => File.Exists(ServerPath) && Packages.Model.Present(root) && Packages.Projector.Present(root);
    internal int? ServerId => server?.Id;
    public bool AllowDownloads { get; set; } = true;
    public OhWhalePersona? Persona { get; set; }

    public async Task InstallAsync(IProgress<string> progress, CancellationToken ct)
    {
        using var token = CancellationTokenSource.CreateLinkedTokenSource(ct, closing.Token);
        await gate.WaitAsync(token.Token).ConfigureAwait(false);
        try
        {
            await Task.Run(async () =>
            {
                await InstalledArchive.Runtime.InstallAsync(root, progress, token.Token, AllowDownloads);
                await Downloads.FetchAsync(Packages.Model, root, progress, token.Token, allowDownload: AllowDownloads);
                await Downloads.FetchAsync(Packages.Projector, root, progress, token.Token, allowDownload: AllowDownloads);
            }, token.Token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task StartAsync(CancellationToken ct)
    {
        using var token = CancellationTokenSource.CreateLinkedTokenSource(ct, closing.Token);
        await gate.WaitAsync(token.Token).ConfigureAwait(false);
        try { await EnsureStartedAsync(token.Token).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task EnsureStartedAsync(CancellationToken ct)
    {
        if (server is { HasExited: false }) return;
        Stop();
        if (!IsInstalled) throw new InvalidOperationException("请先安装本地视觉模型。");
        string[] runtime = ["msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"];
        if (runtime.Any(name => !File.Exists(Path.Combine(Environment.SystemDirectory, name))))
            throw new InvalidOperationException("缺少 Microsoft Visual C++ v14 x64 运行库。请按安装指南从微软官网下载运行库后重试。");
        if (!await Task.Run(() => InstalledArchive.Runtime.Valid(root), ct).ConfigureAwait(false)
            || !await Packages.Model.MatchesAsync(Path.Combine(root, Packages.Model.Name), ct).ConfigureAwait(false)
            || !await Packages.Projector.MatchesAsync(Path.Combine(root, Packages.Projector.Name), ct).ConfigureAwait(false))
            throw new InvalidDataException("本地模型或引擎校验失败，请重新安装。");

        // A display driver may be missing or VRAM may be occupied by the game.
        for (int i = 0; i < 2; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await LaunchAsync(cpu: i > 0, ct).ConfigureAwait(false);
                return;
            }
            catch (Exception e) when (i == 0 && !ct.IsCancellationRequested &&
                                      e is IOException or HttpRequestException or OperationCanceledException)
            {
                Stop();
            }
            catch { Stop(); throw; }
        }
    }

    private async Task LaunchAsync(bool cpu, CancellationToken ct)
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        alias = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(ServerPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(ServerPath)!
        };
        // Don't forward user tokens, proxy settings, logging or LLAMA_ARG_* overrides.
        start.Environment.Clear();
        foreach (var name in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "LOCALAPPDATA", "USERPROFILE" })
            start.Environment[name] = Environment.GetEnvironmentVariable(name);
        start.Environment["PATH"] = Environment.SystemDirectory;
        start.Environment["LLAMA_API_KEY"] = key;
        string[] args = [
            "--offline", "--host", "127.0.0.1", "--port", port.ToString(), "--alias", alias,
            "--model", Path.Combine(root, Packages.Model.Name), "--mmproj", Path.Combine(root, Packages.Projector.Name),
            "--device", cpu ? "none" : "Vulkan0", "--gpu-layers", cpu ? "0" : "auto",
            "--ctx-size", "4096", "--parallel", "1", "--image-max-tokens", "1024", "--threads", "4",
            "--no-webui", "--no-agent", "--no-slots", "--no-cache-prompt", "--no-chat-input-special", "--log-disable"
        ];
        foreach (var arg in args) start.ArgumentList.Add(arg);
        if (cpu) start.ArgumentList.Add("--no-mmproj-offload");
        job = ChildJob.Create();
        server = Process.Start(start) ?? throw new IOException("本地视觉引擎启动失败。");
        ChildJob.Attach(job, server);
        client = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromMinutes(2),
            MaxResponseContentBufferSize = 512 * 1024
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        while (true)
        {
            if (server.HasExited) throw new IOException($"本地视觉引擎已退出（{server.ExitCode}），请检查内存和驱动。");
            await Task.Delay(160, timeout.Token).ConfigureAwait(false);
            try
            {
                using var health = await client.GetAsync("health", timeout.Token).ConfigureAwait(false);
                if (health.IsSuccessStatusCode) break;
            }
            catch (HttpRequestException) { /* listener not ready */ }
        }
        // Before sending any image, require auth and verify this exact child instance.
        using var probe = await client.PostAsJsonAsync("v1/chat/completions", new { }, timeout.Token).ConfigureAwait(false);
        if (probe.StatusCode != HttpStatusCode.Unauthorized) throw new IOException("本机视觉服务未启用鉴权。");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var models = await client.GetFromJsonAsync<JsonDocument>("v1/models", timeout.Token).ConfigureAwait(false);
        if (server.HasExited || models?.RootElement.GetProperty("data")[0].GetProperty("id").GetString() != alias)
            throw new IOException("无法确认本机视觉服务的身份。");
    }

    public async Task<ModelAnswer> AskAsync(string question, string context, byte[] jpeg, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (jpeg.Length > 16000000) throw new ArgumentException("截图大小不合适，请裁剪后重试。");
        using var token = CancellationTokenSource.CreateLinkedTokenSource(ct, closing.Token);
        await gate.WaitAsync(token.Token).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(token.Token).ConfigureAwait(false);
            using var result = await client!.PostAsJsonAsync("v1/chat/completions",
                VisionPrompt.Request(alias, question, context, jpeg, Persona), token.Token).ConfigureAwait(false);
            if (!result.IsSuccessStatusCode) throw new IOException($"本地视觉分析失败（{(int)result.StatusCode}），请缩短问题或裁剪画面。");
            using var json = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(token.Token).ConfigureAwait(false));
            string? answer = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            var parsed = VisionPrompt.Parse(answer ?? "");
            return jpeg.Length == 0 ? parsed with { Box = null } : parsed;
        }
        catch (HttpRequestException e)
        {
            Stop();
            throw new IOException("本地引擎连接中断，请重试。", e);
        }
        finally { gate.Release(); }
    }

    private void Stop()
    {
        client?.Dispose();
        client = null;
        job?.Dispose();
        job = null;
        if (server is null) return;
        try
        {
            if (!server.WaitForExit(1000)) server.Kill(entireProcessTree: true);
        }
        finally { server.Dispose(); server = null; }
    }

    public async ValueTask DisposeAsync()
    {
        await closing.CancelAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try { Stop(); }
        finally { gate.Release(); }
    }
}
