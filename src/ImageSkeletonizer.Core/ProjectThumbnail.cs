using SkiaSharp;

namespace ImageSkeletonizer.Core;

/// <summary>Previews of project files, used for file-manager thumbnails and icons.</summary>
public static class ProjectThumbnail
{
    public const string EntryName = "thumbnail.png";

    /// <summary>Longest side of the preview stored inside project files.</summary>
    public const int StoredSize = 512;

    /// <summary>
    /// Renders <paramref name="imageBytes"/> (any supported format) onto white, scaled so its longest side is at most
    /// <paramref name="maxSize"/>, as PNG. Returns null if the image can't be decoded.
    /// </summary>
    public static byte[]? Render(byte[] imageBytes, int maxSize)
    {
        try
        {
            using var src = SKBitmap.Decode(imageBytes);
            if (src == null) return null;
            return Render(src, maxSize);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] Render(SKBitmap src, int maxSize)
    {
        double scale = Math.Min(1.0, (double)maxSize / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)Math.Round(src.Width * scale)), h = Math.Max(1, (int)Math.Round(src.Height * scale));
        using var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(dst))
        using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
        {
            canvas.Clear(SKColors.White); // transparent drawings show on white paper, as in the app
            canvas.DrawBitmap(src, new SKRect(0, 0, w, h), paint);
        }
        using var img = SKImage.FromBitmap(dst);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Writes a PNG preview of a project file (or of an image file) at most <paramref name="size"/> px, for
    /// thumbnailers. Uses the stored preview when it is large enough, otherwise renders from the image.
    /// </summary>
    public static bool WriteThumbnail(string inputPath, string outputPng, int size)
    {
        size = Math.Clamp(size, 16, 2048);
        byte[]? source = null;
        try
        {
            if (Path.GetExtension(inputPath).Equals(SkeletonProject.Extension, StringComparison.OrdinalIgnoreCase))
            {
                using (var fs = File.OpenRead(inputPath)) source = SkeletonProject.ReadThumbnail(fs);
                if (source != null)
                {
                    using var probe = SKBitmap.Decode(source);
                    if (probe == null || Math.Max(probe.Width, probe.Height) < Math.Min(size, StoredSize)) source = null;
                }
                // Older projects (or a request bigger than the stored preview): use the image itself.
                source ??= SkeletonProject.Load(inputPath).ImageBytes;
            }
            else source = File.ReadAllBytes(inputPath);

            var png = Render(source, size);
            if (png == null) return false;
            File.WriteAllBytes(outputPng, png);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
