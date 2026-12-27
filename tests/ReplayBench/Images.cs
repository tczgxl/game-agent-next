using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameAgent.Session;

namespace GameAgent.ReplayBench;

internal static class Images
{
    public static Frame Read(LocalFolder folder, Annotation annotation)
    {
        string ext = Path.GetExtension(annotation.File).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg"))
            throw new InvalidDataException("帧必须为 PNG 或 JPEG。");
        using var input = folder.Read(annotation.File);
        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        input.Position = 0;
        if (ext == ".png" ? signature is not [137, 80, 78, 71, 13, 10, 26, 10]
                          : signature is not [255, 216, 255, ..])
            throw new InvalidDataException("图像签名与扩展名不符。");
        const BitmapCreateOptions options = BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile;
        BitmapDecoder decoder = ext == ".png"
            ? new PngBitmapDecoder(input, options, BitmapCacheOption.None)
            : new JpegBitmapDecoder(input, options, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w < 2 || h < 2 || (long)w * h > 16_777_216)
            throw new InvalidDataException("图像尺寸不适用。");
        var pixels = new byte[w * h * 4];
        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 4 * w, 0);
        return new Frame(pixels, w, h, annotation.TimestampMs);
    }

    // A procedural tile moves on a static background, then vanishes. No external assets.
    public static void WriteExample(LocalFolder folder)
    {
        const int w = 320, h = 180, side = 48;
        var frames = new List<Annotation>();
        var random = new Random(831);
        int[] palette = [0x135260, 0xe08439, 0xf3d466, 0x5aaabe];
        var pattern = Enumerable.Range(0, 64).Select(_ => palette[random.Next(palette.Length)]).ToArray();
        for (int i = 0; i < 12; i++)
        {
            var pixels = new int[w * h];
            Array.Fill(pixels, 0x18233c);
            int x = 42 + i * 4, y = 62 - i;
            double[]? truth = null;
            if (i < 9)
            {
                truth = [(double)x / w, (double)y / h, (double)side / w, (double)side / h];
                for (int r = 0; r < side; r++)
                for (int c = 0; c < side; c++)
                    pixels[(y + r) * w + x + c] = pattern[(r / 6) * 8 + c / 6];
            }
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
            BitmapEncoder encoder = i == 4
                ? new JpegBitmapEncoder { QualityLevel = 96 }
                : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string name = i == 4 ? "004.jpg" : $"{i:D3}.png";
            using var file = folder.Create(name);
            encoder.Save(file);
            frames.Add(new Annotation(name, (long)Math.Round(i * 1000.0 / 15), truth));
        }
        using var output = folder.Create("annotations.json");
        JsonSerializer.Serialize(output, new Manifest(true, [new(frames.ToArray())]),
            new JsonSerializerOptions(Program.Json) { WriteIndented = true });
    }
}
