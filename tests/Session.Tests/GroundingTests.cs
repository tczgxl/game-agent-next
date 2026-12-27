using GameAgent.Vision;
using GameAgent.Vision.Tests;
using static GameAgent.Session.Tests.TrackingSessionTests;
using static GameAgent.Vision.Tests.SyntheticReplay;

namespace GameAgent.Session.Tests;

public sealed class GroundingTests
{
    [Fact]
    public void LateCoordinatesFollowBufferedMovementToCurrentFrame()
    {
        var replay = new SyntheticReplay(0);
        using var session = new TrackingSession(new TargetTracker());
        var initial = Push(session, replay, 0);
        var pending = session.BeginQuestion();
        Region truth = default;
        for (int t = 1; t <= 12; t++)
            truth = Push(session, replay, t);
        Assert.True(session.Ground(pending, initial));
        var actual = Assert.IsType<Region>(session.Snapshot().Target);
        Assert.True(Math.Abs(truth.X - initial.X) > .01);
        Assert.InRange(Math.Abs(actual.X - truth.X), 0, .005);
        Assert.InRange(Math.Abs(actual.Y - truth.Y), 0, .005);
        Assert.False(session.Ground(pending, initial));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BufferedOcclusionStopsReplayEvenIfObjectReturnsBeforeAnswer(bool compact)
    {
        var replay = new SyntheticReplay(2);
        using var session = new TrackingSession(new TargetTracker());
        var initial = Push(session, replay, 0);
        var pending = session.BeginQuestion(compact);
        for (int t = 1; t <= VisibleFrames + 5; t++)
            Push(session, replay, t);
        Assert.Equal(pending.Generation, session.Snapshot().Generation);
        Assert.False(session.Ground(pending, initial));
        Assert.Null(session.Snapshot().Target);
    }

    [Fact]
    public void OlderEndAndAnswerCannotReplaceANewerQuestionOnTheSameFrame()
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(1)));
        var old = session.BeginQuestion();
        var current = session.BeginQuestion();
        Assert.Equal(old, current);
        Assert.NotSame(old, current);
        session.EndQuestion(old);
        Assert.False(session.Ground(old, Box));
        Assert.True(session.Ground(current, Box));
        var canceled = session.BeginQuestion();
        session.EndQuestion(canceled);
        Assert.False(session.Ground(canceled, Box));
    }

    [Fact]
    public void TrailLimitInvalidatesRequestWithoutDroppingLiveFrame()
    {
        using var session = new TrackingSession(new FakeTracker());
        var soleBuffer = Solid(0, width: Width, height: Height);
        Assert.True(session.Push(soleBuffer));
        var pending = session.BeginQuestion();
        // Share one immutable buffer to exercise the logical byte cap without allocating 96 MiB.
        int count = 96 * 1024 * 1024 / soleBuffer.Bgra.Length + 1;
        for (int i = 1; i <= count; i++)
            Assert.True(session.Push(soleBuffer with { Timestamp = i * 66L }));
        Assert.Equal(count * 66L, session.Snapshot().Latest!.Timestamp);
        Assert.False(session.Ground(pending, Box));
        Assert.True(session.Ground(session.BeginQuestion(), Box));
    }

    [Fact]
    public void CompactReplayRestoresEveryByteInOrderWithoutMutatingSubmittedFrames()
    {
        // 65 × 33 BGRA pixels leave a partial 256-byte block at the end.
        var start = Solid(0, width: 65, height: 33);
        var frames = new List<Frame> { start };
        for (int i = 1; i <= 12; i++)
        {
            var bytes = (byte[])frames[^1].Bgra.Clone();
            switch (i % 5)
            {
                case 1:
                    bytes[0] ^= 7;
                    bytes[255] ^= 3;
                    bytes[256] ^= 4;
                    bytes[^1] ^= 8;
                    break;
                case 2:
                    bytes[2710] ^= 1;
                    bytes[^4] ^= 2;
                    break;
                case 3:
                    for (int j = 0; j < bytes.Length; j++) bytes[j] ^= 16;
                    break;
                case 4:
                    bytes[577] ^= 3;
                    break;
                // Include an unchanged frame. Tracking must still observe it.
            }
            frames.Add(start with { Bgra = bytes, Timestamp = i * 66L });
        }
        var originals = frames.Select(f => f with { Bgra = (byte[])f.Bgra.Clone() }).ToArray();
        var tracker = new PixelTracker(originals);
        using var session = new TrackingSession(tracker);
        Assert.True(session.Push(start));
        var pending = session.BeginQuestion(true);
        foreach (var frame in frames.Skip(1)) Assert.True(session.Push(frame));
        Assert.True(session.Ground(pending, Box));
        Assert.Equal(frames.Count, tracker.Seen);
        for (int i = 0; i < frames.Count; i++) Assert.Equal(originals[i].Bgra, frames[i].Bgra);
    }

    private sealed class PixelTracker(Frame[] expected) : ITargetTracker
    {
        public int Seen { get; private set; }

        private void Check(byte[] pixels, int width, int height)
        {
            var next = expected[Seen++];
            Assert.Equal(next.Width, width);
            Assert.Equal(next.Height, height);
            Assert.Equal(next.Bgra, pixels);
        }

        public bool Start(byte[] bgra, int width, int height, Region box)
        {
            Assert.Equal(0, Seen);
            Check(bgra, width, height);
            return true;
        }

        public Region? Update(byte[] bgra, int width, int height)
        {
            Assert.True(Seen > 0);
            Check(bgra, width, height);
            return Box;
        }

        public void Reset() { }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(300, 20000, true)]
    [InlineData(300, 20001, false)]
    [InlineData(301, 20000, false)]
    public void CompactReplayEnforcesIndependentTimeAndFrameLimits(int count, int elapsed, bool accepted)
    {
        var tracker = new FakeTracker();
        using var session = new TrackingSession(tracker);
        // At the boundary the uncompressed trail would exceed 96 MiB.
        var a = Solid(100, width: 384, height: 256);
        var b = a with { Bgra = (byte[])a.Bgra.Clone() };
        b.Bgra[^2] ^= 1;
        Assert.True(session.Push(a));
        var pending = session.BeginQuestion(true);
        for (int i = 1; i <= count; i++)
            Assert.True(session.Push((i % 2 == 0 ? a : b) with { Timestamp = a.Timestamp + i * elapsed / count }));
        Assert.Equal(pending.Generation, session.Snapshot().Generation);
        Assert.Equal(a.Timestamp + elapsed, session.Snapshot().Latest!.Timestamp);
        Assert.Equal(accepted, session.Ground(pending, Box));
        Assert.Equal(accepted ? count : 0, tracker.Updates);
    }

    [Theory]
    [InlineData(96, true)]
    [InlineData(97, false)]
    public void CompactReplayBoundsDenseFramesByRetainedBytes(int count, bool accepted)
    {
        using var session = new TrackingSession(new FakeTracker());
        // Alternate two immutable 1 MiB buffers. Every block changes without triggering a cut.
        var a = Solid(0, 20, 512, 512);
        var b = Solid(0, 21, 512, 512);
        Assert.True(session.Push(a));
        var pending = session.BeginQuestion(true);
        for (int i = 1; i <= count; i++)
            Assert.True(session.Push((i % 2 == 0 ? a : b) with { Timestamp = i * 66L }));
        Assert.Equal(pending.Generation, session.Snapshot().Generation);
        Assert.Equal(accepted, session.Ground(pending, Box));
        Assert.Equal(count * 66L, session.Snapshot().Latest!.Timestamp);
        Assert.True(session.Ground(session.BeginQuestion(true), Box));
    }

    [Fact]
    public void CompactReplayCannotCrossACutEvenIfInitialViewReturns()
    {
        using var session = new TrackingSession(new FakeTracker());
        Assert.True(session.Push(Solid(0)));
        var pending = session.BeginQuestion(true);
        Assert.True(session.Push(Solid(66, 21)));
        Assert.True(session.Push(Solid(132, 180)));
        Assert.True(session.Push(Solid(198)));
        Assert.False(session.Ground(pending, Box));
        Assert.Null(session.Snapshot().Target);
    }

    private static Region Push(TrackingSession session, SyntheticReplay replay, int t)
    {
        var truth = replay.Render(t);
        Assert.True(session.Push(new Frame((byte[])replay.Pixels.Clone(), Width, Height, t * 66L)));
        return truth;
    }
}
