using System.Collections.Concurrent;
using Kakiwari.Language;
using SkiaSharp;

namespace Kakiwari.Layout;

/// <summary>Image files, read once per version of the file (its path and its last write time).</summary>
public static class Images
{
    private static readonly ConcurrentDictionary<(string Path, long Stamp), ImageData?> s_cache = new();

    /// <summary>The file's version, for a layout cache to notice that a picture changed.</summary>
    public static long Stamp(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;

    public static ImageData? Load(string path)
    {
        var full = Path.GetFullPath(path);
        return s_cache.GetOrAdd((full, Stamp(full)), key =>
        {
            if (key.Stamp == 0) return null;
            var data = File.ReadAllBytes(key.Path);
            using var codec = SKCodec.Create(new SKMemoryStream(data));
            if (codec is null) return null;
            var media = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => "image/jpeg",
                SKEncodedImageFormat.Webp => "image/webp",
                SKEncodedImageFormat.Gif => "image/gif",
                _ => "image/png",
            };
            return new ImageData(data, media, codec.Info.Width, codec.Info.Height, key.Path);
        });
    }

    /// <summary>
    /// The crop of a picture that fills a box of the given proportions (CSS's object-fit: cover),
    /// centered on the focus point (0..1 across and down).
    /// </summary>
    public static (float X, float Y, float W, float H) Cover(ImageData image, float boxW, float boxH, float fx = 0.5f, float fy = 0.5f)
    {
        var scale = MathF.Max(boxW / image.Width, boxH / image.Height);
        var w = boxW / scale;
        var h = boxH / scale;
        var x = Math.Clamp(image.Width * fx - w / 2, 0, image.Width - w);
        var y = Math.Clamp(image.Height * fy - h / 2, 0, image.Height - h);
        return (x, y, w, h);
    }

    private static readonly ConcurrentDictionary<(string, long), SKBitmap?> s_bitmaps = new();

    /// <summary>
    /// The brightest tenth of the picture's pixels inside a region (given in the picture's pixels),
    /// averaged: what text drawn over that region has to stand out from at worst.
    /// </summary>
    public static Rgb Brightest(ImageData image, (float X, float Y, float W, float H) region)
    {
        var bitmap = s_bitmaps.GetOrAdd((image.Path, Stamp(image.Path)), _ => SKBitmap.Decode(image.Data));
        if (bitmap is null) return new Rgb(255, 255, 255);

        var samples = new List<SKColor>();
        const int steps = 40;
        for (var i = 0; i < steps; i++)
        for (var j = 0; j < steps / 2; j++)
        {
            var x = (int)Math.Clamp(region.X + region.W * (i + 0.5f) / steps, 0, bitmap.Width - 1);
            var y = (int)Math.Clamp(region.Y + region.H * (j + 0.5f) / (steps / 2), 0, bitmap.Height - 1);
            samples.Add(bitmap.GetPixel(x, y));
        }
        var bright = samples.OrderByDescending(c => new Rgb(c.Red, c.Green, c.Blue).Luminance).Take(Math.Max(1, samples.Count / 10)).ToList();
        return new Rgb((byte)bright.Average(c => c.Red), (byte)bright.Average(c => c.Green), (byte)bright.Average(c => c.Blue));
    }
}
