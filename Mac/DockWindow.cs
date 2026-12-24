using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>The small floating rail on the screen edge: the tools and the settings.</summary>
public sealed class DockWindow : Window
{
    const double Room = 10; // room for the shadow and the glow
    const double Short = 50;
    double Long => 40 * ToolList.Shown(_s).Count + 9 + 36 + 10; // the rail: its buttons, the line, the gear, its padding and border
    readonly Settings _s;
    readonly Border _rail;
    readonly StackPanel _stack;
    readonly Dictionary<string, ToolButton> _buttons = new();
    string _active;

    public event Action<string> ToolClicked;
    public event Action SettingsClicked, Moved, EscapePressed;
    public event Action<List<string>> FilesDropped;
    public event Action<ContextMenu> MenuOpening;

    public DockWindow(Settings s)
    {
        _s = s;
        Ui.Bare(this);
        ShowActivated = false;
        Title = AppPaths.Name;

        _stack = new StackPanel();
        _rail = new Border
        {
            Child = _stack, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(4), Margin = new Thickness(Room), BoxShadow = BoxShadows.Parse("0 2 8 0 #90000000"),
        };
        Content = _rail;
        Build();

        _rail.PointerPressed += Rail_Down;
        _rail.PointerMoved += Rail_Move;
        _rail.PointerReleased += Rail_Up;
        KeyDown += OnKey;
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragEnterHandler(this, OnDragOver);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) => ShelfHover(false));
        DragDrop.AddDropHandler(this, OnDrop);
    }

    bool Horizontal => _s.Edge == DockEdge.Bottom;

    public void Build()
    {
        _stack.Children.Clear();
        _stack.Orientation = Horizontal ? Orientation.Horizontal : Orientation.Vertical;
        Width = (Horizontal ? Long : Short) + Room * 2;
        Height = (Horizontal ? Short : Long) + Room * 2;
        var badges = _buttons.ToDictionary(b => b.Key, b => b.Value.Count);
        _buttons.Clear();
        int number = 1;
        foreach (var t in ToolList.Shown(_s))
        {
            var b = new ToolButton(t.Icon, Loc.T(t.Name), number++, _s.Edge);
            b.Click += () => ToolClicked?.Invoke(t.Key);
            _buttons[t.Key] = b;
            _stack.Children.Add(b);
            if (badges.TryGetValue(t.Key, out int n)) b.SetBadge(n);
        }
        _stack.Children.Add(new Border
        {
            Background = Ui.B("Line"), Width = Horizontal ? 1 : 22, Height = Horizontal ? 22 : 1, Margin = Horizontal ? new Thickness(4, 0) : new Thickness(0, 4),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        var gear = Ui.IconButton(Ui.GSettings, Loc.T("dock.settings"), () => SettingsClicked?.Invoke(), 32, 18, Ui.B("TextDim"));
        gear.CornerRadius = new CornerRadius(9);
        gear.Margin = new Thickness(2);
        ToolTip.SetPlacement(gear, TipSide(_s.Edge));
        _stack.Children.Add(gear);
        SetActive(_active);
    }

    static PlacementMode TipSide(DockEdge e) => e switch { DockEdge.Bottom => PlacementMode.Top, DockEdge.Left => PlacementMode.Right, _ => PlacementMode.Left };

    public void SetActive(string key)
    {
        _active = key;
        foreach (var kv in _buttons) kv.Value.SetActive(kv.Key == key);
        ShowNumbers();
    }

    /// <summary>The number keys are written on the tools while they work: the dock has the keyboard, or a tool is open (⌘ + number).</summary>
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

    public void SetBadge(string key, int count) { if (_buttons.TryGetValue(key, out var b)) b.SetBadge(count); }
    public void Flash(string key) { if (_buttons.TryGetValue(key, out var b)) b.Pulse(); }

    // ---------- placement ----------

    public PixelRect ScreenRect => new(Position, PixelSize.FromSize(new Size(Width, Height), DesktopScaling));

    PixelRect RectOf(Control c)
    {
        var p = c.TranslatePoint(default, this) ?? default;
        double k = DesktopScaling;
        return new PixelRect(Position.X + (int)(p.X * k), Position.Y + (int)(p.Y * k), Math.Max(1, (int)(c.Bounds.Width * k)), Math.Max(1, (int)(c.Bounds.Height * k)));
    }

    /// <summary>The visible rail on the screen.</summary>
    public PixelRect RailRect() => RectOf(_rail);
    /// <summary>A tool button on the screen.</summary>
    public PixelRect ButtonRect(string key) => _buttons.TryGetValue(key, out var b) ? RectOf(b) : RailRect();

    /// <summary>The dock's screen (0,0 = the main one).</summary>
    public MacNative.Monitor CurrentMonitor() => MacNative.MonitorAt(this, _s.AnchorX, _s.AnchorY);

    public void Place()
    {
        var mon = CurrentMonitor();
        int pw = (int)Math.Round(Width * mon.Scale), ph = (int)Math.Round(Height * mon.Scale);
        var (x, y) = Placement.Dock(_s.Edge, _s.EdgeOffset, mon.Work, pw, ph, Room, mon.Scale);
        Position = new PixelPoint(x, y);
    }

    // ---------- show / hide ----------

    public void ShowDock(bool activate)
    {
        if (!IsVisible)
        {
            Place();
            MacNative.Dress(this, 26);
            Show();
            MacNative.Dress(this, 26); // above the tool windows and the shelf tab
            Place();
        }
        if (!activate) return;
        // brought out with the shortcut it takes the focus, so 1, 2, 3… and Esc work
        Armed = true;
        MacNative.Front(this);
        Focus();
        foreach (var b in _buttons.Values) b.Pulse();
        ShowNumbers();
    }

    /// <summary>Brought out by the shortcut and listening for 1, 2, 3… / Esc.</summary>
    public bool Armed { get; private set; }
    public void Disarm() { Armed = false; ShowNumbers(); }
    public void HideDock() { if (IsVisible) Hide(); }

    // ---------- moving along the edge ----------

    PixelPoint? _grab;
    PixelPoint _from;
    bool _moving;

    PixelPoint At(PointerEventArgs e) => this.PointToScreen(e.GetPosition(this));

    void Rail_Down(object sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Ui.ControlClick(e)) return;
        _grab = At(e);
        _from = Position;
        _moving = false;
        e.Pointer.Capture(_rail);
    }

    void Rail_Move(object sender, PointerEventArgs e)
    {
        if (_grab == null) return;
        var d = At(e) - _grab.Value;
        if (!_moving && Math.Abs(d.X) + Math.Abs(d.Y) < 5) return;
        _moving = true;
        Position = _from + d;
    }

    void Rail_Up(object sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right || Ui.ControlClick(e)) { _grab = null; ShowMenu(); e.Handled = true; return; }
        if (_grab == null) return;
        _grab = null;
        e.Pointer.Capture(null);
        if (!_moving) return;
        // snap: nearest of left / right / bottom on the screen where it was dropped
        var r = ScreenRect;
        var w = MacNative.MonitorAt(this, r.X + r.Width / 2, r.Y + r.Height / 2).Work;
        var (edge, offset) = Placement.Snap(r, w);
        _s.AnchorX = w.X + w.Width / 2; _s.AnchorY = w.Y + w.Height / 2;
        MoveTo(edge, offset);
    }

    public void SetEdge(DockEdge e) => MoveTo(e, 0.5);

    void MoveTo(DockEdge edge, double offset)
    {
        bool rebuild = edge != _s.Edge;
        _s.Edge = edge;
        _s.EdgeOffset = offset;
        if (rebuild) Build();
        UpdateLayout();
        Place();
        _s.Save();
        Moved?.Invoke();
    }

    void ShowMenu()
    {
        var m = Ui.Menu();
        MenuOpening?.Invoke(m);
        m.Show(_rail, PlacementMode.Pointer);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        // the shortcut's ⌃⌥ may still be down: they don't matter here
        if (ToolList.AtNumber(_s, Digit(e)) is { } key) { ToolClicked?.Invoke(key); e.Handled = true; }
        else if (e.Key == Key.OemComma && e.KeyModifiers == Ui.Cmd) { SettingsClicked?.Invoke(); e.Handled = true; }
        else if (e.Key == Key.Escape) { EscapePressed?.Invoke(); e.Handled = true; }
    }

    /// <summary>The number of a digit key by its place (digits need Shift on some keyboards), or 0.</summary>
    public static int Digit(KeyEventArgs e)
    {
        var k = e.PhysicalKey;
        return k is >= PhysicalKey.Digit1 and <= PhysicalKey.Digit9 ? k - PhysicalKey.Digit1 + 1 : k is >= PhysicalKey.NumPad1 and <= PhysicalKey.NumPad9 ? k - PhysicalKey.NumPad1 + 1 : 0;
    }

    // ---------- drag and drop onto the dock → shelf ----------

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = _buttons.ContainsKey("shelf") && !App.Current.ShelfDragging && ToolView.HasFiles(e.DataTransfer);
        e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None;
        ShelfHover(files);
        e.Handled = true;
    }

    void ShelfHover(bool on) { if (_buttons.TryGetValue("shelf", out var b)) b.SetDropHover(on); }

    void OnDrop(object sender, DragEventArgs e)
    {
        ShelfHover(false);
        if (_buttons.ContainsKey("shelf") && !App.Current.ShelfDragging && ToolView.DroppedFiles(e.DataTransfer) is { Count: > 0 } f) FilesDropped?.Invoke(f);
        e.Handled = true;
    }

    /// <summary>One tool icon on the rail.</summary>
    sealed class ToolButton : Panel
    {
        readonly Border _tile, _badge, _num;
        readonly Control _icon, _iconActive;
        readonly Avalonia.Controls.Shapes.Path _pointer;
        readonly TextBlock _badgeText;
        bool _active, _hover, _drop;
        public int Count { get; private set; }
        public event Action Click;

        public ToolButton(string icon, string name, int number, DockEdge edge)
        {
            Width = 40; Height = 40;
            Background = Brushes.Transparent;
            ToolTip.SetTip(this, name);
            ToolTip.SetPlacement(this, TipSide(edge));

            // a small arrow toward the open tool window
            string arrow = edge switch { DockEdge.Left => "M0,0 L6,5 L0,10 Z", DockEdge.Bottom => "M0,6 L5,0 L10,6 Z", _ => "M6,0 L0,5 L6,10 Z" };
            _pointer = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(arrow), Fill = Ui.B("Accent"), IsVisible = false,
                HorizontalAlignment = edge switch { DockEdge.Left => HorizontalAlignment.Right, DockEdge.Bottom => HorizontalAlignment.Center, _ => HorizontalAlignment.Left },
                VerticalAlignment = edge == DockEdge.Bottom ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = edge switch { DockEdge.Left => new Thickness(0, 0, -10, 0), DockEdge.Bottom => new Thickness(0, -10, 0, 0), _ => new Thickness(-10, 0, 0, 0) },
            };
            _icon = Ui.Icon(icon, 18, Ui.Hex("#BDB2F0"), 1.9);
            _iconActive = Ui.Icon(icon, 18, Brushes.White, 2.1);
            _tile = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Child = new Panel { Children = { _icon, _iconActive } },
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = TransformOperations.Parse("scale(1)"),
            };
            _badgeText = Ui.Text("", 11, Brushes.White, FontWeight.Bold);
            _badgeText.HorizontalAlignment = HorizontalAlignment.Center;
            _badge = new Border
            {
                Child = _badgeText, MinWidth = 17, Height = 17, CornerRadius = new CornerRadius(8.5), Background = Ui.Hex("#E03A5C"), Padding = new Thickness(4, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false,
            };
            Children.Add(_pointer); Children.Add(_tile); Children.Add(_badge);
            var n = Ui.Text(number.ToString(), 11, Ui.B("Lavender"), FontWeight.Bold);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            _num = new Border
            {
                Child = n, Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, IsHitTestVisible = false,
            };
            Children.Add(_num);
            PointerEntered += (_, _) => { _hover = true; Paint(); };
            PointerExited += (_, _) => { _hover = false; Paint(); };
            Ui.OnClick(this, _ => Click?.Invoke());
            Paint();
        }

        public void SetActive(bool on) { _active = on; Paint(); }
        public void ShowNumber(bool on) => _num.IsVisible = on;
        public void SetDropHover(bool on) { _drop = on; Paint(); }
        public void SetBadge(int n) { Count = n; _badge.IsVisible = n > 0; _badgeText.Text = n > 99 ? "99+" : n.ToString(); }

        public void Pulse()
        {
            _tile.Transitions = null;
            _tile.RenderTransform = TransformOperations.Parse("scale(1.18)");
            Dispatcher.UIThread.Post(() =>
            {
                _tile.Transitions = new Transitions { new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new BackEaseOut() } };
                _tile.RenderTransform = TransformOperations.Parse("scale(1)");
            }, DispatcherPriority.Background);
        }

        void Paint()
        {
            bool lit = _active || _drop;
            _tile.Background = lit ? Ui.B("AccentGrad") : _hover ? Ui.B("CardHover") : Brushes.Transparent;
            _tile.BoxShadow = lit ? BoxShadows.Parse("0 0 12 0 #B08B6CFF") : default;
            _icon.IsVisible = !lit;
            _iconActive.IsVisible = lit;
            _pointer.IsVisible = _active;
        }
    }
}
