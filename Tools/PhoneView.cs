using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Toolbelt;

/// <summary>Phone: a QR code opens a page on the phone; files and text go both ways over the home network (<see cref="PhoneServer"/>).</summary>
public sealed class PhoneView : ToolView
{
    public override string Key => "phone";
    public override string Title => Loc.T("tool.phone");
    public override string IconData => Icons.Phone;
    /// <summary>The page lives as long as the window: clicking elsewhere must not cut a transfer.</summary>
    public override bool StaysOpen => true;

    PhoneServer _server;
    List<IPAddress> _addresses = new();
    int _address;
    StackPanel _top, _out, _in;
    TextBlock _status;
    Border _textButton;
    readonly HashSet<string> _taken = new();
    readonly Dictionary<PhoneServer.Incoming, (TextBlock Side, Border Bar, Border Row)> _coming = new();

    public override UIElement Body()
    {
        var sp = new StackPanel { Margin = new Thickness(16, 14, 14, 14) };
        _top = new StackPanel();
        sp.Children.Add(_top);

        sp.Children.Add(Section(Loc.T("phone.to")));
        var add = new WrapPanel();
        void Add(Border b) { b.Margin = new Thickness(0, 0, 6, 6); add.Children.Add(b); }
        Add(Ui.Button(Loc.T("phone.pick"), Pick, Ui.GAdd));
        if (AppRef.Shelf.Any(File.Exists)) Add(Ui.Button(Loc.T("phone.shelf"), () => Offer(AppRef.Shelf), Ui.GFiles));
        Add(_textButton = Ui.Button(Loc.T("phone.clipText"), OfferText, Ui.GCopy));
        sp.Children.Add(add);
        _out = new StackPanel();
        sp.Children.Add(_out);

        sp.Children.Add(Section(Loc.T("phone.from")));
        _in = new StackPanel();
        sp.Children.Add(_in);
        Start();
        PaintOut();
        PaintNone();
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0), Focusable = false };
    }

    static TextBlock Section(string t) { var b = Ui.Text(t, 12, Ui.B("Lavender"), FontWeights.SemiBold); b.Margin = new Thickness(0, 14, 0, 7); return b; }
    static TextBlock Small(string t, string brush = "TextDim") => new() { Text = t, FontFamily = Ui.Font, FontSize = 11.5, Foreground = Ui.B(brush), TextWrapping = TextWrapping.Wrap };

    public override UIElement Footer()
    {
        var d = new DockPanel { LastChildFill = true };
        var folder = Ui.Button(Loc.T("phone.folder"), () => { try { Directory.CreateDirectory(Files.PhoneFolder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Files.PhoneFolder}\"") { UseShellExecute = true }); } catch (Exception ex) { App.LogError(ex); } }, Ui.GFolder, height: 26);
        DockPanel.SetDock(folder, Dock.Right);
        d.Children.Add(folder);
        d.Children.Add(Ui.Text(Loc.T("phone.while"), 11.5, Ui.B("TextFaint")));
        return d;
    }

    // ---------- the page ----------

    void Start()
    {
        _addresses = PhoneServer.TestAddress != null ? new() { PhoneServer.TestAddress } : PhoneServer.Addresses();
        if (_addresses.Count > 0 && _server == null)
        {
            var s = new PhoneServer(Files.PhoneFolder);
            s.Opened += () => On(() => { _status.Text = Loc.T("phone.connected"); _status.Foreground = Ui.B("Ok"); });
            s.FileChanged += f => On(() => Coming(f));
            s.Taken += o => On(() => { _taken.Add(o.Id); PaintOut(); });
            s.TextReceived += t => On(() => TextCame(t));
            try { s.Start(PhoneServer.TestAddress != null ? IPAddress.Loopback : null); _server = s; }
            catch (Exception ex) { App.LogError(ex); s.Dispose(); }
        }
        PaintTop();
    }

    void On(Action a) => AppRef.Dispatcher.BeginInvoke(() => { if (_server != null) a(); });

    void PaintTop()
    {
        _top.Children.Clear();
        if (_server == null)
        {
            _top.Children.Add(Small(Loc.T("phone.noNetwork"), "Text"));
            var again = Ui.Button(Loc.T("phone.again"), Start, Ui.GRefresh);
            again.HorizontalAlignment = HorizontalAlignment.Left;
            again.Margin = new Thickness(0, 8, 0, 0);
            _top.Children.Add(again);
            return;
        }
        var url = _server.Url(_addresses[_address]);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var qr = new Image { Source = QrService.Create(url, 280), Width = 140, Height = 140 };
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.HighQuality);
        g.Children.Add(new Border { Child = qr, Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Top });
        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var big = Ui.Text(Loc.T("phone.scan"), 14, Ui.B("Text"), FontWeights.SemiBold);
        big.TextWrapping = TextWrapping.Wrap;
        right.Children.Add(big);
        var how = Small(Loc.T("phone.how"));
        how.Margin = new Thickness(0, 5, 0, 9);
        right.Children.Add(how);
        var copy = Ui.Button(Loc.T("phone.copyLink"), () => AppRef.CopyText(url), Ui.GLink, height: 26);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        right.Children.Add(copy);
        if (_addresses.Count > 1)
        {
            // several networks: the right one is the one the phone is in
            var which = Ui.Dropdown(_addresses.Select(a => a.ToString()).ToArray(), _address, i => { _address = i; PaintTop(); }, 120);
            which.HorizontalAlignment = HorizontalAlignment.Left;
            which.Margin = new Thickness(0, 6, 0, 0);
            which.ToolTip = Loc.T("phone.network");
            right.Children.Add(which);
        }
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        _top.Children.Add(g);
        var was = _status;
        _status = Small(was?.Text ?? Loc.T("phone.help"), "TextFaint");
        if (was != null) _status.Foreground = was.Foreground;
        _status.Margin = new Thickness(0, 10, 0, 0);
        _top.Children.Add(_status);
    }

    // ---------- to the phone ----------

    void Pick()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
        Panel.KeepOpen++;
        try { if (dlg.ShowDialog(Panel) == true) Offer(dlg.FileNames); }
        finally { Panel.KeepOpen--; }
    }

    void Offer(IEnumerable<string> paths)
    {
        if (_server == null) return;
        var l = paths.ToList();
        int n = _server.Add(l);
        PaintOut();
        if (n == 0 && l.Any(Directory.Exists)) Panel.Toast(Loc.T("phone.noFolders"));
    }

    void OfferText()
    {
        if (_server == null) return;
        if (_server.Text != "") { _server.Text = ""; PaintOut(); return; }
        string t = null;
        try { if (Clipboard.ContainsText()) t = Clipboard.GetText(); } catch (Exception ex) { App.LogError(ex); }
        if (string.IsNullOrWhiteSpace(t)) { Panel.Toast(Loc.T("phone.clipEmpty")); return; }
        _server.Text = t;
        PaintOut();
    }

    void PaintOut()
    {
        if (_out == null) return;
        _out.Children.Clear();
        if (_server == null) return;
        _textButton.Visibility = _server.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        if (_server.Text != "") _out.Children.Add(Row(Ui.GText, SnippetStore.OneLine(_server.Text), Small(""), null, OfferText).Row);
        foreach (var o in _server.Offers)
        {
            bool taken = _taken.Contains(o.Id);
            _out.Children.Add(Row(Ui.GDoc, o.Name, Small(taken ? Loc.T("phone.taken") : PhoneServer.Size(o.Size), taken ? "Ok" : "TextFaint"), null, () => { _server?.Remove(o); PaintOut(); }).Row);
        }
        if (_out.Children.Count == 0) _out.Children.Add(Small(Loc.T("phone.drop"), "TextFaint"));
    }

    // ---------- from the phone ----------

    void PaintNone() { if (_in.Children.Count == 0) _in.Children.Add(Small(Loc.T("phone.nothing"), "TextFaint")); }

    void Coming(PhoneServer.Incoming f)
    {
        if (!_coming.TryGetValue(f, out var r))
        {
            if (_coming.Count == 0) _in.Children.Clear();
            var side = Small("", "TextDim");
            var (row, bar) = Row(Ui.GDoc, f.Name, side, () => { if (f.Path != null) Files.Reveal(f.Path); }, null);
            _coming[f] = r = (side, bar, row);
            _in.Children.Insert(0, row);
        }
        double part = f.Size > 0 ? Math.Min(1, f.Done / (double)f.Size) : 1;
        r.Bar.RenderTransform = new ScaleTransform(f.Path != null || f.Failed ? 0 : part, 1);
        r.Side.Text = f.Failed ? Loc.T("phone.failed") : f.Path != null ? PhoneServer.Size(f.Size) : $"{(int)(part * 100)}%";
        r.Side.Foreground = Ui.B(f.Failed ? "Danger" : f.Path != null ? "Ok" : "TextDim");
        if (f.Path != null) r.Row.ToolTip = Loc.T("shelf.reveal");
    }

    void TextCame(string text)
    {
        bool ok = AppRef.Store.SetTextQuiet(text);
        AppRef.Store.AddExternal(text);
        Panel?.Toast(Loc.T(ok ? "phone.textCame" : "clip.copyFailed"));
    }

    /// <summary>One line of a list: symbol, name, something on the right, an optional × and a thin progress line.</summary>
    static (Border Row, Border Bar) Row(string glyph, string name, TextBlock side, Action click, Action remove)
    {
        var g = new Grid { Height = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.Glyph(glyph, 13));
        var t = Ui.Text(name, 12.5);
        t.ToolTip = name;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        side.VerticalAlignment = VerticalAlignment.Center;
        side.Margin = new Thickness(8, 0, remove == null ? 10 : 4, 0);
        Grid.SetColumn(side, 2);
        g.Children.Add(side);
        if (remove != null)
        {
            var x = Ui.IconButton(Ui.GClose, Loc.T("phone.remove"), remove, 24, 9);
            x.Margin = new Thickness(0, 0, 4, 0);
            Grid.SetColumn(x, 3);
            g.Children.Add(x);
        }
        var bar = new Border { Height = 2, Background = Ui.B("Accent"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 0), RenderTransform = new ScaleTransform(0, 1) };
        Grid.SetColumnSpan(bar, 4);
        g.Children.Add(bar);
        var row = new Border { Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4) };
        if (click != null)
        {
            row.Cursor = Cursors.Hand;
            row.MouseEnter += (_, _) => row.Background = Ui.B("CardHover");
            row.MouseLeave += (_, _) => row.Background = Ui.B("Card");
            row.MouseLeftButtonUp += (_, e) => { if (!e.Handled) click(); };
        }
        return (row, bar);
    }

    public override bool AcceptsDrop(IDataObject d) => _server != null && d.GetDataPresent(DataFormats.FileDrop);
    public override void Dropped(IDataObject d) { if (d.GetData(DataFormats.FileDrop) is string[] f) Offer(f); }

    public override void Closed()
    {
        _server?.Dispose();
        _server = null;
        _coming.Clear();
    }
}
