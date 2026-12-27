using System.Runtime.InteropServices;
using GameAgent.Vision;

namespace GameAgent.Vision.Tests;

// Ground truth comes from the renderer. It has no dependency on OpenCV or tracker estimates.
internal sealed class SyntheticReplay
{
    internal const int Width = 960, Height = 540, Fps = 15, VisibleFrames = 30;
    private const int BackWidth = Width + 240, BackHeight = Height + 80;
    private readonly int[] _backdrop = new int[BackWidth * BackHeight];
    private readonly int[] _texture = new int[16 * 16];
    private readonly int _w, _h, _x, _y, _vx, _vy;
    private readonly double _phase;
    private readonly int _variant;

    public byte[] Pixels { get; } = new byte[Width * Height * 4];

    public SyntheticReplay(int seed)
    {
        var rng = new Random(71029 + seed);
        _variant = seed % 5;
        _w = rng.Next(56, 113);
        _h = rng.Next(48, 97);
        _x = rng.Next(285, 466);
        _y = rng.Next(135, 276);
        _vx = rng.Next(2, 7) * (seed % 2 == 0 ? 1 : -1);
        _vy = rng.Next(-2, 3);
        _phase = rng.NextDouble() * Math.Tau;

        for (int y = 0; y < BackHeight; y++)
            Array.Fill(_backdrop, Rgb(30, 45 + y / 12, 66 + y / 15), y * BackWidth, BackWidth);
        for (int i = 0; i < 360; i++)
        {
            int x = rng.Next(BackWidth - 96), y = rng.Next(BackHeight - 96);
            int w = rng.Next(8, 96), h = rng.Next(8, 96);
            int color = Rgb(rng.Next(18, 116), rng.Next(26, 121), rng.Next(42, 138));
            for (int row = 0; row < h; row++)
                Array.Fill(_backdrop, color, (y + row) * BackWidth + x, w);
        }

        int[] palette = [Rgb(36, 57, 85), Rgb(226, 206, 112), Rgb(161, 72, 61),
            Rgb(66, 182, 160), Rgb(rng.Next(40, 210), rng.Next(100, 200), rng.Next(60, 210))];
        for (int i = 0; i < _texture.Length; i++)
            _texture[i] = palette[rng.Next(palette.Length)];
    }

    // Frames 0..29 are fully visible, 30..34 are invalid, 35 brings the original back.
    public Region Render(int frame)
    {
        bool hidden = frame >= VisibleFrames && frame < VisibleFrames + 5;
        int time = Math.Min(frame, VisibleFrames);
        int cameraX = _variant == 0 ? 0 : 3 * time;
        int cameraY = _variant == 0 ? 0 : (int)(22 * Math.Sin(_phase + time * 0.13));
        for (int row = 0; row < Height; row++)
            Buffer.BlockCopy(_backdrop, ((row + 40 + cameraY) * BackWidth + cameraX) * 4,
                Pixels, row * Width * 4, Width * 4);

        double scale = _variant >= 2 ? 1 + 0.12 * Math.Sin(_phase + time * 0.13) : 1;
        int w = (int)Math.Round(_w * scale), h = (int)Math.Round(_h * scale);
        int x = _x + _vx * time - cameraX + (int)(18 * Math.Sin(time * 0.17 + _phase));
        int y = _y + _vy * time - cameraY + (int)(26 * Math.Cos(time * 0.2 + _phase));
        int brightness = _variant >= 3 ? (int)(12 * Math.Sin(time * 0.23)) : 0;
        var pixels = MemoryMarshal.Cast<byte, int>(Pixels.AsSpan());
        // An equally textured moving copy remains on screen even after the selected instance vanishes.
        Draw(pixels, 805 - time, 50 + time, _w, _h, 0);
        if (!hidden || _variant == 2)
            Draw(pixels, x, y, w, h, brightness);
        if (hidden)
        {
            switch (_variant)
            {
                case 1: // Hard cut.
                    pixels.Fill(Rgb(210, 221, 246));
                    break;
                case 2: // Occluder covers 60% of the target.
                    for (int row = y; row < y + h; row++)
                        pixels.Slice(row * Width + x, 3 * w / 5).Fill(Rgb(49, 58, 65));
                    break;
                case 3: // An abrupt jump across the scene.
                    Draw(pixels, 790, 345, w, h, brightness);
                    break;
                case 4: // A blank overlay replaces the patch.
                    for (int row = y; row < y + h; row++)
                        pixels.Slice(row * Width + x, w).Fill(Rgb(126, 118, 94));
                    break;
            }
        }
        return new Region((double)x / Width, (double)y / Height, (double)w / Width, (double)h / Height);
    }

    private void Draw(Span<int> pixels, int x, int y, int w, int h, int brightness)
    {
        for (int row = 0; row < h; row++)
            for (int col = 0; col < w; col++)
            {
                int index = (row * 16 / h) * 16 + col * 16 / w;
                pixels[(y + row) * Width + x + col] = _texture[index] + brightness * 0x010101;
            }
    }

    private static int Rgb(int r, int g, int b) => unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
}
