namespace GameAgent.Vision;

/// <summary>Normalized top-left coordinates and size relative to the input frame.</summary>
public readonly record struct Region(double X, double Y, double Width, double Height);

/// <summary>
/// Serialize calls and feed consecutive, tightly packed BGRA32 frames.
/// A null result ends the session. Only an explicit Start can begin another.
/// </summary>
public interface ITargetTracker : IDisposable
{
    bool Start(byte[] bgra, int width, int height, Region box);
    Region? Update(byte[] bgra, int width, int height);
    void Reset();
}
