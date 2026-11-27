using System.Runtime.InteropServices;
using SkiaSharp;

namespace ImageSkeletonizer.Core;

/// <summary>8-bit grayscale image, 0 = black, 255 = white, row-major.</summary>
public sealed class GrayImage
{
    public GrayImage(int width, int height, byte[] pixels)
    {
        if (pixels.Length != width * height) throw new ArgumentException("Pixel buffer size mismatch.");
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public byte this[int x, int y] => Pixels[y * Width + x];

    public static GrayImage Load(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    /// <summary>
    /// Decodes PNG, JPG, GIF, WebP, BMP (anything SkiaSharp can read). Transparent pixels are
    /// composited onto white, so drawings exported with a transparent background work as expected.
    /// Animated GIF/WebP files use their first frame. JPEG EXIF orientation is honoured.
    /// </summary>
    public static GrayImage Load(Stream stream)
    {
        // SKCodec needs a seekable stream.
        Stream s = stream;
        if (!stream.CanSeek)
        {
            var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            s = ms;
        }

        using var codec = SKCodec.Create(s) ?? throw new InvalidDataException("Unsupported or corrupt image file.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bmp = new SKBitmap(info);
        var result = codec.GetPixels(info, bmp.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            throw new InvalidDataException($"Could not decode image ({result}).");

        var gray = FromRgba(bmp);
        return Orient(gray, codec.EncodedOrigin);
    }

    private static GrayImage FromRgba(SKBitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var rgba = new byte[w * h * 4];
        IntPtr src = bmp.GetPixels();
        int rowBytes = bmp.RowBytes;
        for (int y = 0; y < h; y++)
            Marshal.Copy(src + y * rowBytes, rgba, y * w * 4, w * 4);

        var gray = new byte[w * h];
        for (int i = 0; i < w * h; i++)
        {
            double r = rgba[i * 4], g = rgba[i * 4 + 1], b = rgba[i * 4 + 2], a = rgba[i * 4 + 3] / 255.0;
            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            double v = a * lum + (1 - a) * 255; // composite onto white
            gray[i] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }
        return new GrayImage(w, h, gray);
    }

    /// <summary>Applies an EXIF orientation by remapping pixels.</summary>
    private static GrayImage Orient(GrayImage src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return src;
        int W = src.Width, H = src.Height;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int w = swap ? H : W, h = swap ? W : H;
        var dst = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            (int sx, int sy) = origin switch
            {
                SKEncodedOrigin.TopRight => (W - 1 - x, y),
                SKEncodedOrigin.BottomRight => (W - 1 - x, H - 1 - y),
                SKEncodedOrigin.BottomLeft => (x, H - 1 - y),
                SKEncodedOrigin.LeftTop => (y, x),
                SKEncodedOrigin.RightTop => (y, H - 1 - x),
                SKEncodedOrigin.RightBottom => (W - 1 - y, H - 1 - x),
                SKEncodedOrigin.LeftBottom => (W - 1 - y, x),
                _ => (x, y),
            };
            dst[y * w + x] = src.Pixels[sy * W + sx];
        }
        return new GrayImage(w, h, dst);
    }
}
