using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kakiwari.Show;

/// <summary>
/// The speaker's screen: the slide on screen, the next one, the notes in large type, and the time: how long
/// the talk has run and, from the brief's <c>time</c>, whether it is ahead of or behind its budget here.
/// </summary>
public sealed class PresenterWindow : Window
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0xEC, 0xE9, 0xE2));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x9A, 0x9F, 0xA7));
    private static readonly Brush Ahead = new SolidColorBrush(Color.FromRgb(0x7F, 0xC8, 0x8A));
    private static readonly Brush Behind = new SolidColorBrush(Color.FromRgb(0xF2, 0x8B, 0x6C));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xF2, 0xB1, 0x34));

    private readonly Presentation _talk;
    private readonly SlideView _current = new();
    private readonly SlideView _next = new();
    private readonly TextBlock _point = Text(30, Ink, bold: true);
    private readonly TextBlock _notes = Text(30, Ink);
    private readonly TextBlock _position = Text(28, Ink, bold: true);
    private readonly TextBlock _elapsed = Text(44, Ink, bold: true);
    private readonly TextBlock _pace = Text(24, Dim);
    private readonly TextBlock _clock = Text(24, Dim);
    private readonly TextBlock _status = Text(15, Dim);
    private readonly TextBlock _nextLabel = Text(20, Dim);
    private readonly Button _swap = ScreenButton();
    private readonly Button _move = ScreenButton();

    private static Button ScreenButton() => new()
    {
        Focusable = false,
        Padding = new Thickness(12, 6, 12, 6),
        FontSize = 16,
        Foreground = Ink,
        Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x37)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x4B)),
        VerticalAlignment = VerticalAlignment.Center,
        Cursor = System.Windows.Input.Cursors.Hand,
    };

    public PresenterWindow(Presentation talk)
    {
        _talk = talk;
        Title = "Kakiwari — presenter";
        Background = new SolidColorBrush(Color.FromRgb(0x17, 0x19, 0x1D));
        KeyDown += (_, e) => _talk.OnKey(e);
        Closed += (_, _) => Application.Current.Shutdown();

        var grid = new Grid { Margin = new Thickness(24) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Left: the slide on screen, and its point under it.
        var left = new DockPanel();
        DockPanel.SetDock(_point, Dock.Bottom);
        _point.Margin = new Thickness(0, 16, 0, 0);
        left.Children.Add(_point);
        left.Children.Add(Framed(_current));
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // Right: the next slide, small, then the notes.
        var right = new DockPanel();
        var next = new StackPanel();
        next.Children.Add(_nextLabel);
        next.Children.Add(new Border { Height = 0 });
        var nextFrame = Framed(_next);
        nextFrame.Height = 260;
        next.Children.Add(nextFrame);
        DockPanel.SetDock(next, Dock.Top);
        right.Children.Add(next);
        _notes.Margin = new Thickness(0, 24, 0, 0);
        right.Children.Add(new ScrollViewer { Content = _notes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        // Bottom: where the talk is and how it is going for time.
        var bar = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
        foreach (var (block, gap) in new[] { (_position, 32.0), (_elapsed, 24.0), (_pace, 32.0), (_clock, 32.0) })
        {
            block.Margin = new Thickness(0, 0, gap, 0);
            block.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(block);
        }
        // The screens: swap the slides and this window (S), and with three monitors or more, move the slides (M).
        // The buttons never take the keyboard's focus, so Space and Enter keep going on to the next slide.
        _swap.Click += (_, _) => _talk.SwapScreens();
        _move.Click += (_, _) => _talk.MoveSlides();
        foreach (var button in new[] { _move, _swap })
        {
            DockPanel.SetDock(button, Dock.Right);
            button.Margin = new Thickness(12, 0, 0, 0);
            bar.Children.Add(button);
        }
        _status.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_status, Dock.Right);
        bar.Children.Add(_status);
        Grid.SetRow(bar, 1);
        Grid.SetColumnSpan(bar, 3);
        grid.Children.Add(bar);

        Content = grid;
    }

    public void Render()
    {
        var c = _talk.Compilation;
        var count = c.Slides.Count;
        var i = _talk.Index;
        _current.Show(count > 0 ? c.Slides[i] : null, c.Fonts, _talk.Blank, _talk.Step, c.Deck.Theme.Motion);
        // What the next press shows: the next step of this slide, or the next slide's first.
        var moreSteps = _talk.Step + 1 < _talk.StepCount;
        if (moreSteps)
        {
            _next.Show(c.Slides[i], c.Fonts, step: _talk.Step + 1);
            _nextLabel.Text = $"{Ui.Next}  {Ui.Step(_talk.Step + 2, _talk.StepCount)}";
        }
        else
        {
            var next = _talk.NextShown(i);
            _next.Show(next >= 0 ? c.Slides[next] : null, c.Fonts, step: 0);
            _nextLabel.Text = next >= 0 ? $"{Ui.Next}  {_talk.Page + 2}. {Label(c, next)}" : $"{Ui.Next}  {(_talk.Ended ? Ui.Over : Ui.LastSlide)}";
        }

        _point.Text = count > 0 ? Label(c, i) : "";
        _notes.Text = count > 0 && c.Deck.Slides[i].Field("note") is { } note ? note.Plain : Ui.NoNotes;
        _notes.Foreground = count > 0 && c.Deck.Slides[i].Field("note") is not null ? Ink : Dim;
        _position.Text = _talk.Typed.Length > 0 ? $"→ {_talk.Typed}"
            : $"{_talk.Page + 1} / {c.Presented.Count}" + (_talk.StepCount > 1 ? $"  {Ui.Step(_talk.Step + 1, _talk.StepCount)}" : "");

        var errors = c.Diagnostics.Count(d => d.Severity == Severity.Error);
        var blank = _talk.Ended ? Ui.EndOfShow + "  " : _talk.Blank switch { Blank.Black => Ui.BlackScreen + "  ", Blank.White => Ui.WhiteScreen + "  ", _ => "" };
        _status.Text = blank + (errors > 0 ? Ui.Errors(errors) + "  " : "")
            + Ui.Keys;
        _status.Foreground = errors > 0 || _talk.Blank != Blank.None ? Warn : Dim;

        _swap.Content = _talk.MultiMonitor ? Ui.SwapScreens : _talk.PresenterInFront ? Ui.ShowSlides : Ui.ShowPresenter;
        _move.Visibility = _talk.CanMoveSlides ? Visibility.Visible : Visibility.Collapsed;
        if (_talk.SlidesMonitor is { } monitor) _move.Content = Ui.SlidesOn(monitor.Number, monitor.Bounds.Width, monitor.Bounds.Height);
        UpdateClock();
    }

    public void UpdateClock()
    {
        var elapsed = _talk.Elapsed;
        _elapsed.Text = _talk.Started ? $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}" : "00:00";
        _clock.Text = DateTime.Now.ToString("HH:mm");

        // The budget spread evenly over the slides: by slide i the talk should have used i/N of it.
        var c = _talk.Compilation;
        if (c.Deck.Minutes is { } minutes && c.Presented.Count > 1 && _talk.Started)
        {
            var due = TimeSpan.FromMinutes(minutes * _talk.Page / (double)(c.Presented.Count - 1));
            var drift = elapsed - due;
            var late = drift > TimeSpan.Zero;
            var abs = late ? drift : -drift;
            _pace.Text = Ui.Pace(minutes, late, abs);
            _pace.Foreground = late && abs > TimeSpan.FromSeconds(30) ? Behind : Ahead;
        }
        else
        {
            _pace.Text = c.Deck.Minutes is { } m ? Ui.PaceNotStarted(m) : "";
            _pace.Foreground = Dim;
        }
    }

    private static string Label(Compilation c, int i)
    {
        var s = c.Deck.Slides[i];
        var text = s.Kind.Name switch
        {
            "cover" => s.Field("point")?.Plain ?? c.Deck.Title,
            "divider" => s.Section?.Title,
            _ => s.Field("point")?.Plain,
        };
        return (text ?? s.Kind.Id).Replace('\n', ' ');
    }

    private static Border Framed(SlideView view) => new()
    {
        Child = view,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x4B)),
        BorderThickness = new Thickness(1),
        Background = Brushes.Black,
    };

    private static TextBlock Text(double size, Brush brush, bool bold = false) => new()
    {
        FontSize = size,
        Foreground = brush,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        FontFamily = new FontFamily("Noto Sans JP, Yu Gothic UI, Segoe UI"),
        TextWrapping = TextWrapping.Wrap,
    };
}
