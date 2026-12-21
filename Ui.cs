using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Toolbelt;

/// <summary>Small building blocks for the code-built UI, so every tool looks the same.</summary>
public static class Ui
{
    public static Brush B(string key) => (Brush)Application.Current.Resources[key];
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Mdl2 = new("Segoe MDL2 Assets");
    public static Brush Hex(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    // Segoe MDL2 glyphs
    public const string GCopy = "\uE8C8", GPin = "\uE718", GUnpin = "\uE77A", GDelete = "\uE74D", GSearch = "\uE721",
        GClose = "\uE8BB", GLink = "\uE71B", GDoc = "\uE8A5", GFolder = "\uE838", GOpen = "\uE8A7", GAdd = "\uE710",
        GRefresh = "\uE72C", GSettings = "\uE713", GPicture = "\uE8B9", GFiles = "\uE8B7", GCheck = "\uE73E",
        GPause = "\uE769", GPlay = "\uE768", GWifi = "\uE701", GSave = "\uE74E", GSelect = "\uE8B0", GScreen = "\uE7F4",
        GText = "\uE8D2", GInfo = "\uE946", GChevron = "\uE70D", GLock = "\uE72E", GDrag = "\uE759";

    public static TextBlock Glyph(string g, double size = 14, Brush fg = null) => new()
    {
        Text = g, FontFamily = Mdl2, FontSize = size, Foreground = fg ?? B("TextDim"),
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    public static TextBlock Text(string s, double size = 13, Brush fg = null, FontWeight? weight = null) => new()
    {
        Text = s, FontFamily = Font, FontSize = size, Foreground = fg ?? B("Text"), FontWeight = weight ?? FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>A stroked 24×24 line icon (see <see cref="Icons"/>).</summary>
    public static FrameworkElement Icon(string data, double size, Brush stroke, double thickness = 1.8)
    {
        var p = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Stroke = stroke, StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        var c = new Canvas { Width = 24, Height = 24, Children = { p } };
        return new Viewbox { Width = size, Height = size, Child = c, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>A clickable element with hover/press backgrounds.</summary>
    public static Border Clickable(UIElement content, Action onClick, string tip = null, double radius = 8,
        Brush normal = null, Brush hover = null, Brush press = null)
    {
        normal ??= Brushes.Transparent;
        hover ??= B("CardHover");
        press ??= B("CardPress");
        var b = new Border { Child = content, Background = normal, CornerRadius = new CornerRadius(radius), Cursor = Cursors.Hand, SnapsToDevicePixels = true };
        if (tip != null) b.ToolTip = tip;
        bool down = false;
        b.MouseEnter += (_, _) => b.Background = hover;
        b.MouseLeave += (_, _) => { b.Background = normal; down = false; };
        b.MouseLeftButtonDown += (_, e) => { down = true; b.Background = press; e.Handled = true; };
        b.MouseLeftButtonUp += (_, e) =>
        {
            if (!down) return;
            down = false;
            b.Background = b.IsMouseOver ? hover : normal;
            e.Handled = true;
            onClick?.Invoke();
        };
        return b;
    }

    public static Border IconButton(string glyph, string tip, Action onClick, double size = 32, double glyphSize = 14, Brush fg = null, Brush bg = null)
    {
        var b = Clickable(Glyph(glyph, glyphSize, fg), onClick, tip, 8, bg);
        b.Width = size; b.Height = size;
        return b;
    }

    /// <summary>A text button. Accent = filled violet; otherwise a quiet card button.</summary>
    public static Border Button(string text, Action onClick, string glyph = null, bool accent = false, string tip = null, double height = 28)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var fg = accent ? Brushes.White : B("Text");
        if (glyph != null) sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Mdl2, FontSize = 11, Foreground = accent ? Brushes.White : B("Lavender"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, text.Length > 0 ? 6 : 0, 0) });
        if (text.Length > 0) sp.Children.Add(Text(text, 12, fg, accent ? FontWeights.SemiBold : FontWeights.Normal));
        var b = accent
            ? Clickable(sp, onClick, tip, 8, B("AccentGrad"), B("AccentHi"), B("Accent"))
            : Clickable(sp, onClick, tip, 8, B("Card"), B("CardHover"), B("CardPress"));
        b.Height = height;
        b.Padding = new Thickness(11, 0, 11, 0);
        if (!accent) { b.BorderBrush = B("Line"); b.BorderThickness = new Thickness(1); }
        return b;
    }

    public static Border Card(UIElement child, double radius = 10, Thickness? padding = null) => new()
    {
        Child = child, Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(10), SnapsToDevicePixels = true,
    };

    /// <summary>Search box with a magnifier and a placeholder.</summary>
    public static (Border box, TextBox input) SearchBox(string placeholder, double width = 220)
    {
        var tb = new TextBox { FontSize = 12.5, Margin = new Thickness(0, 0, 8, 0) };
        var ph = Text(placeholder, 12.5, B("TextFaint"));
        ph.IsHitTestVisible = false;
        tb.TextChanged += (_, _) => ph.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var ic = Glyph(GSearch, 11, B("TextDim"));
        ic.Margin = new Thickness(10, 0, 8, 0);
        g.Children.Add(ic);
        Grid.SetColumn(ph, 1); Grid.SetColumn(tb, 1);
        g.Children.Add(ph); g.Children.Add(tb);
        var box = new Border
        {
            Child = g, Width = width, Height = 30, CornerRadius = new CornerRadius(15), Background = B("Bg0"),
            BorderBrush = B("Line"), BorderThickness = new Thickness(1), Cursor = Cursors.IBeam,
        };
        box.MouseLeftButtonDown += (_, _) => tb.Focus();
        tb.GotKeyboardFocus += (_, _) => box.BorderBrush = B("Accent");
        tb.LostKeyboardFocus += (_, _) => box.BorderBrush = B("Line");
        return (box, tb);
    }

    /// <summary>A plain one-line input box in the app style.</summary>
    public static (Border box, TextBox input) Input(string text, string placeholder = "", double height = 32)
    {
        var tb = new TextBox { Text = text ?? "", FontSize = 12.5, Margin = new Thickness(10, 0, 10, 0) };
        var ph = Text(placeholder, 12.5, B("TextFaint"));
        ph.Margin = new Thickness(10, 0, 10, 0);
        ph.IsHitTestVisible = false;
        ph.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        tb.TextChanged += (_, _) => ph.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid { Children = { ph, tb } };
        var box = new Border
        {
            Child = g, MinHeight = height, CornerRadius = new CornerRadius(8), Background = B("Bg0"),
            BorderBrush = B("Line"), BorderThickness = new Thickness(1), Cursor = Cursors.IBeam,
        };
        box.MouseLeftButtonDown += (_, _) => tb.Focus();
        tb.GotKeyboardFocus += (_, _) => box.BorderBrush = B("Accent");
        tb.LostKeyboardFocus += (_, _) => box.BorderBrush = B("Line");
        return (box, tb);
    }

    /// <summary>On/off switch.</summary>
    public static Border Toggle(bool on, Action<bool> changed)
    {
        var knob = new Ellipse { Width = 13, Height = 13, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2.5, 0, 2.5, 0) };
        var track = new Border { Width = 34, Height = 19, CornerRadius = new CornerRadius(9.5), Child = knob, Cursor = Cursors.Hand, BorderThickness = new Thickness(1) };
        void Paint()
        {
            track.Background = on ? B("Accent") : B("Bg0");
            track.BorderBrush = on ? B("Accent") : B("Line2");
            knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            knob.Fill = on ? Brushes.White : B("TextDim");
        }
        Paint();
        track.MouseLeftButtonUp += (_, e) => { on = !on; Paint(); changed(on); e.Handled = true; };
        return track;
    }

    /// <summary>Segmented control: one of several short choices.</summary>
    public static Border Segmented(string[] labels, int selected, Action<int> changed, double itemPad = 10, bool stretch = false)
    {
        Panel sp = stretch ? new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 } : new StackPanel { Orientation = Orientation.Horizontal };
        var items = new List<Border>();
        void Paint()
        {
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Background = i == selected ? B("AccentSoft") : Brushes.Transparent;
                ((TextBlock)items[i].Child).Foreground = i == selected ? B("Lavender") : B("TextDim");
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var t = Text(labels[i], stretch ? 12.5 : 11.5, B("TextDim"), FontWeights.SemiBold);
            if (stretch) t.HorizontalAlignment = HorizontalAlignment.Center;
            var it = new Border { Child = t, Padding = new Thickness(itemPad, 0, itemPad, 0), Height = stretch ? 28 : 22, CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            it.MouseLeftButtonUp += (_, e) => { if (selected == idx) return; selected = idx; Paint(); changed(idx); e.Handled = true; };
            items.Add(it);
            sp.Children.Add(it);
        }
        Paint();
        return new Border { Child = sp, Background = B("Bg0"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(2), HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
    }

    /// <summary>Dropdown made of a button and a context menu.</summary>
    public static Border Dropdown(string[] labels, int selected, Action<int> changed, double minWidth = 130)
    {
        var label = Text(labels[Math.Clamp(selected, 0, labels.Length - 1)], 12);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(label);
        var ch = Glyph(GChevron, 8, B("TextDim"));
        ch.Margin = new Thickness(10, 1, 0, 0);
        Grid.SetColumn(ch, 1);
        g.Children.Add(ch);
        Border b = null;
        b = Clickable(g, () =>
        {
            var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                var mi = new MenuItem { Header = labels[i], IsChecked = i == selected };
                mi.Click += (_, _) => { selected = idx; label.Text = labels[idx]; changed(idx); };
                m.Items.Add(mi);
            }
            m.IsOpen = true;
        }, null, 9, B("Bg0"), B("CardHover"), B("CardPress"));
        b.Height = 28; b.MinWidth = minWidth; b.Padding = new Thickness(10, 0, 10, 0);
        b.BorderBrush = B("Line"); b.BorderThickness = new Thickness(1);
        return b;
    }

    public static void FadeIn(UIElement e, double ms = 140, double fromY = 6)
    {
        e.Opacity = 0;
        var tt = new TranslateTransform(0, fromY);
        e.RenderTransform = tt;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }

    /// <summary>Short relative time ("2m ago"), in the UI language.</summary>
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 45) return Loc.T("ago.now");
        if (d.TotalMinutes < 60) return Loc.F("ago.min", (int)Math.Max(1, d.TotalMinutes));
        if (d.TotalHours < 24) return Loc.F("ago.hour", (int)d.TotalHours);
        if (d.TotalDays < 7) return Loc.F("ago.day", (int)d.TotalDays);
        return t.ToString("d MMM", Loc.Culture);
    }
}

