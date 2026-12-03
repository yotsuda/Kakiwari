using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Kakiwari.Show;

/// <summary>
/// The state of a talk: the compiled deck, the slide on screen, the clock, a blanked screen. The two
/// windows only show it; every key in either window comes here. The deck file is watched, and an edit
/// is laid out again (from the previous compilation, so only the changed slides) without losing the place.
/// </summary>
public sealed class Presentation
{
    private readonly string _path;
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _reload;
    private readonly FileSystemWatcher _watcher;
    private string _typed = "";
    private readonly AudienceWindow _audience;
    private readonly PresenterWindow _presenter;
    private List<Monitors.Monitor> _monitors = Monitors.All();
    private bool _swapped;

    private readonly bool _windowed;

    /// <param name="windowed">Both windows as ordinary windows on the main monitor: for rehearsing, or trying it out.</param>
    public Presentation(string path, bool windowed = false)
    {
        _windowed = windowed;
        _path = Path.GetFullPath(path);
        Compilation = Compilation.Create(File.ReadAllText(_path), _path);

        _audience = new AudienceWindow(this);
        _presenter = new PresenterWindow(this);

        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => _presenter.UpdateClock();
        _tick.Start();

        // Editors save in bursts: wait for the file to settle before reading it.
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reload.Tick += (_, _) => { _reload.Stop(); Reload(); };
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(_path)!, Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        FileSystemEventHandler changed = (_, _) => Application.Current.Dispatcher.BeginInvoke(() => { _reload.Stop(); _reload.Start(); });
        _watcher.Changed += changed;
        _watcher.Created += changed;
        _watcher.Renamed += (s, e) => changed(s, e);
    }

    public Compilation Compilation { get; private set; }
    public int Index { get; private set; }
    /// <summary>The step shown of a slide marked <c>@build</c> (0 for any other).</summary>
    public int Step { get; private set; }
    /// <summary>How many steps the slide on screen has: 1 unless it is built.</summary>
    public int StepCount => Compilation.Slides.Count == 0 ? 1 : Math.Max(1, Compilation.Slides[Index].Steps.Count);
    public Blank Blank { get; private set; }
    public TimeSpan Elapsed => _clock.Elapsed;
    public bool Started => _clock.IsRunning || _clock.Elapsed > TimeSpan.Zero;
    public string Typed => _typed;
    public string FileName => Path.GetFileName(_path);

    public void Start()
    {
        _audience.Show();
        _presenter.Show();
        Place();
        Go(0);  // the first slide of the talk, which is not the first of the deck if that one is skipped
        _audience.Activate();
    }

    /// <summary>The audience on the second monitor and the presenter on the first; with one monitor, the audience alone (P swaps).</summary>
    private void Place()
    {
        if (_windowed)
        {
            _audience.WindowStyle = WindowStyle.SingleBorderWindow;
            _audience.ResizeMode = ResizeMode.CanResize;
            (_audience.Width, _audience.Height, _audience.Left, _audience.Top) = (960, 560, 40, 40);
            (_presenter.Width, _presenter.Height, _presenter.Left, _presenter.Top) = (1280, 760, 120, 120);
            return;
        }
        _monitors = Monitors.All();
        if (_monitors.Count >= 2)
        {
            var (audience, presenter) = _swapped ? (_monitors[0], _monitors[1]) : (_monitors[1], _monitors[0]);
            _presenter.Visibility = Visibility.Visible;
            Monitors.Fill(_audience, audience);
            Monitors.Fill(_presenter, presenter);
        }
        else
        {
            Monitors.Fill(_audience, _monitors[0]);
            Monitors.Fill(_presenter, _monitors[0]);
            (_swapped ? (Window)_audience : _presenter).Visibility = Visibility.Hidden;
            var shown = _swapped ? (Window)_presenter : _audience;
            shown.Visibility = Visibility.Visible;
            shown.Activate();
        }
    }

    /// <summary>Where the slide on screen stands in the talk (slides marked <c>@skip</c> are not in it), from 0.</summary>
    public int Page => Compilation.Slides.Take(Index).Count(s => !s.Skipped);

