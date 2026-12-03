using Kakiwari.Language;
using Kakiwari.Layout;
using SkiaSharp;

namespace Kakiwari.Tests;

public class ImageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kakiwari-images-" + Guid.NewGuid().ToString("N"));

    public ImageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Picture(string name, int w, int h, SKColor color)
    {
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private Compilation Compile(string text, Compilation? previous = null) =>
        Compilation.Create(text, Path.Combine(_dir, "deck.kwr"), previous);

    [Fact]
    public void Images_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "images", "images.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }

    [Fact]
    public void A_small_picture_shown_large_is_reported_as_blurry()
    {
        Picture("small.png", 320, 180, SKColors.SteelBlue);
        var c = Compile("slide picture/image\n  point p\n  src small.png");
        var blur = Assert.Single(c.Diagnostics, d => d.Code == "KW306");
        Assert.Contains("320×180", blur.Message);

        Picture("large.png", 2400, 1350, SKColors.SteelBlue);
        Assert.DoesNotContain(Compile("slide picture/image\n  point p\n  src large.png").Diagnostics, d => d.Code == "KW306");
    }

    [Fact]
    public void Cover_crops_to_the_box_and_follows_the_focus()
    {
        var image = new ImageData([], "image/png", 2000, 1000, "x");
        var center = Images.Cover(image, 1000, 1000);
        Assert.Equal((500f, 0f, 1000f, 1000f), center);
        var left = Images.Cover(image, 1000, 1000, fx: 0);
        Assert.Equal(0f, left.X);
    }

    [Fact]
    public void Scrim_is_darker_over_a_bright_photo_than_over_a_dark_one()
    {
        Picture("bright.png", 1920, 1080, new SKColor(250, 250, 245));
        Picture("dark.png", 1920, 1080, new SKColor(20, 24, 30));
        float Scrim(string file)
        {
            var c = Compile($"slide picture/photo\n  point A sentence on a photo\n  src {file}");
            Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW305");
            return c.Slides[0].Elements.OfType<GradientElement>().Max(g => g.AlphaBottom);
        }
        Assert.True(Scrim("bright.png") > Scrim("dark.png") + 0.2f);
    }

    [Fact]
    public void A_picture_inside_a_card_takes_its_place_in_the_text()
    {
        Picture("thumb.png", 900, 600, SKColors.Orange);
        var c = Compile("slide list/cards\n  point p\n  - A\n    ![a picture](thumb.png)\n    text under it\n  - B\n    text");
        Assert.Empty(c.Diagnostics.Where(d => d.Severity == Severity.Error));
        var image = Assert.Single(c.Slides[0].Elements.OfType<ImageElement>());
        Assert.NotNull(image.Crop);
        var text = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == "text under it");
        Assert.True(text.Baseline > image.Y + image.H);
    }

    [Fact]
    public void Missing_pictures_and_bad_values_are_reported()
    {
        var c = Compile("slide picture/figure\n  point p\n  src nowhere.png\n  fit stretch\n  side up");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW209");
        Assert.Equal(2, c.Diagnostics.Count(d => d.Code == "KW206"));
    }

    [Fact]
    public void A_changed_picture_lays_its_slide_out_again()
    {
        var path = Picture("p.png", 800, 450, SKColors.Teal);
        var text = "slide picture/image\n  point p\n  src p.png\n\nslide text/statement\n  point q\n";
        var first = Compile(text);
        Assert.Equal(0, Compile(text, first).LaidOut);

        Picture("p.png", 1600, 900, SKColors.Teal);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        var second = Compile(text, first);
        Assert.Equal(1, second.LaidOut);
    }
}
