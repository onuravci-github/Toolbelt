using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Toolbelt;

/// <summary>Small notice in the corner: "QR code found" after an image with a code was copied, or what cleaning the memory brought. Never takes focus.</summary>
public sealed class Notice : Window
{
    static Notice _current;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(9) };

    public static void Show(QrService.Result r)
    {
        _current?.Close();
        _current = new Notice(r);
        _current.Show();
    }

    /// <summary>Only a title and a text (may be empty), for some seconds.</summary>
    public static void Say(string icon, string title, string text, double seconds)
    {
        _current?.Close();
        _current = new Notice(icon, title, text, seconds);
        _current.Show();
    }

    Notice(string icon, string title, string text, double seconds)
    {
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        var body = new TextBlock { Text = text, FontFamily = Ui.Font, FontSize = 12.5, Foreground = Ui.B("TextDim"), TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new Thickness(0, 2, 0, 0) };
        if (text.Length == 0) body.Visibility = Visibility.Collapsed;
        Fill(icon, title, body);
    }

    Notice(QrService.Result r)
    {
        var app = App.Current;
        bool wifi = r.Type == QrService.Kind.Wifi;
        string body = wifi ? Loc.F("scan.wifi.line", r.WifiName) : r.Raw.Replace("\r", "").Replace("\n", " ");
        if (body.Length > 120) body = body[..120] + "…";

        var text = new TextBlock { Text = body, FontFamily = Ui.Font, FontSize = 12.5, Foreground = Ui.B("TextDim"), TextWrapping = TextWrapping.Wrap, MaxWidth = 280, MaxHeight = 36, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (r.OpenTarget != null)
            buttons.Children.Add(Ui.Button(Loc.T("common.open"), () => { Open(r.OpenTarget); Close(); }, Ui.GOpen, accent: true, height: 30));
        string copyValue = wifi ? r.WifiPassword : r.Raw;
        var copy = Ui.Button(wifi ? Loc.T("scan.wifi.copyPassword") : Loc.T("common.copy"), () => { app.Store.SetTextQuiet(copyValue); Close(); }, Ui.GCopy, accent: r.OpenTarget == null, height: 30);
        copy.Margin = new Thickness(r.OpenTarget != null ? 8 : 0, 0, 0, 0);
        buttons.Children.Add(copy);
        Fill(Icons.Qr, Loc.T("notice.qr.title"), text, buttons);
    }

    void Fill(string icon, string titleText, params UIElement[] below)
    {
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
        FontFamily = Ui.Font;

        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = Ui.B("AccentSoft"), Child = Ui.Icon(icon, 20, Ui.B("Lavender")), VerticalAlignment = VerticalAlignment.Top };
        var col = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text(titleText, 13.5, Ui.B("Text"), FontWeights.SemiBold) } };
        foreach (var e in below) col.Children.Add(e);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(tile);
        Grid.SetColumn(col, 1); g.Children.Add(col);
        var x = Ui.IconButton(Ui.GClose, Loc.T("common.close"), Close, 26, 10);
        x.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(x, 2); g.Children.Add(x);

        var card = new Border
        {
            Child = g, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 14, 10, 14), Margin = new Thickness(18), MinWidth = 300,
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        Content = card;

        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true);
        Loaded += (_, _) =>
        {
            var mon = Native.MonitorAtCursor();
            int pw = (int)(ActualWidth * mon.Scale), ph = (int)(ActualHeight * mon.Scale);
            Native.MovePhysical(this, mon.Work.X + mon.Work.Width - pw - (int)(4 * mon.Scale), mon.Work.Y + mon.Work.Height - ph - (int)(4 * mon.Scale));
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        };
        _timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        _timer.Start();
        Closed += (_, _) => { _timer.Stop(); if (_current == this) _current = null; };
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError(ex); }
    }
}
