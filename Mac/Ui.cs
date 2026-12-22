using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>The line height of every text: room for the dots of Ö, Ü and İ, and text in the middle of its button.</summary>
public sealed class LineRoom : Avalonia.Data.Converters.IValueConverter
{
    public static readonly LineRoom I = new();
    public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is double size ? Math.Round(size * 1.38) : double.NaN;
    public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Small building blocks for the code-built Mac screens, the same ones the Windows app has.</summary>
public static partial class Ui
{
    public const string GBack = "\uE72B", GDownload = "\uE896";
    public static readonly FontFamily Mono = new("Menlo, Cascadia Mono, Consolas, monospace");

    public static IBrush B(string key) => Application.Current.TryGetResource(key, null, out var v) && v is IBrush b ? b : Brushes.White;
    public static IBrush Hex(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    /// <summary>⌘ on a Mac; Ctrl in the development preview on other systems.</summary>
    public static KeyModifiers Cmd => MacNative.Mac ? KeyModifiers.Meta : KeyModifiers.Control;

    public static GlyphIcon Glyph(string g, double size = 14, IBrush fg = null) => new(g, size, fg ?? B("TextDim")) { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    public static TextBlock Text(string s, double size = 13, IBrush fg = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = s, FontSize = size, Foreground = fg ?? B("Text"), FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>Text on several lines.</summary>
    public static TextBlock Wrapped(string s, double size, IBrush fg, bool center = false) => new()
    {
        Text = s, FontSize = size, Foreground = fg, TextWrapping = TextWrapping.Wrap, TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
    };

    /// <summary>A stroked 24×24 line icon (see <see cref="Icons"/>).</summary>
    public static Viewbox Icon(string data, double size, IBrush stroke, double thickness = 1.8)
    {
        var p = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Stroke = stroke, StrokeThickness = thickness, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { p } }, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    public static T Tip<T>(T c, string tip) where T : Control { if (tip != null) ToolTip.SetTip(c, tip); return c; }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        p.Children.AddRange(children);
        return p;
    }

    /// <summary>A grid from column widths ("Auto,*,Auto") with the children in the columns, in order.</summary>
    public static Grid Cols(string widths, params Control[] children)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(widths) };
        for (int i = 0; i < children.Length; i++) { Grid.SetColumn(children[i], i); g.Children.Add(children[i]); }
        return g;
    }

    public static Grid Rows(string heights, params Control[] children)
    {
        var g = new Grid { RowDefinitions = new RowDefinitions(heights) };
        for (int i = 0; i < children.Length; i++) { Grid.SetRow(children[i], i); g.Children.Add(children[i]); }
        return g;
    }

    /// <summary>Runs an action on a left click (button pressed and released on the element).</summary>
    public static void OnClick(Control c, Action<PointerReleasedEventArgs> act)
    {
        bool down = false;
        c.Classes.Add("click"); // the self-tests check that everything with it is large enough
        c.PointerPressed += (_, e) => { if (e.GetCurrentPoint(c).Properties.IsLeftButtonPressed && !ControlClick(e)) { down = true; e.Handled = true; } };
        c.PointerReleased += (_, e) =>
        {
            if (!down || e.InitialPressMouseButton != MouseButton.Left) return;
            down = false;
            if (!new Rect(c.Bounds.Size).Contains(e.GetPosition(c))) return;
            e.Handled = true;
            act(e);
        };
    }

    /// <summary>⌃-click is a right click on a Mac.</summary>
    public static bool ControlClick(PointerEventArgs e) => MacNative.Mac && e.KeyModifiers.HasFlag(KeyModifiers.Control);

    /// <summary>A clickable element with hover/press backgrounds. The pointer stays an arrow, as on every Mac button.</summary>
    public static Border Clickable(Control content, Action onClick, string tip = null, double radius = 8, IBrush normal = null, IBrush hover = null, IBrush press = null)
    {
        normal ??= Brushes.Transparent; hover ??= B("CardHover"); press ??= B("CardPress");
        var b = Tip(new Border { Child = content, Background = normal, CornerRadius = new CornerRadius(radius) }, tip);
        b.PointerEntered += (_, _) => b.Background = hover;
        b.PointerExited += (_, _) => b.Background = normal;
        b.PointerPressed += (_, _) => b.Background = press;
        b.PointerReleased += (_, _) => b.Background = b.IsPointerOver ? hover : normal;
        if (onClick != null) OnClick(b, _ => onClick());
        return b;
    }

    public static Border IconButton(string glyph, string tip, Action onClick, double size = 32, double glyphSize = 16, IBrush fg = null, IBrush bg = null)
    {
        var b = Clickable(Glyph(glyph, glyphSize, fg), onClick, tip, 8, bg);
        b.Width = size; b.Height = size;
        return b;
    }

