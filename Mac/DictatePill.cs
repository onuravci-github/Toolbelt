using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>The small bar at the bottom of the screen while speaking: level, time, done and cancel. It never takes the focus, so the text goes where the user was.</summary>
public sealed class DictatePill : Window
{
    const int Bars = 14;
    const double Room = 16;
    readonly Dictation _d;
    readonly Border _card;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly double[] _levels = new double[Bars];
    readonly List<Border> _bars = new();
    MacNative.Monitor? _mon;
    Ellipse _dot;
    TextBlock _time;
    DispatcherTimer _away;

    public event Action Done, Cancelled;

    public DictatePill(Dictation d)
    {
        _d = d;
        Ui.Bare(this);
        ShowActivated = false;
        Title = Loc.T("tool.dictate");
        Width = 420; Height = 48 + Room * 2;
        Content = _card = new Border
        {
            Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24), Height = 48,
            Padding = new Thickness(16, 0, 7, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BoxShadow = BoxShadows.Parse("0 3 12 0 #A0000000"),
        };
        _tick.Tick += (_, _) => Tick();
        Closed += (_, _) => { _tick.Stop(); _away?.Stop(); };
        Paint();
    }

    public void Appear()
    {
        Opacity = 0;
        MacNative.Dress(this, 25);
        Show();
        MacNative.Dress(this, 25);
        Fit();
        Opacity = 1;
    }

    /// <summary>As wide as its content, in the middle above the Dock.</summary>
    void Fit()
    {
        if (!IsVisible) return;
        _card.Measure(new Size(800, 100));
        Width = Math.Ceiling(_card.DesiredSize.Width) + Room * 2;
        if (_mon == null) { var (x, y) = MacNative.CursorPos(); _mon = MacNative.MonitorAt(this, x, y); }
        var m = _mon.Value;
        Position = new PixelPoint(m.Work.X + (m.Work.Width - (int)(Width * m.Scale)) / 2, m.Work.Bottom - (int)((Height + 8) * m.Scale));
    }

    /// <summary>Follows what the dictation is doing.</summary>
    public void Paint()
    {
        _bars.Clear();
        _time = null; _dot = null;
        _tick.Stop();
        if (_d.Now == Dictation.Step.Recording)
        {
            _dot = new Ellipse { Width = 10, Height = 10, Fill = Ui.B("Danger"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 11, 0) };
            var level = Ui.Row(2.5);
            for (int i = 0; i < Bars; i++) { var b = new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.B("Lavender"), VerticalAlignment = VerticalAlignment.Center }; _bars.Add(b); level.Children.Add(b); }
            level.Height = 24;
            _time = Ui.Text("0:00", 13, Ui.B("TextDim"));
            _time.MinWidth = 36; _time.Margin = new Thickness(11, 0, 10, 0);
            var done = Ui.Button(Loc.T("dictate.done"), () => Done?.Invoke(), Ui.GCheck, accent: true, tip: App.Current.DictateHotkeyName, height: 34);
            done.CornerRadius = new CornerRadius(17);
            _card.Child = Ui.Row(0, _dot, level, _time, done, CancelButton());
            _tick.Start();
            Tick();
        }
        else Say(Loc.T(_d.Now == Dictation.Step.Writing ? "dictate.writing" : "dictate.starting"), CancelButton());
        Fit();
    }

    Border CancelButton()
    {
        var x = Ui.IconButton(Ui.GClose, Loc.T("dictate.cancel"), () => Cancelled?.Invoke(), 34, 14);
        x.CornerRadius = new CornerRadius(17); x.Margin = new Thickness(4, 0, 0, 0);
        return x;
    }

    void Say(string text, Control after)
    {
        var icon = Ui.Icon(Icons.Mic, 17, Ui.B("Lavender"), 1.9);
        icon.Margin = new Thickness(0, 0, 10, 0);
        var t = Ui.Text(text, 14);
        t.Margin = new Thickness(0, 0, 9, 1);
        _card.Child = Ui.Row(0, icon, t, after ?? new Panel());
    }

    /// <summary>A last word (nothing was heard, the text is on the clipboard…), then the bar goes away by itself.</summary>
    public void Last(string text, bool button = false)
    {
        _tick.Stop();
        Border b = null;
        if (button) { b = Ui.Button(Loc.T("dictate.micSettings"), () => { MacNative.OpenPrivacy("Privacy_Microphone"); Close(); }, accent: true, height: 34); b.CornerRadius = new CornerRadius(17); }
        Say(text, b);
        Fit();
        _away = new DispatcherTimer { Interval = TimeSpan.FromSeconds(button ? 8 : 3.2) };
        _away.Tick += (_, _) => { if (!IsPointerOver) Close(); };
        _away.Start();
    }

    void Tick()
    {
        if (_time == null) return;
        Array.Copy(_levels, 1, _levels, 0, Bars - 1);
        _levels[^1] = _d.Level;
        for (int i = 0; i < Bars; i++) _bars[i].Height = 3 + 21 * _levels[i];
        var t = DateTime.Now - _d.Since;
        _dot.Opacity = 0.67 + 0.33 * Math.Cos(t.TotalSeconds * 4.5);
        _time.Text = $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        if (t > Dictation.Longest) Done?.Invoke();
    }
}
