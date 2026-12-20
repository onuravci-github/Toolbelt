using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Toolbelt;

/// <summary>
/// Notices a drag toward the dock edge without hooking the mouse: a light timer on a worker thread reads the button
/// state and the cursor position a few times a second, so no mouse movement anywhere ever waits for Toolbelt.
/// </summary>
public sealed class DragWatcher : IDisposable
{
    readonly Timer _timer;
    bool _pressed, _fired;
    int _downX, _downY;

    /// <summary>The strip near the dock edge (physical pixels) that counts as "near".</summary>
    public Int32Rect Zone;
    /// <summary>Pointer came near the edge while the button is held; arguments: where the button went down.</summary>
    public event Action<int, int> NearEdge;
    public event Action Released;

    public DragWatcher() { _timer = new Timer(_ => Tick(), null, 500, 60); }

    void Tick()
    {
        bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        if (!down)
        {
            if (_pressed && _fired) Application.Current?.Dispatcher.BeginInvoke(() => Released?.Invoke());
            _pressed = false;
            return;
        }
        GetCursorPos(out var p);
        if (!_pressed) { _pressed = true; _fired = false; _downX = p.X; _downY = p.Y; return; }
        if (_fired || Math.Abs(p.X - _downX) + Math.Abs(p.Y - _downY) < 20 || !Native.Contains(Zone, p.X, p.Y)) return;
        _fired = true;
        int dx = _downX, dy = _downY;
        Application.Current?.Dispatcher.BeginInvoke(() => NearEdge?.Invoke(dx, dy));
    }

    public void Dispose() => _timer.Dispose();

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
}

/// <summary>
/// While something is dragged near the dock edge: a thin invisible band at the very screen edge notices a file drag,
/// then the shelf tab slides out from under the dock. Only the band, the tab and the dock take a drop; everywhere
/// else the window is fully transparent, so drops meant for the windows underneath are never taken.
/// </summary>
public sealed class DropCatcher : Window
{
    readonly Border _zone, _band;
    const double BandDip = 20;
    public bool ZoneShown { get; private set; }
    readonly TranslateTransform _slide = new();
    readonly StackPanel _content;
    public event Action<string[]> FilesDropped;
    public event Action Entered, Exited;

    public DropCatcher()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent; // fully transparent: drags and clicks pass through
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000; Width = 10; Height = 10;
        AllowDrop = true;
        FontFamily = Ui.Font;

        var icon = Ui.Icon(Icons.Shelf, 20, Brushes.White, 2);
        icon.ToolTip = null;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        _zone = new Border
        {
            Width = 38, CornerRadius = new CornerRadius(12), Background = Ui.B("AccentGrad"), Opacity = 0,
            BorderBrush = Ui.Hex("#88FFFFFF"), BorderThickness = new Thickness(1.5),
            Child = _content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon } },
            RenderTransform = _slide,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = 0.6, Color = Color.FromRgb(0x8B, 0x6C, 0xFF) },
        };
        _band = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; // invisible, but it receives the drag
        Content = new Grid { Children = { _band, _zone } };

        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true);
        DragEnter += (_, e) => { e.Effects = Files(e.Data) != null ? DragDropEffects.Link | DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; if (e.Effects != DragDropEffects.None) Entered?.Invoke(); };
        DragOver += (_, e) => { e.Effects = Files(e.Data) != null ? DragDropEffects.Link | DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        DragLeave += (_, _) => Exited?.Invoke();
        Drop += (_, e) => { var f = Files(e.Data); e.Handled = true; if (f != null) FilesDropped?.Invoke(f); };
    }

    static string[] Files(IDataObject d) => d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 ? f : null;

    /// <summary>Covers the strip (physical pixels) along the dock edge; only the thin band at the edge is live.</summary>
    public void Arm(Int32Rect strip, DockEdge edge)
    {
        ZoneShown = false;
        _zone.BeginAnimation(OpacityProperty, null);
        _zone.Opacity = 0;
        _band.HorizontalAlignment = edge == DockEdge.Left ? HorizontalAlignment.Left : edge == DockEdge.Right ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        _band.VerticalAlignment = edge == DockEdge.Bottom ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        _band.Width = edge == DockEdge.Bottom ? double.NaN : BandDip;
        _band.Height = edge == DockEdge.Bottom ? BandDip : double.NaN;
        if (!IsVisible) Show();
        Native.PlacePhysical(this, strip);
    }

    /// <summary>
    /// Slides the target out from under the dock, level with the shelf button (all rectangles in physical pixels).
    /// The part under the rail stays hidden behind the dock, so the card looks attached to it.
    /// </summary>
    public void ShowZone(Int32Rect strip, Int32Rect rail, Int32Rect shelfButton, DockEdge edge, double scale)
    {
        double railX = (rail.X - strip.X) / scale, railY = (rail.Y - strip.Y) / scale, railW = rail.Width / scale, railH = rail.Height / scale;
        double bx = (shelfButton.X - strip.X) / scale + shelfButton.Width / scale / 2, by = (shelfButton.Y - strip.Y) / scale + shelfButton.Height / scale / 2;
        const double visible = 38, along = 136;
        double dx = 0, dy = 0;
        _zone.HorizontalAlignment = HorizontalAlignment.Left;
        _zone.VerticalAlignment = VerticalAlignment.Top;
        _content.Margin = new Thickness(0);
        switch (edge)
        {
            case DockEdge.Left:
                _zone.Width = visible + railW / 2; _zone.Height = along;
                _zone.Margin = new Thickness(railX + railW / 2, Math.Max(4, by - along / 2), 0, 0);
                _content.Margin = new Thickness(railW / 2, 0, 0, 0);
                dx = -visible; break;
            case DockEdge.Bottom:
                _zone.Width = along; _zone.Height = visible + railH / 2;
                _zone.Margin = new Thickness(Math.Max(4, bx - _zone.Width / 2), railY - visible, 0, 0);
                _content.Margin = new Thickness(0, 0, 0, railH / 2);
                dy = visible; break;
            default:
                _zone.Width = visible + railW / 2; _zone.Height = along;
                _zone.Margin = new Thickness(railX - visible, Math.Max(4, by - along / 2), 0, 0);
                _content.Margin = new Thickness(0, 0, railW / 2, 0);
                dx = visible; break;
        }
        if (ZoneShown) return;
        ZoneShown = true;
        var d = TimeSpan.FromMilliseconds(120);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _zone.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(60)));
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, d) { EasingFunction = ease });
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, d) { EasingFunction = ease });
        _back = (dx, dy);
    }

    (double X, double Y) _back;

    public void HideZone()
    {
        if (!ZoneShown) return;
        ZoneShown = false;
        var d = TimeSpan.FromMilliseconds(90);
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_back.X, d));
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_back.Y, d));
        _zone.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d) { BeginTime = TimeSpan.FromMilliseconds(40) });
    }

    public void Disarm()
    {
        ZoneShown = false;
        _zone.BeginAnimation(OpacityProperty, null);
        _zone.Opacity = 0;
        Hide();
    }
}