    /// <summary>A text button. Accent = filled violet; otherwise a quiet card button. <paramref name="icon"/> is a line icon in front.</summary>
    public static Border Button(string text, Action onClick, string glyph = null, bool accent = false, string tip = null, double height = 32, string icon = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 6 };
        var mark = accent ? Brushes.White : B("Lavender");
        if (icon != null) sp.Children.Add(Icon(icon, 15, mark, 2));
        else if (glyph != null) sp.Children.Add(Glyph(glyph, 14, mark));
        if (text.Length > 0) sp.Children.Add(Text(text, 13, accent ? Brushes.White : B("Text"), accent ? FontWeight.SemiBold : FontWeight.Normal));
        var b = accent ? Clickable(sp, onClick, tip, 8, B("AccentGrad"), B("AccentHi"), B("Accent")) : Clickable(sp, onClick, tip, 8, B("Card"), B("CardHover"), B("CardPress"));
        b.Height = height;
        b.Padding = new Thickness(12, 0);
        if (!accent) { b.BorderBrush = B("Line"); b.BorderThickness = new Thickness(1); }
        return b;
    }

    public static Border Card(Control child, double radius = 10, Thickness? padding = null) => new()
    { Child = child, Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(10) };

    public static ScrollViewer Scroll(Control content) => new()
    { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    /// <summary>Search box with a magnifier and a placeholder.</summary>
    public static (Border box, TextBox input) SearchBox(string placeholder, double width = 220)
    {
        var (box, tb) = Input("", placeholder, 32);
        tb.Margin = new Thickness(0, 0, 8, 0);
        box.Child = null;
        var ic = Glyph(GSearch, 15); ic.Margin = new Thickness(10, 0, 8, 0);
        box.Child = Cols("Auto,*", ic, tb);
        box.Width = width; box.CornerRadius = new CornerRadius(16);
        return (box, tb);
    }

    /// <summary>A plain input box in the app style.</summary>
    public static (Border box, TextBox input) Input(string text, string placeholder = "", double height = 32)
    {
        var tb = new TextBox { Text = text ?? "", PlaceholderText = placeholder, Margin = new Thickness(10, 0) };
        var box = new Border
        {
            Child = tb, MinHeight = height, CornerRadius = new CornerRadius(8), Background = B("Bg0"), BorderBrush = B("Line"), BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Ibeam),
        };
        box.PointerPressed += (_, _) => tb.Focus();
        tb.GotFocus += (_, _) => box.BorderBrush = B("Accent");
        tb.LostFocus += (_, _) => box.BorderBrush = B("Line");
        return (box, tb);
    }

    /// <summary>Text the user can select and copy, but not change.</summary>
    public static TextBox ReadOnly(string text, double size = 13) => new() { Text = text, IsReadOnly = true, FontSize = size, TextWrapping = TextWrapping.Wrap };

