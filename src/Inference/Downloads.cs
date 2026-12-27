using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace GameAgent.Inference;

internal sealed record Package(string Name, long Bytes, string Sha256, params string[] Sources)
{
    public bool Present(string directory) =>
        new FileInfo(Path.Combine(directory, Name)) is { Exists: true } f && f.Length == Bytes;

    public async Task<bool> MatchesAsync(string path, CancellationToken ct)
    {
        if (new FileInfo(path) is not { Exists: true } file || file.Length != Bytes) return false;
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(input, ct).ConfigureAwait(false)) == Sha256;
    }
}

internal static class Packages
{
    private const string ModelScope = "https://modelscope.cn/models/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/master/";
    private const string HuggingFace = "https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/1cd86afb9a95c410a6038ab3b40d8b578c892266/";
    private const string Mirror = "https://hf-mirror.com/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/main/";

    public static readonly Package Model = Qwen("Qwen3VL-4B-Instruct-Q4_K_M.gguf", 2497281664,
        "66358cb18bb6b3b1b6675aa412c7a88ef01d228f481184d13668e5201c730a0a");
    public static readonly Package Projector = Qwen("mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf", 453974304,
        "30ba2c7dd3127a4561b6cba9d13d0f711c91bdb38742e2f56d73c8cb596bd06d");
    public static readonly Package Runtime = new("llama-b13368-bin-win-vulkan-x64.zip", 30696248,
        "77549767d85ad0fa04d8c5823394baad7b24ee032e2f444b065c65d51e125a07",
        "https://github.com/ggml-org/llama.cpp/releases/download/b13368/llama-b13368-bin-win-vulkan-x64.zip");
    public static readonly Package Speech = new("vosk-model-small-cn-0.22.zip", 43898754,
        "3af8b0e7e0f835ae9d414ce5df580237a3cfb08d586c9fbbb0f7ff29ad5b14ba",
        "https://alphacephei.com/vosk/models/vosk-model-small-cn-0.22.zip",
        "https://github.com/SymptomTech/notepad-assets/releases/download/v1.0/vosk-model-small-cn-0.22.zip");

    private static Package Qwen(string name, long bytes, string sha256) =>
        new(name, bytes, sha256, ModelScope + name, HuggingFace + name, Mirror + name);
}

internal static class Downloads
{
    private static readonly HttpClient Internet = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(15),
        UseCookies = false
    })
    { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task FetchAsync(Package package, string directory, IProgress<string> progress,
        CancellationToken ct, HttpClient? client = null, bool allowDownload = true)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, package.Name);
        var part = file + ".part";
        progress.Report($"校验 {package.Name}");
        if (await package.MatchesAsync(file, ct).ConfigureAwait(false)) return;
        if (!allowDownload)
        {
            if (!await package.MatchesAsync(part, ct).ConfigureAwait(false))
                throw new InvalidDataException($"仅用本地文件。请补齐 {package.Name} 或允许下载。");
            File.Move(part, file, overwrite: true);
            return;
        }

        Exception? last = null;
        for (int attempt = 0; attempt < Math.Max(3, package.Sources.Length); attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var uri = new Uri(package.Sources[attempt % package.Sources.Length]);
            try
            {
                if (!await package.MatchesAsync(part, ct).ConfigureAwait(false))
                {
                    if (new FileInfo(part) is { Exists: true } f && f.Length >= package.Bytes) File.Delete(part);
                    progress.Report($"正在连接 {uri.Host}，下载 {package.Name}");
                    await TransferAsync(client ?? Internet, uri, package, part, progress, ct).ConfigureAwait(false);
                    progress.Report($"校验 {package.Name}");
                    if (!await package.MatchesAsync(part, ct).ConfigureAwait(false))
                    {
                        File.Delete(part);
                        throw new InvalidDataException("SHA-256 校验失败");
                    }
                }
                ct.ThrowIfCancellationRequested();
                File.Move(part, file, overwrite: true);
                return;
            }
            catch (Exception e) when (!ct.IsCancellationRequested &&
                e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
            {
                last = e;
            }
        }
        throw new IOException($"{package.Name} 下载或校验失败，已保留可续传的部分。请检查网络和剩余磁盘空间后重试。", last);
    }

    private static async Task TransferAsync(HttpClient client, Uri uri, Package package, string part,
        IProgress<string> progress, CancellationToken ct)
    {
        await using var output = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
            128 * 1024, FileOptions.Asynchronous);
        long offset = output.Length;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (offset != 0) request.Headers.Range = new RangeHeaderValue(offset, null);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var headers = response.Content.Headers;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            if (headers.ContentRange?.From != offset || headers.ContentRange.Length != package.Bytes)
                throw new InvalidDataException("续传位置与文件大小不匹配。");
        }
        else if (response.StatusCode == HttpStatusCode.OK) offset = 0;
        else throw new InvalidDataException("下载响应无效。");

        if (headers.ContentLength is long n && n != package.Bytes - offset)
            throw new InvalidDataException("服务器返回的文件大小有误。");
        output.SetLength(offset);
        output.Position = offset;
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[128 * 1024];
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Stopwatch.StartNew();
        while (output.Position < package.Bytes)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(45));
            var count = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException();
            if (output.Position + count > package.Bytes) throw new InvalidDataException("下载内容过长。");
            await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds < 300 && output.Position < package.Bytes) continue;
            progress.Report($"{package.Name}  {output.Position * 100 / package.Bytes}%  " +
                $"{output.Position / 1048576} / {package.Bytes / 1048576} MiB");
            timer.Restart();
        }
    }
}
