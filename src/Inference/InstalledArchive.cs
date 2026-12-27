using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace GameAgent.Inference;

internal sealed record InstalledArchive(Package Archive, string Folder, string TreeDigest)
{
    public static readonly InstalledArchive Runtime = new(Packages.Runtime, "llama-b13368",
        "a730c9572718382c0bd33f916cc3bb0de1fc26cabe7f703c95a7ebce8025314a");
    public static readonly InstalledArchive Speech = new(Packages.Speech, "vosk-model-small-cn-0.22",
        "a313b87cc3c904138a1830886dcc6b6cdcbbd21c7f95edb72b8d6b751fad03cc");

    // Hash sorted UTF-8 relative names plus NUL plus each file's 32-byte digest.
    // A substituted executable, injected loader DLL or missing speech file invalidates the tree.
    public bool Valid(string directory)
    {
        var root = Path.Combine(directory, Folder);
        if (!Directory.Exists(root)) return false;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).Order(StringComparer.Ordinal))
        {
            digest.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
            using var stream = File.OpenRead(Path.Combine(root, path));
            digest.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexStringLower(digest.GetHashAndReset()) == TreeDigest;
    }

    public async Task InstallAsync(string directory, IProgress<string> progress, CancellationToken ct, bool allowDownload = true)
    {
        ct.ThrowIfCancellationRequested();
        if (Valid(directory)) return;
        await Downloads.FetchAsync(Archive, directory, progress, ct, allowDownload: allowDownload).ConfigureAwait(false);
        progress.Report($"正在安装 {Folder}");
        var temp = Path.Combine(directory, $".install-{Guid.NewGuid():N}");
        var staging = Path.Combine(temp, Folder);
        var destination = Path.Combine(directory, Folder);
        Directory.CreateDirectory(staging);
        try
        {
            var source = Path.Combine(directory, Archive.Name);
            if (this == Runtime)
            {
                using var zip = ZipFile.OpenRead(source);
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.Name is "ggml-vulkan.dll" or "ggml-base.dll" or "libomp.dll" or "llama-common.dll"
                        or "LICENSE-LLVM-OpenMP" or "mtmd.dll" or "llama-server-impl.dll" or "ggml.dll"
                        or "llama-server.exe" or "llama.dll" || entry.Name.StartsWith("ggml-cpu-", StringComparison.Ordinal))
                        entry.ExtractToFile(Path.Combine(staging, entry.Name));
                }
            }
            else ZipFile.ExtractToDirectory(source, temp);

            if (!Valid(temp)) throw new InvalidDataException($"{Folder} 解压校验失败。");
            ct.ThrowIfCancellationRequested();
            // Preserve a pre-existing damaged or user-edited directory instead of overwriting it.
            string old = destination + $".backup-{Guid.NewGuid():N}";
            if (Directory.Exists(destination)) Directory.Move(destination, old);
            try { Directory.Move(staging, destination); }
            catch
            {
                if (Directory.Exists(old) && !Directory.Exists(destination)) Directory.Move(old, destination);
                throw;
            }
        }
        finally { Directory.Delete(temp, recursive: true); }
    }
}