    /// <summary>On/off switch.</summary>
    public static Border Toggle(bool on, Action<bool> changed)
    {
        var knob = new Ellipse { Width = 16, Height = 16, Margin = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center, Fill = Brushes.White };
        var track = new Border { Width = 40, Height = 20, CornerRadius = new CornerRadius(10), Child = knob, VerticalAlignment = VerticalAlignment.Center };
        var room = new Border { Height = 30, Background = Brushes.Transparent, Child = track }; // easier to hit than it looks
        void Paint()
        {
            track.Background = B(on ? "Accent" : "Line2");
            knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        Paint();
        OnClick(room, _ => { on = !on; Paint(); changed(on); });
        return room;
    }

    /// <summary>Segmented control: one of several short choices. <paramref name="tabs"/>: it changes the page, so its texts are larger and brighter.</summary>
    public static Border Segmented(string[] labels, int selected, Action<int> changed, double itemPad = 11, bool stretch = false, bool tabs = false)
    {
        Panel sp = stretch ? new UniformGrid { Rows = 1 } : new StackPanel { Orientation = Orientation.Horizontal };
        var items = new List<Border>();
        void Paint()
        {
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Background = i == selected ? B("AccentSoft") : Brushes.Transparent;
                ((TextBlock)items[i].Child).Foreground = i == selected ? B("Lavender") : B(tabs ? "Text" : "TextDim");
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var t = Text(labels[i], tabs ? 14 : 13, B("TextDim"), FontWeight.Medium);
            if (stretch) t.HorizontalAlignment = HorizontalAlignment.Center;
            var it = new Border { Child = t, Padding = new Thickness(itemPad, 0), Height = 28, CornerRadius = new CornerRadius(6) };
            OnClick(it, _ => { if (selected == idx) return; selected = idx; Paint(); changed(idx); });
            items.Add(it);
            sp.Children.Add(it);
        }
        Paint();
        return new Border { Child = sp, Background = B("Bg0"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(2), HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
    }

    /// <summary>The Finder icon of a file; <paramref name="until"/> is shown until it is there (or if there is none).</summary>
    public static Control FileIcon(string path, double size, Control until)
    {
        var host = new Panel { Children = { until } };
        if (path != null) Load(new(host), path, size);
        return host;

        // the icon can take long; until then it only holds on loosely, so a closed window is freed at once
        static async void Load(WeakReference<Panel> host, string path, double size)
        {
            if (await MacThumbs.Icon(path, Math.Max(32, size)) is not { } p || !host.TryGetTarget(out var h)) return;
            h.Children.Clear();
            h.Children.Add(new Image { Source = p.ToBitmap(), Width = size, Height = size });
        }
    }

    // ---------- menus ----------

    /// <summary>How many of our menus are open: a tool window must not close under its own menu.</summary>
    public static int OpenMenus { get; private set; }

    public static ContextMenu Menu()
    {
        var m = new ContextMenu();
        m.Opened += (_, _) => OpenMenus++;
        m.Closed += (_, _) => { OpenMenus = Math.Max(0, OpenMenus - 1); Dispatcher.UIThread.Post(() => App.Current?.CheckClickedAway()); };
        return m;
    }

    public static ContextMenu Add(this ContextMenu m, string text, Action act, bool check = false, Control icon = null)
    {
        var mi = new MenuItem { Header = text, Icon = check ? Glyph(GCheck, 14, B("Lavender")) : icon };
        mi.Click += (_, _) => act();
        m.Items.Add(mi);
        return m;
    }

    public static ContextMenu Line(this ContextMenu m) { m.Items.Add(new Separator()); return m; }

    /// <summary>Opens a menu at a button (not as its right-click menu).</summary>
    public static void Show(this ContextMenu m, Control at, PlacementMode where = PlacementMode.BottomEdgeAlignedLeft)
    {
        m.Placement = where;
        m.PlacementTarget = at;
        m.Open(at);
    }

    /// <summary>Dropdown made of a button and a menu.</summary>
    public static Border Dropdown(string[] labels, int selected, Action<int> changed, double minWidth = 130)
    {
        var label = Text(labels[Math.Clamp(selected, 0, labels.Length - 1)]);
        var ch = Glyph(GChevron, 12); ch.Margin = new Thickness(10, 1, 0, 0);
        Border b = null;
        b = Clickable(Cols("*,Auto", label, ch), () =>
        {
            var m = Menu();
            m.MaxHeight = 380;
            for (int i = 0; i < labels.Length; i++) { int idx = i; m.Add(labels[i], () => { selected = idx; label.Text = labels[idx]; changed(idx); }, i == selected); }
            m.Show(b);
        }, null, 9, B("Bg0"), B("CardHover"), B("CardPress"));
        b.Height = 32; b.MinWidth = minWidth; b.Padding = new Thickness(10, 0);
        b.BorderBrush = B("Line"); b.BorderThickness = new Thickness(1);
        return b;
    }

    /// <summary>New content appears softly (never the window itself).</summary>
    public static void FadeIn(Control c, double ms = 140)
    {
        c.Opacity = 0;
        c.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms) } };
        Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Background);
    }

    /// <summary>A borderless, transparent window that stays out of the Dock.</summary>
    public static void Bare(Window w)
    {
        w.WindowDecorations = WindowDecorations.None;
        w.Background = Brushes.Transparent;
        w.TransparencyBackgroundFallback = Brushes.Transparent;
        w.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        w.ShowInTaskbar = false;
        w.CanResize = false;
        w.Topmost = true;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
    }
}

/// <summary>What macOS has to allow, explained where it is needed.</summary>
public static class Permission
{
    static Border Note(string text, params Border[] buttons)
    {
        var icon = Ui.Glyph(Ui.GLock, 16, Ui.B("Lavender"));
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 9, 0);
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var b in buttons.Where(b => b != null)) { b.Margin = new Thickness(0, 0, 6, 0); row.Children.Add(b); }
        return new Border
        {
            Child = Ui.Cols("Auto,*", icon, new StackPanel { Children = { Ui.Wrapped(text, 12, Ui.B("TextDim")), row } }),
            Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 9, 8, 10),
        };
    }

    static string Lost(App app) => app.S.PermissionsLost ? "\n" + Loc.T("mac.lost") : "";

    /// <summary>Screen Recording, for Scan and Colour. macOS uses a new permission only after the app was opened again.</summary>
    public static Border Screen(App app) => Note(Loc.T("mac.screen.need") + Lost(app),
        Ui.Button(Loc.T("mac.allow"), app.AskScreen, accent: true, height: 30),
        app.S.AskedScreen ? Ui.Button(Loc.T("mac.reopen"), App.Restart, Ui.GRefresh, height: 30) : null);

    /// <summary>Accessibility, for pasting. "Only copy" turns pasting off, and the note with it.</summary>
    public static Border Paste(App app, Action changed) => Note(Loc.T("mac.paste.need") + Lost(app),
        Ui.Button(Loc.T("mac.allow"), app.AskPaste, accent: true, height: 30),
        Ui.Button(Loc.T("mac.paste.off"), () => { app.S.PasteDirectly = false; app.S.Save(); changed(); }, height: 30));

    /// <summary>"Paste from Other Apps" is off for Toolbelt: no history without it.</summary>
    public static Border Clipboard() => Note(Loc.T("mac.board.need"), Ui.Button(Loc.T("mac.allow"), () => MacNative.OpenPrivacy("Privacy_Pasteboard"), accent: true, height: 30));
}
