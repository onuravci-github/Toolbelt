using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Toolbelt;

/// <summary>The small bar at the bottom of the screen while speaking: level, time, done and cancel. It never takes the focus, so the text goes where the user was.</summary>
public sealed class DictatePill : Window
{
    const int Bars = 14;
    readonly Dictation _d;
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Height = 34 };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly double[] _levels = new double[Bars];
    readonly List<Border> _bars = new();
    TextBlock _time;
    DispatcherTimer _away;

    public event Action Done, Cancelled;

    public DictatePill(Dictation d)
    {
        _d = d;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;
        Title = Loc.T("tool.dictate");
        FontFamily = Ui.Font;
        Content = new Border
        {
            Child = _row, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(23),
            Padding = new Thickness(16, 5, 6, 5), Margin = new Thickness(16),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true);
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => Place();
        _tick.Tick += (_, _) => Tick();
        Closed += (_, _) => { _tick.Stop(); _away?.Stop(); };
        Paint();
    }

    void Place()
    {
        if (!IsLoaded) return;
        _mon ??= Native.MonitorAtCursor();
        var m = _mon.Value;
        Native.MovePhysical(this, m.Work.X + (m.Work.Width - (int)(ActualWidth * m.Scale)) / 2, m.Work.Y + m.Work.Height - (int)((ActualHeight + 14) * m.Scale));
    }
    Native.Monitor? _mon;

    /// <summary>Follows what the dictation is doing.</summary>
    public void Paint()
    {
        _row.Children.Clear();
        _bars.Clear();
        _time = null;
        _tick.Stop();
        if (_d.Now == Dictation.Step.Recording)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Ui.B("Danger"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 11, 0) };
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            _row.Children.Add(dot);
            for (int i = 0; i < Bars; i++)
            {
                var b = new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.B("Lavender"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2.5, 0) };
                _bars.Add(b);
                _row.Children.Add(b);
            }
            _time = Ui.Text("0:00", 12.5, Ui.B("TextDim"));
            _time.MinWidth = 34;
            _time.Margin = new Thickness(9, 0, 10, 0);
            _row.Children.Add(_time);
            var done = Ui.Button(Loc.T("dictate.done"), () => Done?.Invoke(), Ui.GCheck, accent: true, tip: App.Current.DictateHotkeyName, height: 30);
            done.CornerRadius = new CornerRadius(15);
            _row.Children.Add(done);
            _row.Children.Add(Cancel());
            _tick.Start();
            Tick();
        }
        else if (_d.Now == Dictation.Step.Writing) Say(Loc.T("dictate.writing"), Icons.Mic, cancel: true);
        else Say(Loc.T("dictate.starting"), Icons.Mic, cancel: true);
    }

    Border Cancel()
    {
        var x = Ui.IconButton(Ui.GClose, Loc.T("dictate.cancel"), () => Cancelled?.Invoke(), 30, 10);
        x.CornerRadius = new CornerRadius(15);
        x.Margin = new Thickness(4, 0, 0, 0);
        return x;
    }

    void Say(string text, string icon, bool cancel)
    {
        var i = Ui.Icon(icon, 16, Ui.B("Lavender"), 1.9);
        i.Margin = new Thickness(0, 0, 10, 0);
        _row.Children.Add(i);
        var t = Ui.Text(text, 13);
        t.Margin = new Thickness(0, 0, cancel ? 8 : 12, 1);
        _row.Children.Add(t);
        if (cancel) _row.Children.Add(Cancel());
    }

    /// <summary>A last word (nothing was heard, the text is on the clipboard…), then the bar goes away by itself.</summary>
    public void Last(string text, bool button = false)
    {
        _row.Children.Clear();
        _tick.Stop();
        Say(text, Icons.Mic, cancel: false);
        if (button)
        {
            var b = Ui.Button(Loc.T("dictate.micSettings"), () => { Notice.Open("ms-settings:privacy-microphone"); Close(); }, accent: true, height: 30);
            b.CornerRadius = new CornerRadius(15);
            _row.Children.Add(b);
        }
        _away = new DispatcherTimer { Interval = TimeSpan.FromSeconds(button ? 8 : 3.2) };
        _away.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        _away.Start();
    }

    void Tick()
    {
        if (_time == null) return;
        Array.Copy(_levels, 1, _levels, 0, Bars - 1);
        _levels[^1] = _d.Level;
        for (int i = 0; i < Bars; i++) _bars[i].Height = 3 + 19 * _levels[i];
        var t = DateTime.Now - _d.Since;
        _time.Text = $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        if (t > Dictation.Longest) Done?.Invoke();
    }
}
