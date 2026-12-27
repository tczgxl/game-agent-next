using System.Buffers;

namespace GameAgent.Session;

// Preserve every frame for visibility checks. Sparse changes use blocks of exact BGRA bytes.
internal readonly record struct ReplayFrame(byte[] Pixels, int[]? Offsets)
{
    private const int Block = 256;
    public long Size => Pixels.LongLength + (Offsets?.LongLength ?? 0) * sizeof(int);

    public static ReplayFrame Capture(byte[] previous, byte[] next)
    {
        int blocks = (next.Length - 1) / Block + 1;
        var changed = ArrayPool<int>.Shared.Rent(blocks);
        try
        {
            int count = 0;
            for (int i = 0; i < next.Length; i += Block)
            {
                int length = Math.Min(Block, next.Length - i);
                if (next.AsSpan(i, length).SequenceEqual(previous.AsSpan(i, length))) continue;
                changed[count++] = i;
                // For camera motion keep the immutable frame instead of copying most of it.
                if ((long)count * (Block + sizeof(int)) >= next.Length / 2) return new(next, null);
            }
            var bytes = new byte[count * Block];
            for (int j = 0; j < count; j++)
            {
                int i = changed[j];
                next.AsSpan(i, Math.Min(Block, next.Length - i)).CopyTo(bytes.AsSpan(j * Block));
            }
            return new(bytes, changed.AsSpan(0, count).ToArray());
        }
        finally { ArrayPool<int>.Shared.Return(changed); }
    }

    public byte[] Restore(byte[] previous, ref byte[]? scratch)
    {
        if (Offsets == null) return Pixels;
        if (Offsets.Length == 0) return previous;
        scratch ??= new byte[previous.Length];
        if (previous != scratch) previous.CopyTo(scratch, 0);
        for (int j = 0; j < Offsets.Length; j++)
        {
            int i = Offsets[j];
            Pixels.AsSpan(j * Block, Math.Min(Block, scratch.Length - i)).CopyTo(scratch.AsSpan(i));
        }
        return scratch;
    }
}
