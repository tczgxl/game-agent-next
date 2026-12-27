namespace GameAgent.Inference;

/// <summary>Box uses the original JPEG's normalized [x, y, width, height] or null.</summary>
public sealed record ModelAnswer(string Text, double[]? Box);

public interface IVisionModel : IAsyncDisposable
{
    bool IsInstalled { get; }
    Task InstallAsync(IProgress<string> progress, CancellationToken ct);
    Task StartAsync(CancellationToken ct);
    Task<ModelAnswer> AskAsync(string question, string context, byte[] jpeg, CancellationToken ct);
}

public interface ISpeechRecognizer : IDisposable
{
    bool IsInstalled { get; }
    Task InstallAsync(IProgress<string> progress, CancellationToken ct);
    void Begin();
    string End();
    void Cancel();
}
