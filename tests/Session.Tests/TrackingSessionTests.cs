using GameAgent.Vision;

namespace GameAgent.Session.Tests;

internal sealed class FakeTracker : ITargetTracker
{
    public bool CanStart { get; set; } = true;
    public Region? Next { get; set; }
    public int Updates { get; private set; }
    public bool Disposed { get; private set; }

    public bool Start(byte[] bgra, int width, int height, Region box)
    {
        Next = CanStart ? box : null;
        return CanStart;
    }

    public Region? Update(byte[] bgra, int width, int height)
    {
        Updates++;
        return Next;
    }

    public void Reset() => Next = null;
    public void Dispose() => Disposed = true;
}

public sealed class TrackingSessionTests
{
    internal static readonly Region Box = new(.25, .25, .25, .25);
    internal static Frame Solid(long at, byte gray = 20, int width = 80, int height = 80)
    {
        var data = new byte[width * height * 4];
        Array.Fill(data, gray);
        for (int i = 3; i < data.Length; i += 4)
            data[i] = 255;
        return new Frame(data, width, height, at);
    }

    [Fact]
    public void InvalidAndOutOfOrderFramesCannotDisplaceCurrentFrame()
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.False(session.Mark(session.Snapshot(), Box));
        var frame = Solid(10);
        Assert.True(session.Push(frame));
        Assert.True(session.Mark(session.Snapshot(), Box));
        var original = session.Snapshot();
        Assert.False(session.Push(Solid(9)));
        Assert.False(session.Push(frame with { Bgra = [0] }));
        Assert.False(session.Push(Solid(11, width: 1)));
        Assert.Equal(original, session.Snapshot());
    }

    [Theory]
    [InlineData(-.01, .1, .2, .2)]
    [InlineData(.5, .1, .51, .2)]
    [InlineData(.1, .5, .2, .51)]
    [InlineData(.1, .1, .001, .2)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(double.NaN, .1, .2, .2)]
    [InlineData(.1, .1, double.PositiveInfinity, .2)]
    public void InvalidBoxesAreRejectedBeforeAlteringTheSelection(double x, double y, double w, double h)
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(0)));
        Assert.True(session.Mark(session.Snapshot(), Box));
        var selected = session.Snapshot();
        Assert.False(session.Mark(selected, new Region(x, y, w, h)));
        Assert.Equal(selected, session.Snapshot());
    }

    [Fact]
    public void VisibilityLossInvalidatesLatePredictionsAndNeverRelocks()
    {
        var tracker = new FakeTracker();
        using var session = new TrackingSession(tracker);
        Assert.True(session.Push(Solid(0)));
        Assert.True(session.Mark(session.Snapshot(), Box));
        tracker.Next = Box with { X = .31 };
        Assert.True(session.Push(Solid(66)));
        var moving = session.Snapshot();
        Assert.Equal(tracker.Next, moving.Target);
        tracker.Next = null;
        Assert.True(session.Push(Solid(132)));
        Assert.Null(session.Snapshot().Target);
        Assert.True(session.Snapshot().Generation > moving.Generation);
        Assert.False(session.Mark(moving, Box));
        tracker.Next = Box;
        Assert.True(session.Push(Solid(198)));
        Assert.Null(session.Snapshot().Target);
        Assert.Equal(2, tracker.Updates);
    }

    [Fact]
    public void ManualCorrectionWinsAndFailedReplacementClearsOldBox()
    {
        var tracker = new FakeTracker();
        using var session = new TrackingSession(tracker);
        Assert.True(session.Push(Solid(0)));
        Assert.True(session.Mark(session.Snapshot(), Box));
        var pending = session.Snapshot();
        var correction = Box with { X = .53 };
        Assert.True(session.Mark(pending, correction));
        Assert.False(session.Mark(pending, Box));
        Assert.Equal(correction, session.Snapshot().Target);
        tracker.CanStart = false;
        Assert.False(session.Mark(session.Snapshot(), Box));
        Assert.Null(session.Snapshot().Target);
    }

    [Theory]
    [InlineData(1000, 190, 80)] // Cut.
    [InlineData(1000, 40, 96)]  // Resize.
    [InlineData(1401, 40, 80)]  // Long gap.
    public void DiscontinuityForgetsSceneHistoryAndInvalidatesOldAnswer(long stamp, byte gray, int width)
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(0)));
        Assert.True(session.Push(Solid(400, 30)));
        Assert.True(session.Push(Solid(800, 40)));
        Assert.True(session.Mark(session.Snapshot(), Box));
        var request = session.Snapshot();
        Assert.NotNull(request.Previous);
        Assert.True(session.Push(Solid(stamp, gray, width)));
        var current = session.Snapshot();
        Assert.Null(current.Previous);
        Assert.Null(current.Target);
        Assert.True(current.Generation > request.Generation);
        Assert.False(session.Mark(request, Box));
    }

    [Fact]
    public void RejectsOldAnswerWhenOnlyTheCandidateAreaChanged()
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(0)));
        var pending = session.Snapshot();
        var changed = Solid(66);
        for (int y = 20; y < 40; y++)
            Array.Fill(changed.Bgra, (byte)180, (y * 80 + 20) * 4, 20 * 4);
        Assert.True(session.Push(changed));
        Assert.Equal(pending.Generation, session.Snapshot().Generation);
        Assert.False(session.Mark(pending, Box));
        Assert.True(session.Mark(session.Snapshot(), Box));
    }

    [Fact]
    public void ExpiresHistoryAndDelayedMarksEvenOnStaticFrames()
    {
        using var session = new TrackingSession(new FakeTracker());
        var initial = Solid(0);
        Assert.True(session.Push(initial));
        Assert.True(session.Push(Solid(400, 30)));
        Assert.True(session.Push(Solid(800, 40)));
        var pending = session.Snapshot();
        Assert.Same(initial, pending.Previous);
        for (int t = 1200; t <= 21200; t += 400)
            Assert.True(session.Push(Solid(t, 40)));
        Assert.Null(session.Snapshot().Previous);
        Assert.False(session.Mark(pending, Box));
    }

    [Fact]
    public void ForgetAndDisposeDropStoredFramesAndRejectPendingWork()
    {
        var tracker = new FakeTracker();
        using var session = new TrackingSession(tracker);
        var frame = Solid(0);
        Assert.True(session.Push(frame));
        var pending = session.Snapshot();
        session.Clear();
        Assert.Same(frame, session.Snapshot().Latest);
        Assert.False(session.Mark(pending, Box));
        session.Clear(forgetFrames: true);
        Assert.Null(session.Snapshot().Latest);
        Assert.Null(session.Snapshot().Previous);
        Assert.True(session.Push(frame));
        Assert.True(session.Mark(session.Snapshot(), Box));
        session.Dispose();
        Assert.True(tracker.Disposed);
        Assert.Null(session.Snapshot().Latest);
        Assert.Null(session.Snapshot().Target);
        Assert.False(session.Push(frame));
        Assert.False(session.Mark(pending, Box));
    }
}
