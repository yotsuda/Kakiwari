using System.IO;
using System.Windows;

namespace Kakiwari.Show;

public static class Program
{
    /// <summary><c>kakiwari-show deck.kwr [slide] [--windowed]</c>: presents the deck, starting at the given slide (1 by default).</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0 || !File.Exists(args[0]))
        {
            MessageBox.Show(args.Length == 0 ? "Usage: kakiwari-show <deck.kwr> [slide]" : $"No deck at {args[0]}", "Kakiwari");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var talk = new Presentation(args[0], windowed: args.Contains("--windowed"));
        app.Startup += (_, _) =>
        {
            talk.Start();
            if (args.Skip(1).FirstOrDefault(a => int.TryParse(a, out _)) is { } slide) talk.Go(int.Parse(slide) - 1);
        };
        return app.Run();
    }
}
