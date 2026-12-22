using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Toolbelt;

/// <summary>A small card in the top right corner, where a Mac shows notifications. Never takes focus.</summary>
public abstract class CornerCard : Window
{
    const double Room = 16;
    static readonly List<CornerCard> Open = new();

    protected CornerCard(Control content, double width)
    {
        Ui.Bare(this);
        ShowActivated = false;
        Title = AppPaths.Name;
        Width = width + Room * 2;
        Height = 100;
        var card = new Border
        {
            Child = content, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14), Margin = new Thickness(Room), BoxShadow = BoxShadows.Parse("0 4 12 0 #90000000"), VerticalAlignment = VerticalAlignment.Top,
        };
        Content = card;
        Closed += (_, _) => Open.Remove(this);
    }

    protected void Appear()
    {
        // a newer card replaces one of its own kind; a card of the other kind (an update being installed…) stays, above this one
        foreach (var c in Open.Where(c => c.GetType() == GetType()).ToList()) c.Close();
        var above = Open.FirstOrDefault();
        Open.Add(this);
        Opacity = 0;
        MacNative.Dress(this, 25);
        Show();
        UpdateLayout();
        // as tall as the content needs (measured without the window's own limit)
        var card = (Control)Content;
        card.Measure(new Size(Width, 900));
        Height = Math.Ceiling(card.DesiredSize.Height);
        UpdateLayout();
        MacNative.Dress(this, 25);
        var (x, y) = MacNative.CursorPos();
        var m = MacNative.MonitorAt(this, x, y);
        Position = new PixelPoint(m.Work.Right - (int)(Width * m.Scale), above == null ? m.Work.Y : above.Position.Y + (int)((above.Height - Room) * m.Scale));
        Opacity = 1;
    }

    internal static CornerCard Current => Open.LastOrDefault();
}

/// <summary>"QR code found" after an image with a code was copied.</summary>
public sealed class Notice : CornerCard
{
    public static void Show(QrService.Result r) => new Notice(r).Appear();

    Notice(QrService.Result r) : base(new Panel(), 330)
    {
        bool wifi = r.Type == QrService.Kind.Wifi;
        string body = wifi ? Loc.F("scan.wifi.line", r.WifiName) : r.Raw.Replace("\r", "").Replace("\n", " ");
        if (body.Length > 120) body = body[..120] + "…";
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = Ui.B("AccentSoft"), Child = Ui.Icon(Icons.Qr, 20, Ui.B("Lavender")), VerticalAlignment = VerticalAlignment.Top };
        var text = Ui.Wrapped(body, 12.5, Ui.B("TextDim"));
        text.MaxHeight = 36; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(0, 2, 0, 10);
        var buttons = Ui.Row(8);
        if (r.OpenTarget != null) buttons.Children.Add(Ui.Button(Loc.T("common.open"), () => { Files.OpenUrl(r.OpenTarget); Close(); }, Ui.GOpen, accent: true, height: 30));
        string value = wifi ? r.WifiPassword : r.Raw;
        if (value.Length > 0) buttons.Children.Add(Ui.Button(wifi ? Loc.T("scan.wifi.copyPassword") : Loc.T("common.copy"), () => { App.Current.Store.SetTextQuiet(value); Close(); }, Ui.GCopy, accent: r.OpenTarget == null, height: 30));
        var col = new StackPanel { Margin = new Thickness(12, 0, 0, 0), Children = { Ui.Text(Loc.T("notice.qr.title"), 13.5, Ui.B("Text"), FontWeight.SemiBold), text, buttons } };
        var x = Ui.IconButton(Ui.GClose, Loc.T("common.close"), Close, 26, 11);
        x.VerticalAlignment = VerticalAlignment.Top;
        ((Border)Content).Child = Ui.Cols("Auto,*,Auto", tile, col, x);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        timer.Tick += (_, _) => { if (!IsPointerOver) Close(); };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}
