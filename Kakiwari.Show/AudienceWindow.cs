using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Kakiwari.Show;

/// <summary>The slide alone, filling a monitor: what the room sees.</summary>
public sealed class AudienceWindow : Window
{
    private readonly Presentation _talk;
    private readonly SlideView _view = new();

    public AudienceWindow(Presentation talk)
    {
        _talk = talk;
        Title = "Kakiwari";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Content = _view;
        Cursor = Cursors.None;
        KeyDown += (_, e) => _talk.OnKey(e);
        MouseLeftButtonUp += (_, _) => _talk.Next();
        MouseRightButtonUp += (_, _) => _talk.Previous();
        Closed += (_, _) => Application.Current.Shutdown();
    }

    public void Render()
    {
        var c = _talk.Compilation;
        _view.Show(c.Slides.Count > 0 ? c.Slides[_talk.Index] : null, c.Fonts, _talk.Blank, _talk.Step, c.Deck.Theme.Motion);
    }
}
