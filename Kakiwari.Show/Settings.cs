using System.IO;

namespace Kakiwari.Show;

/// <summary>
/// Which monitor the slides and the presenter go on, remembered per set of monitors (the office desk, the
/// meeting room's projector), in <c>%LOCALAPPDATA%\Kakiwari\show-screens.txt</c>: one line per set, its
/// signature, then the display numbers of the slides and the presenter.
/// </summary>
internal static class Settings
{
    private static string File => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kakiwari", "show-screens.txt");

    public static (int Audience, int Presenter)? Load(string signature)
    {
        try
        {
            if (!System.IO.File.Exists(File)) return null;
            foreach (var line in System.IO.File.ReadLines(File))
            {
                var parts = line.Split('\t');
                if (parts.Length == 3 && parts[0] == signature && int.TryParse(parts[1], out var a) && int.TryParse(parts[2], out var p))
                    return (a, p);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public static void Save(string signature, int audience, int presenter)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            var lines = System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File).Where(l => !l.StartsWith(signature + "\t", StringComparison.Ordinal)).ToList() : [];
            lines.Add($"{signature}\t{audience}\t{presenter}");
            System.IO.File.WriteAllLines(File, lines.TakeLast(20));   // a few rooms are enough to remember
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
