using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace PresentationBench;

internal sealed class VramProbe(bool enabled)
{
    // Never launch a binary from the current directory or PATH.
    private readonly string? _exe = new[]
    {
        Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe")
    }.FirstOrDefault(path => Path.IsPathFullyQualified(path) && File.Exists(path));

    public string Source => "nvidia-smi memory.used, sum of all NVIDIA devices (MiB)";
    public long? BeforeStartMiB { get; internal set; }
    public long? AfterWarmupMiB { get; internal set; }
    public long? SampledPeakMiB { get; private set; }
    public int Samples { get; private set; }
    public string? MissingReason { get; private set; } = enabled ? null : "Disabled with --no-probe";

    internal async Task Sample(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                if (await Read(token) is not long used) break;
                SampledPeakMiB = Math.Max(used, SampledPeakMiB ?? used);
                Samples++;
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        if (Samples == 0) MissingReason ??= "No measurement completed during the load interval.";
    }

    internal async Task<long?> Read(CancellationToken token)
    {
        if (MissingReason != null) return null;
        if (_exe == null)
        {
            MissingReason = "System nvidia-smi.exe not found.";
            return null;
        }
        try
        {
            using var process = Process.Start(new ProcessStartInfo(_exe)
            {
                WorkingDirectory = Path.GetDirectoryName(_exe)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "--query-gpu=memory.used", "--format=csv,noheader,nounits" }
            }) ?? throw new IOException();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(output, error);
                var rows = (await output).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (process.ExitCode != 0 || rows.Length == 0) throw new InvalidDataException();
                long total = 0;
                foreach (string row in rows)
                {
                    if (!int.TryParse(row, NumberStyles.None, CultureInfo.InvariantCulture, out int mib))
                        throw new InvalidDataException();
                    total += mib;
                }
                return total;
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                token.ThrowIfCancellationRequested();
                MissingReason = "nvidia-smi timed out.";
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or InvalidDataException)
        {
            MissingReason = "nvidia-smi failed or did not report numeric memory.used for every device.";
        }
        return null;
    }
}