/// <summary>Line icons on a 24×24 grid (original drawings).</summary>
public static class Icons
{
    public const string Clipboard = "M9 3.5h6v3.2H9z M8.6 5H7a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-1.6 M8.8 11.5h6.4 M8.8 15.3h4.4";
    public const string Scan = "M4 8.5V6a2 2 0 0 1 2-2h2.5 M15.5 4H18a2 2 0 0 1 2 2v2.5 M20 15.5V18a2 2 0 0 1-2 2h-2.5 M8.5 20H6a2 2 0 0 1-2-2v-2.5 M8.2 8.2h3v3h-3z M12.8 12.8h3v3h-3z M12.8 8.2h3 M8.2 12.8v3";
    public const string Shelf = "M4 13.2 6.3 6.2A1.8 1.8 0 0 1 8 5h8a1.8 1.8 0 0 1 1.7 1.2l2.3 7 M4 13.2V18a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4.8 M4 13.2h4.3l1.3 2.6h4.8l1.3-2.6H20";
    public const string Drop = "M12 3.6c2.9 3.4 6 6.9 6 10.6a6 6 0 0 1-12 0c0-3.7 3.1-7.2 6-10.6z M9.3 14.6a2.8 2.8 0 0 0 2.4 2.6";
    public const string Pipette = "M14.2 6.4l3.4 3.4 M15.9 4.7a2.4 2.4 0 0 1 3.4 3.4l-1.7 1.7-3.4-3.4z M15.1 8.6 7.3 16.4 6 19l2.6-1.3 7.8-7.8";
    public const string Text = "M5 6.5V5h14v1.5 M12 5v14 M9.5 19h5";
    public const string Area = "M4 7V5a1 1 0 0 1 1-1h2 M10 4h4 M17 4h2a1 1 0 0 1 1 1v2 M20 10v4 M20 17v2a1 1 0 0 1-1 1h-2 M14 20h-4 M7 20H5a1 1 0 0 1-1-1v-2 M4 14v-4";
    public const string Qr = "M4.5 4.5h6v6h-6z M13.5 4.5h6v6h-6z M4.5 13.5h6v6h-6z M7 7h1 M16 7h1 M7 16h1 M13.5 13.5h2.5v2.5 M19.5 13.5v1 M16 19.5h3.5v-3";
    /// <summary>Creaps Hub: four rounded tiles.</summary>
    public const string Hub = "M6.5 4.5h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H6.5a2 2 0 0 1-2-2V6.5a2 2 0 0 1 2-2z M15 4.5h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H15a2 2 0 0 1-2-2V6.5a2 2 0 0 1 2-2z M6.5 13h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H6.5a2 2 0 0 1-2-2V15a2 2 0 0 1 2-2z M16.25 13v6.5 M13 16.25h6.5";
    public const string Mail = "M5.5 5.5h13a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2v-9a2 2 0 0 1 2-2z M4 7l8 5.6L20 7";
    /// <summary>A cup with steam, for "Buy me a coffee".</summary>
    public const string Cup = "M5 10h11v4.2a4.8 4.8 0 0 1-4.8 4.8h-1.4A4.8 4.8 0 0 1 5 14.2z M16 11.5h1.3a2.3 2.3 0 0 1 0 4.6H16 M8.5 3.8c-.9 1 .9 1.9 0 3.2 M12 3.8c-.9 1 .9 1.9 0 3.2 M4.5 21h12";
}