    /// <summary>The slides of the talk, as indexes into the deck: every slide but those marked <c>@skip</c>.</summary>
    public IReadOnlyList<int> Shown => Compilation.Slides.Where(s => !s.Skipped).Select(s => s.Index).ToList();

    /// <summary>The next slide of the talk after <paramref name="index"/>, or -1.</summary>
    public int NextShown(int index) => Shown.FirstOrDefault(i => i > index, -1);

    /// <param name="index">A slide of the deck; a skipped one gives way to the next slide of the talk (or the one before it).</param>
    /// <param name="step">The step to show; past the last means the last (going back onto a built slide shows it whole).</param>
    public void Go(int index, int step = 0)
    {
        var shown = Shown;
        if (shown.Count == 0) return;
        Index = shown.FirstOrDefault(i => i >= index, shown[^1]);
        Step = Math.Clamp(step, 0, StepCount - 1);
        Blank = Blank.None;
        if (!_clock.IsRunning && Page > 0) _clock.Start();  // the clock starts when the talk leaves the cover
        Refresh();
    }

    /// <summary>On: the next step of a built slide, else the next slide.</summary>
    public void Next()
    {
        if (Step + 1 < StepCount) Go(Index, Step + 1);
        else if (NextShown(Index) is var next and >= 0) Go(next);
    }

    /// <summary>Back: the step before, else the previous slide whole.</summary>
    public void Previous()
    {
        if (Step > 0) Go(Index, Step - 1);
        else if (Shown.LastOrDefault(i => i < Index, -1) is var previous and >= 0) Go(previous, int.MaxValue);
    }

    public void Refresh()
    {
        _audience.Render();
        _presenter.Render();
    }

    private void Reload()
    {
        try
        {
            Compilation = Compilation.Create(File.ReadAllText(_path), _path, Compilation);
            // Stay on the same slide; if it is gone or now skipped, on the next slide of the talk.
            var shown = Shown;
            if (shown.Count > 0) Index = shown.FirstOrDefault(i => i >= Index, shown[^1]);
            Step = Math.Clamp(Step, 0, StepCount - 1);
            Refresh();
        }
        catch (IOException)
        {
            _reload.Start(); // still being written: try again shortly
        }
    }

    /// <summary>Every key of both windows. Clickers send PageDown/PageUp (and sometimes B or a period for black).</summary>
    public void OnKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key >= Key.D0 && key <= Key.D9 || key >= Key.NumPad0 && key <= Key.NumPad9)
        {
            var digit = key >= Key.NumPad0 ? key - Key.NumPad0 : key - Key.D0;
            _typed += digit.ToString();
            _presenter.Render();
            e.Handled = true;
            return;
        }

        switch (key)
        {
            case Key.Enter when _typed.Length > 0:
                // The number is a page of the talk, as printed on the slides.
                var pages = Shown;
                if (pages.Count > 0) Go(pages[Math.Clamp(int.Parse(_typed) - 1, 0, pages.Count - 1)]);
                _typed = "";
                break;
            case Key.Right or Key.Down or Key.Space or Key.PageDown or Key.Enter or Key.N:
                Next();
                break;
            case Key.Left or Key.Up or Key.Back or Key.PageUp:
                Previous();
                break;
            case Key.Home:
                Go(0);
                break;
            case Key.End:
                if (Shown is [.., var last]) Go(last, int.MaxValue);
                break;
            case Key.B or Key.OemPeriod:
                Blank = Blank == Blank.Black ? Blank.None : Blank.Black;
                Refresh();
                break;
            case Key.W or Key.OemComma:
                Blank = Blank == Blank.White ? Blank.None : Blank.White;
                Refresh();
                break;
            case Key.T:
                _clock.Reset();
                _presenter.UpdateClock();
                break;
            case Key.P or Key.S:
                _swapped = !_swapped;
                Place();
                Refresh();
                break;
            case Key.Escape when _typed.Length > 0:
                _typed = "";
                _presenter.Render();
                break;
            case Key.Escape:
                Application.Current.Shutdown();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
