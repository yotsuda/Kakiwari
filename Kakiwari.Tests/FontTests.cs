using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class FontTests
{
    [Fact]
    public void The_bundled_faces_are_found_and_used_first()
    {
        var families = FontSet.Bundled.Select(f => f.FamilyName).ToList();
        Assert.Contains("Noto Sans JP", families);
        Assert.Contains("Cascadia Mono", families);

        // The default set measures with the bundled files, not whatever the machine has installed.
        var fonts = FontSet.Default;
        Assert.Empty(fonts.Missing);
        Assert.Contains(fonts.Face(FaceKind.Regular), FontSet.Bundled);
        Assert.Contains(fonts.Face(FaceKind.Bold), FontSet.Bundled);
        Assert.Contains(fonts.Face(FaceKind.Mono), FontSet.Bundled);
        Assert.True(fonts.Face(FaceKind.Bold).FontStyle.Weight >= 600);
    }
}
