using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameAgent.Inference;

public sealed record MagpieModel(string Id, bool? Images, bool? NativeResponses = null)
{
    public bool PreferResponses => NativeResponses ?? Id.StartsWith("codex/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads only Magpie's local listener address and public model capabilities.</summary>
public static class MagpieCatalog
{
    private const string Default = "http://127.0.0.1:3425/v1";

    public static string DetectEndpoint() =>
        DetectEndpoint(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string DetectEndpoint(string profile)
    {
        try
        {
            if (!Path.IsPathFullyQualified(profile) || Path.GetPathRoot(profile) is not { Length: 3 } drive ||
                new DriveInfo(drive).DriveType != DriveType.Fixed) return Default;
            string path = profile;
            foreach (string component in new[] { "", ".config", "magpie", "gateway.json" })
            {
                path = Path.Combine(path, component);
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0)
                    return Default;
            }
            using var stream = File.OpenRead(path);
            if (stream.Length is < 2 or > 65536) return Default;
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            ReadOnlyMemory<byte> json = bytes;
            if (bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)) json = json[3..];
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            const string prefix = "127.0.0.1:";
            if (doc.RootElement.TryGetProperty("addr", out var raw) && raw.GetString() is { } address &&
                address.StartsWith(prefix, StringComparison.Ordinal) &&
                ushort.TryParse(address.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port > 0)
                return $"http://127.0.0.1:{port}/v1";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                    or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Missing or unrecognized local settings never trigger network discovery.
        }
        return Default;
    }

    public static Task<IReadOnlyList<MagpieModel>> ListAsync(string endpoint, string key, CancellationToken ct) =>
        ListAsync(endpoint, key, ct, null);

    internal static async Task<IReadOnlyList<MagpieModel>> ListAsync(string endpoint, string key, CancellationToken ct,
        HttpMessageHandler? handler)
    {
        ct.ThrowIfCancellationRequested();
        var address = ApiModel.Resolve(endpoint, false);
        // Reject aliases, alternate IP spellings, extra path segments and arbitrary external endpoints.
        if (!Regex.IsMatch(endpoint, @"\Ahttps?://(?:127\.0\.0\.1|\[::1\])(?::[1-9][0-9]{0,4})?/v1/?\z"))
            throw new ArgumentException("鹊桥目录仅支持本机数字回环地址，例如 http://127.0.0.1:3425/v1。");
        using var client = ApiModel.CreateClient(key, handler, 10, 4 * 1024 * 1024);
        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(new Uri(address, "/v1/models"), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (OperationCanceledException) { throw new TimeoutException("获取鹊桥模型目录超时，请确认网关是否在运行。"); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new IOException("无法读取鹊桥模型目录。请检查网关、地址和响应大小。");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new IOException((int)response.StatusCode switch
                {
                    >= 300 and < 400 => "鹊桥目录返回重定向，已停止请求。",
                    401 or 403 => "鹊桥目录拒绝访问，请核对网关密钥。",
                    _ => $"鹊桥目录请求失败（HTTP {(int)response.StatusCode}）。"
                });
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var models = new List<MagpieModel>();
                foreach (var model in doc.RootElement.GetProperty("data").EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("id", out var id) ||
                        id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 and <= 256 } name ||
                        name.Trim() != name || name.Any(char.IsControl) ||
                        (key.Length >= 8 && name.Contains(key, StringComparison.Ordinal))) continue;
                    models.Add(new(name, ImageSupport(model), NativeProtocol(model)));
                }
                return models;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                throw new InvalidDataException("未能识别鹊桥模型目录，请核对网关版本和地址。");
            }
        }
    }

    private static bool? NativeProtocol(JsonElement model)
    {
        if (model.TryGetProperty("native_endpoints", out var endpoints) && endpoints.ValueKind == JsonValueKind.Array)
            foreach (var item in endpoints.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                if (item.GetString() == "/v1/responses") return true;
                if (item.GetString() == "/v1/chat/completions") return false;
            }
        return null;
    }

    private static bool? ImageSupport(JsonElement model)
    {
        if (!model.TryGetProperty("modalities", out var modes) || modes.ValueKind != JsonValueKind.Object ||
            !modes.TryGetProperty("input", out var inputs) || inputs.ValueKind != JsonValueKind.Array ||
            inputs.GetArrayLength() == 0) return null;
        foreach (var entry in inputs.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString())) return null;
            if ("image".Equals(entry.GetString(), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
