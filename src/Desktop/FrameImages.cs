using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameAgent.Desktop;

internal static class FrameImages
{
    internal static BitmapSource Image(Frame frame)
    {
        var image = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra, frame.Width * 4);
        image.Freeze();
        return image;
    }

    internal static byte[] Jpeg(Frame frame)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(Image(frame)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static Frame Open(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 24 * 1024 * 1024) throw new InvalidDataException("请选择小于 24 MB 的图片。");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w < 30 || h < 30 || (long)w * h > 20000000) throw new InvalidDataException("图片尺寸不适合分析，请裁剪后重试。");
        var src = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[w * h * 4];
        src.CopyPixels(pixels, 4 * w, 0);
        return WindowCapture.Scale(pixels, w, h, Environment.TickCount64);
    }
}
