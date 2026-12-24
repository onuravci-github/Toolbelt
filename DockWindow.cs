using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Toolbelt;

/// <summary>The small floating rail on the screen edge: the tools and the settings gear. It never takes focus by a click.</summary>
public sealed class DockWindow : Window
{
    const double Margin0 = 10; // room for the shadow and the glow
    readonly Settings _s;
    readonly Border _rail;
    readonly StackPanel _stack;
    readonly TranslateTransform _slide = new();
    readonly Dictionary<string, ToolButton> _buttons = new();
    string _active;
    bool _shown;

    public event Action<string> ToolClicked;
    public event Action SettingsClicked;
    public event Action<string[]> FilesDropped;
    public event Action<ContextMenu> MenuOpening;
    public event Action Moved;

    public DockWindow(Settings s)
    {
        _s = s;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;
        Title = AppPaths.Name;
        AllowDrop = true;
        FontFamily = Ui.Font;

        _stack = new StackPanel();
        _rail = new Border
        {
            Child = _stack,
            Background = Ui.B("PanelBg"),
            BorderBrush = Ui.B("BorderGrad"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(4),
            Margin = new Thickness(Margin0),
            RenderTransform = _slide,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.5, Color = Colors.Black },
        };
        Content = _rail;
        Build();

        SourceInitialized += (_, _) => { Native.MakeToolWindow(this, noActivate: true); Native.AllowTinyWindow(this); };
        Loaded += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, System.Windows.Threading.DispatcherPriority.Background);
        _rail.MouseLeftButtonDown += Rail_MouseDown;
        _rail.MouseRightButtonUp += (_, e) => { ShowMenu(); e.Handled = true; };
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => ShelfHover(false);
        Drop += OnDrop;
        KeyDown += OnKeyDown;
        // shown with the shortcut and nothing opened: clicking elsewhere puts it away again
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => Deactivate?.Invoke(), System.Windows.Threading.DispatcherPriority.Background);
    }

    bool Horizontal => _s.Edge == DockEdge.Bottom;

    public void Build()
    {
        _stack.Children.Clear();
        var badges = _buttons.ToDictionary(b => b.Key, b => b.Value.Count);
        _buttons.Clear();
        _stack.Orientation = Horizontal ? Orientation.Horizontal : Orientation.Vertical;
        _rail.HorizontalAlignment = _s.Edge switch { DockEdge.Left => HorizontalAlignment.Left, DockEdge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        _rail.VerticalAlignment = _s.Edge == DockEdge.Bottom ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        int n = 1;
        foreach (var t in ToolList.Shown(_s))
        {
            var b = new ToolButton(t.Key, t.Icon, Loc.T(t.Name), n++, _s.Edge);
            b.Click += () => ToolClicked?.Invoke(t.Key);
            _buttons[t.Key] = b;
            _stack.Children.Add(b);
            if (badges.TryGetValue(t.Key, out int count)) b.SetBadge(count);
        }
        _stack.Children.Add(new Border
        {
            Background = Ui.B("Line"),
            Width = Horizontal ? 1 : 22, Height = Horizontal ? 22 : 1,
            Margin = Horizontal ? new Thickness(4, 0, 4, 0) : new Thickness(0, 4, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        var gear = Ui.IconButton(Ui.GSettings, Loc.T("dock.settings"), () => SettingsClicked?.Invoke(), 32, 12, Ui.B("TextDim"));
        gear.CornerRadius = new CornerRadius(9);
        gear.HorizontalAlignment = HorizontalAlignment.Center;
        gear.VerticalAlignment = VerticalAlignment.Center;
        gear.Margin = new Thickness(2);
        _stack.Children.Add(gear);
        SetActive(_active);
    }

    public void SetActive(string key)
    {
        _active = key;
        foreach (var kv in _buttons) kv.Value.SetActive(kv.Key == key);
        ShowNumbers();
    }

    /// <summary>The number keys are written on the tools while they work: the dock has the keyboard, or a tool is open (Alt + number).</summary>
    void ShowNumbers()
    {
        bool on = _s.DockKeys && (Armed || _active != null);
        foreach (var b in _buttons.Values) b.ShowNumber(on);
    }

    /// <summary>Tools were shown or hidden, or the number keys switched on or off.</summary>
    public void Refresh()
    {
        Build();
        UpdateLayout();
        Place();
        Moved?.Invoke();
    }

    public void SetBadge(string key, int count)
    {
        if (_buttons.TryGetValue(key, out var b)) b.SetBadge(count);
    }

    public void Flash(string key)
    {
        if (_buttons.TryGetValue(key, out var b)) b.Pulse();
    }

    public event Action Deactivate;

    // ---------- placement ----------

    /// <summary>The rectangle of the visible rail in physical pixels.</summary>
    public Int32Rect RailRect()
    {
        double sc = Scale();
        var p = _rail.PointToScreen(new Point(0, 0));
        return new Int32Rect((int)p.X, (int)p.Y, Math.Max(1, (int)(_rail.ActualWidth * sc)), Math.Max(1, (int)(_rail.ActualHeight * sc)));
    }

    /// <summary>A tool button's rectangle in physical pixels.</summary>
    public Int32Rect ButtonRect(string key)
    {
        if (!_buttons.TryGetValue(key, out var b) || !b.IsLoaded) return RailRect();
        double sc = Scale();
        var p = b.PointToScreen(new Point(0, 0));
        return new Int32Rect((int)p.X, (int)p.Y, (int)(b.ActualWidth * sc), (int)(b.ActualHeight * sc));
    }

    double Scale() => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

    public Native.Monitor CurrentMonitor() => Native.MonitorAt(_s.AnchorX, _s.AnchorY);

    public void Place()
    {
        if (!IsLoaded) return;
        var mon = CurrentMonitor();
        var w = mon.Work;
        double sc = Scale();
        int pw = (int)Math.Round(ActualWidth * sc), ph = (int)Math.Round(ActualHeight * sc);
        var (x, y) = Placement.Dock(_s.Edge, _s.EdgeOffset, w, pw, ph, Margin0, sc);
        Native.MovePhysical(this, x, y);
    }

    // ---------- show / hide ----------

    public void ShowDock(bool activate)
    {
        if (!IsVisible) { Show(); _shown = false; }
        if (!_shown)
        {
            _shown = true;
            Place();
            var (dx, dy) = _s.Edge switch { DockEdge.Left => (-30.0, 0.0), DockEdge.Bottom => (0.0, 30.0), _ => (30.0, 0.0) };
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, TimeSpan.FromMilliseconds(40)) { EasingFunction = ease });
            _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(40)) { EasingFunction = ease });
            _rail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(30)));
        }
        if (activate)
        {
            // normally the dock never takes the focus; brought out with the shortcut it does, so 1, 2, 3… and Esc work
            Armed = true;
            Native.SetNoActivate(this, false);
            Activate(); Native.ForceForeground(this); Focus();
            foreach (var b in _buttons.Values) b.Pulse();
            ShowNumbers();
        }
    }

    /// <summary>Brought out by the shortcut and listening for 1, 2, 3… / Esc.</summary>
    public bool Armed { get; private set; }

    public void Disarm()
    {
        if (!Armed) return;
        Armed = false;
        Native.SetNoActivate(this, true);
        ShowNumbers();
    }

    /// <summary>Slides back into the edge, then hides.</summary>
    public void HideDock(bool animate = true)
    {
        if (!_shown || !IsVisible || !animate) { _shown = false; Hide(); return; }
        _shown = false;
        var (dx, dy) = _s.Edge switch { DockEdge.Left => (-24.0, 0.0), DockEdge.Bottom => (0.0, 24.0), _ => (24.0, 0.0) };
        var d = TimeSpan.FromMilliseconds(35);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(0, d) { EasingFunction = ease };
        fade.Completed += (_, _) => { if (!_shown) Hide(); };
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, d) { EasingFunction = ease });
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, d) { EasingFunction = ease });
        _rail.BeginAnimation(OpacityProperty, fade);
    }

    // ---------- moving along the edge ----------

    void Rail_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        try { DragMove(); } catch { return; }
        // snap: nearest of left / right / bottom on the monitor where it was dropped
        var r = Native.WindowRect(this);
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        var mon = Native.MonitorAt(cx, cy);
        var w = mon.Work;
        var (edge, offset) = Placement.Snap(r, w);
        _s.AnchorX = w.X + w.Width / 2; _s.AnchorY = w.Y + w.Height / 2;
        _s.EdgeOffset = offset;
        bool rebuilt = edge != _s.Edge;
        _s.Edge = edge;
        if (rebuilt) Build();
        UpdateLayout();
        Place();
        _s.Save();
        Moved?.Invoke();
    }

    public void SetEdge(DockEdge e)
    {
        _s.Edge = e;
        _s.EdgeOffset = 0.5;
        Build();
        UpdateLayout();
        Place();
        _s.Save();
        Moved?.Invoke();
    }

    void ShowMenu()
    {
        var m = new ContextMenu { PlacementTarget = _rail };
        MenuOpening?.Invoke(m);
        m.IsOpen = true;
    }

    // ---------- keyboard ----------

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        // Alt may still be down from Alt+Q: Alt+1 is the same as 1
        if (ToolList.AtNumber(_s, Digit(e)) is { } key) { ToolClicked?.Invoke(key); e.Handled = true; }
        else if (e.Key == Key.Escape) { EscapePressed?.Invoke(); e.Handled = true; }
    }

    /// <summary>The number of a digit key (also with Alt held, also on the number pad), or 0.</summary>
    public static int Digit(KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        return k is >= Key.D1 and <= Key.D9 ? k - Key.D0 : k is >= Key.NumPad1 and <= Key.NumPad9 ? k - Key.NumPad0 : 0;
    }

    public event Action EscapePressed;

    // ---------- drag and drop onto the dock → shelf ----------

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = _buttons.ContainsKey("shelf") && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Link | DragDropEffects.Copy : DragDropEffects.None;
        ShelfHover(files);
        e.Handled = true;
    }

    void ShelfHover(bool on) { if (_buttons.TryGetValue("shelf", out var b)) b.SetDropHover(on); }

    void OnDrop(object sender, DragEventArgs e)
    {
        ShelfHover(false);
        if (_buttons.ContainsKey("shelf") && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) FilesDropped?.Invoke(f);
        e.Handled = true;
    }

    /// <summary>One tool icon on the rail.</summary>
    sealed class ToolButton : Grid
    {
        readonly Border _tile;
        readonly FrameworkElement _icon, _iconActive;
        readonly System.Windows.Shapes.Path _pointer;
        readonly Border _badge, _num;
        readonly TextBlock _badgeText;
        bool _active, _hover, _drop;
        public int Count { get; private set; }
        public event Action Click;

        public ToolButton(string key, string icon, string name, int number, DockEdge edge)
        {
            Width = 40; Height = 40;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;
            ToolTip = name;
            ToolTipService.SetPlacement(this, edge == DockEdge.Bottom ? System.Windows.Controls.Primitives.PlacementMode.Top
                : edge == DockEdge.Left ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left);

            _pointer = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L6,5 L0,10 Z"), Fill = Ui.B("Accent"), Visibility = Visibility.Hidden,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            switch (edge)
            {
                case DockEdge.Left:
                    _pointer.HorizontalAlignment = HorizontalAlignment.Right; _pointer.VerticalAlignment = VerticalAlignment.Center;
                    _pointer.Margin = new Thickness(0, 0, -10, 0); break;
                case DockEdge.Bottom:
                    _pointer.HorizontalAlignment = HorizontalAlignment.Center; _pointer.VerticalAlignment = VerticalAlignment.Top;
                    _pointer.Margin = new Thickness(0, -10, 0, 0); _pointer.RenderTransform = new RotateTransform(-90); break;
                default:
                    _pointer.HorizontalAlignment = HorizontalAlignment.Left; _pointer.VerticalAlignment = VerticalAlignment.Center;
                    _pointer.Margin = new Thickness(-10, 0, 0, 0); _pointer.RenderTransform = new RotateTransform(180); break;
            }

            _icon = Ui.Icon(icon, 18, Ui.Hex("#BDB2F0"), 1.9);
            _iconActive = Ui.Icon(icon, 18, Brushes.White, 2.1);
            _iconActive.Visibility = Visibility.Collapsed;
            _tile = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(10),
                Child = new Grid { Children = { _icon, _iconActive } },
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
            };
            _badgeText = Ui.Text("", 8.5, Brushes.White, FontWeights.Bold);
            _badgeText.HorizontalAlignment = HorizontalAlignment.Center;
            _badge = new Border
            {
                Child = _badgeText, MinWidth = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Ui.B("Danger"),
                Padding = new Thickness(3, 0, 3, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 0, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
            };
            var nt = Ui.Text(number.ToString(), 9, Ui.B("Lavender"), FontWeights.Bold);
            nt.HorizontalAlignment = HorizontalAlignment.Center;
            _num = new Border
            {
                Child = nt, Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = Ui.B("Bg0"),
                BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 0),
                Visibility = Visibility.Collapsed, IsHitTestVisible = false,
            };
            Children.Add(_pointer);
            Children.Add(_tile);
            Children.Add(_badge);
            Children.Add(_num);

            MouseEnter += (_, _) => { _hover = true; Paint(); };
            MouseLeave += (_, _) => { _hover = false; Paint(); };
            MouseLeftButtonDown += (_, e) => e.Handled = true; // don't start dragging the rail
            MouseLeftButtonUp += (_, e) => { e.Handled = true; Click?.Invoke(); };
            Paint();
        }

        public void SetActive(bool on) { _active = on; Paint(); }
        public void ShowNumber(bool on) => _num.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        public void SetDropHover(bool on) { _drop = on; Paint(); }

        public void SetBadge(int n)
        {
            Count = n;
            _badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            _badgeText.Text = n > 99 ? "99+" : n.ToString();
        }

        public void Pulse()
        {
            var st = (ScaleTransform)_tile.RenderTransform;
            var a = new DoubleAnimation(1.18, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 4 } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        void Paint()
        {
            bool lit = _active || _drop;
            _tile.Background = lit ? Ui.B("AccentGrad") : _hover ? Ui.B("CardHover") : Brushes.Transparent;
            _tile.Effect = lit ? new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.7, Color = Color.FromRgb(0x8B, 0x6C, 0xFF) } : null;
            _icon.Visibility = lit ? Visibility.Collapsed : Visibility.Visible;
            _iconActive.Visibility = lit ? Visibility.Visible : Visibility.Collapsed;
            _pointer.Visibility = _active ? Visibility.Visible : Visibility.Hidden;
        }
    }
}
