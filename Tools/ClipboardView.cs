using WKey = System.Windows.Input.Key;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

/// <summary>Clipboard history: image cards side by side, text and links as quiet rows. Click = paste (or copy).</summary>
public sealed class ClipboardView : ToolView
{
    public override string Key => "clipboard";
    public override string Title => Loc.T("tool.clipboard");
    public override string IconData => Icons.Clipboard;

    ClipboardStore Store => AppRef.Store;
    TextBox _search;
    StackPanel _list;
    ScrollViewer _scroll;
    TextBlock _footerText;
    Border _pausedPill;
    int _filter; // 0 recent, 1 pinned
    bool _allImages;
    readonly List<(ClipItem Item, Border View)> _visible = new();
    int _sel = -1;

    public override UIElement HeaderExtras()
    {
        var (box, tb) = Ui.SearchBox(Loc.T("clip.search"), 150);
        _search = tb;
        tb.TextChanged += (_, _) => { _sel = -1; Rebuild(); };
        return box;
    }

    public override UIElement Body()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());

        var bar = new DockPanel { Margin = new Thickness(16, 10, 16, 8), LastChildFill = false };
        bar.Children.Add(Ui.Segmented(new[] { Loc.T("clip.recent"), Loc.T("clip.pinned") }, 0, i => { _filter = i; _sel = -1; Rebuild(); }));
        _pausedPill = Ui.Button(Loc.T("clip.paused"), () => { Store.Pause(TimeSpan.Zero); }, Ui.GPlay, tip: Loc.T("clip.resume"), height: 24);
        DockPanel.SetDock(_pausedPill, Dock.Right);
        bar.Children.Add(_pausedPill);
        g.Children.Add(bar);

        _list = new StackPanel { Margin = new Thickness(16, 0, 10, 12) };
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0), Focusable = false };
        Grid.SetRow(_scroll, 1);
        g.Children.Add(_scroll);
        _preview = new Grid { Visibility = Visibility.Collapsed, Background = Ui.Hex("#141528"), MinHeight = 330 };
        Grid.SetRowSpan(_preview, 2);
        g.Children.Add(_preview);
        Store.Changed += OnChanged;
        Rebuild();
        return g;
    }

    public override UIElement Footer()
    {
        var d = new DockPanel { LastChildFill = true };
        var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Ui.B("Ok"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _footerText = Ui.Text("", 11.5, Ui.B("TextFaint"));
        Border trash = null;
        trash = Ui.IconButton(Ui.GDelete, Loc.T("clip.clear"), () =>
        {
            var m = new ContextMenu { PlacementTarget = trash, Placement = PlacementMode.Top };
            var a = new MenuItem { Header = Loc.T("clip.clear.unpinned") };
            a.Click += (_, _) => Store.Clear(false);
            var b = new MenuItem { Header = Loc.T("clip.clear.all") };
            b.Click += (_, _) => Store.Clear(true);
            m.Items.Add(a); m.Items.Add(b);
            m.IsOpen = true;
        }, 26, 12);
        DockPanel.SetDock(trash, Dock.Right);
        d.Children.Add(trash);
        d.Children.Add(dot);
        d.Children.Add(_footerText);
        UpdateFooter();
        return d;
    }

    public override void Shown() { _search.Focus(); }
    public override void Closed() { Store.Changed -= OnChanged; _list.Children.Clear(); _visible.Clear(); }

    void OnChanged() => Panel?.Dispatcher.BeginInvoke(() =>
    {
        if (_previewItem != null && !Store.Items.Contains(_previewItem)) ClosePreview();
        Rebuild();
        UpdateFooter();
    });

    void UpdateFooter()
    {
        if (_footerText == null) return;
        var mb = Store.DiskBytes() / 1024.0 / 1024.0;
        var keep = AppRef.S.Retention switch
        {
            Retention.Session => Loc.T("clip.keep.session"),
            Retention.Day => Loc.T("clip.keep.day"),
            Retention.Week => Loc.T("clip.keep.week"),
            Retention.Month => Loc.T("clip.keep.month"),
            _ => Loc.T("clip.keep.forever"),
        };
        _footerText.Text = Loc.F("clip.footer", Store.Items.Count, mb, keep);
    }

    // ---------- list ----------

    void Rebuild()
    {
        if (_list == null) return;
        _pausedPill.Visibility = Store.IsPaused ? Visibility.Visible : Visibility.Collapsed;
        _list.Children.Clear();
        _visible.Clear();
        var q = _search?.Text.Trim() ?? "";
        IEnumerable<ClipItem> items = Store.Items;
        if (_filter == 1) items = items.Where(i => i.Pinned);
        if (q.Length > 0) items = items.Where(i => i.Kind != ClipKind.Image && i.Text != null && i.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        var all = items.ToList();
        var images = all.Where(i => i.Kind == ClipKind.Image).ToList();
        var texts = all.Where(i => i.Kind != ClipKind.Image).ToList();

        if (all.Count == 0)
        {
            _list.Children.Add(Empty(q.Length > 0 ? Loc.T("clip.empty.search") : _filter == 1 ? Loc.T("clip.empty.pinned") : AppRef.S.SaveHistory ? Loc.T("clip.empty") : Loc.T("clip.empty.off")));
            return;
        }

        if (images.Count > 0)
        {
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 4) };
            int show = _allImages ? images.Count : Math.Min(images.Count, 6);
            foreach (var it in images.Take(show))
            {
                var card = ImageCard(it);
                grid.Children.Add(card);
                _visible.Add((it, card));
            }
            _list.Children.Add(grid);
            if (images.Count > 6)
            {
                var more = Ui.Clickable(Ui.Text(_allImages ? Loc.T("clip.images.less") : Loc.F("clip.images.more", images.Count - 6), 11.5, Ui.B("Lavender")),
                    () => { _allImages = !_allImages; Rebuild(); }, null, 8);
                more.Padding = new Thickness(8, 3, 8, 4);
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Margin = new Thickness(-4, -2, 0, 6);
                _list.Children.Add(more);
            }
        }
        foreach (var it in texts)
        {
            var row = TextRow(it);
            _list.Children.Add(row);
            _visible.Add((it, row));
        }
        if (_sel >= _visible.Count) _sel = _visible.Count - 1;
        PaintSelection();
    }

    static UIElement Empty(string text)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 20) };
        sp.Children.Add(Ui.Icon(Icons.Clipboard, 34, Ui.B("Line2"), 1.4));
        var t = new TextBlock { Text = text, FontFamily = Ui.Font, FontSize = 12, Foreground = Ui.B("TextFaint"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new Thickness(0, 10, 0, 0) };
        sp.Children.Add(t);
        return sp;
    }

    Border ImageCard(ClipItem it)
    {
        var img = new Border { CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0") };
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(File.Exists(it.ThumbPath) ? it.ThumbPath : it.ImagePath);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 240;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.EndInit();
            bi.Freeze();
            img.Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill };
        }
        catch { }

        var pin = PinBadge(it);
        // the copy button is part of the card; clicking anywhere else opens the preview
        var copy = Ui.IconButton(Ui.GCopy, AppRef.S.PasteDirectly ? Loc.T("clip.paste") : Loc.T("common.copy"), () => AppRef.UseClipItem(it, true), 26, 12, Brushes.White, Ui.B("AccentGrad"));
        copy.CornerRadius = new CornerRadius(8);
        copy.HorizontalAlignment = HorizontalAlignment.Right; copy.VerticalAlignment = VerticalAlignment.Bottom; copy.Margin = new Thickness(0, 0, 5, 5);
        copy.Visibility = Visibility.Collapsed;
        var size = new Border
        {
            Child = Ui.Text($"{it.Width}×{it.Height}", 9.5, Brushes.White), Background = Ui.Hex("#99101122"), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 0, 5, 1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(5, 0, 0, 5), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        var grid = new Grid { Children = { img, size, pin, copy } };
        var outer = new Border
        {
            Child = grid, Height = 70, Margin = new Thickness(3), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5),
            BorderBrush = Ui.B("Line"), Cursor = Cursors.Hand, ToolTip = Loc.T("clip.preview.tip"),
        };
        outer.MouseEnter += (_, _) => { outer.BorderBrush = Ui.B("Accent"); copy.Visibility = Visibility.Visible; size.Visibility = Visibility.Visible; pin.Visibility = Visibility.Visible; };
        outer.MouseLeave += (_, _) => { PaintSelection(); copy.Visibility = Visibility.Collapsed; size.Visibility = Visibility.Collapsed; pin.Visibility = it.Pinned ? Visibility.Visible : Visibility.Collapsed; };
        outer.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; ShowPreview(it); };
        outer.ContextMenu = ItemMenu(it);
        return outer;
    }

    // ---------- image preview ----------

    Grid _preview;
    ClipItem _previewItem;

    void ShowPreview(ClipItem it)
    {
        _previewItem = it;
        _preview.Children.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());

        var bar = new DockPanel { Margin = new Thickness(10, 8, 12, 6), LastChildFill = true };
        var back = Ui.IconButton("\uE72B", Loc.T("clip.preview.back") + "  (Esc)", ClosePreview, 28, 12, Ui.B("Text"));
        bar.Children.Add(back);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => { Store.TogglePin(it); ShowPreview(it); }, 28, 12, it.Pinned ? Ui.B("Lavender") : Ui.B("TextDim")));
        right.Children.Add(Ui.IconButton(Ui.GSave, Loc.T("clip.saveAs"), () => SaveImage(it), 28, 12));
        right.Children.Add(Ui.IconButton(Ui.GDelete, Loc.T("common.delete"), () => { ClosePreview(); Store.Remove(it); }, 28, 12));
        var use = Ui.Button(AppRef.S.PasteDirectly ? Loc.T("clip.paste") : Loc.T("common.copy"), () => AppRef.UseClipItem(it, true), Ui.GCopy, accent: true);
        use.Margin = new Thickness(6, 0, 0, 0);
        right.Children.Add(use);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        var info = Ui.Text($"{it.Width} × {it.Height} · {Ui.Ago(it.Time)}" + (it.Source != null ? " · " + it.Source : ""), 11.5, Ui.B("TextDim"));
        info.Margin = new Thickness(6, 0, 8, 0);
        bar.Children.Add(info);
        root.Children.Add(bar);

        BitmapSource full = null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(it.ImagePath);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (it.Width > 1100) bi.DecodePixelWidth = 1100; // enough for the window, keeps memory low
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.EndInit();
            bi.Freeze();
            full = bi;
        }
        catch { }
        var img = new Image { Source = full, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Cursor = Cursors.Hand, ToolTip = Loc.T("clip.preview.useTip") };
        img.MouseLeftButtonUp += (_, _) => AppRef.UseClipItem(it, true);
        var frame = new Border { Child = img, Margin = new Thickness(14, 2, 14, 14), MaxHeight = 400 };
        Grid.SetRow(frame, 1);
        root.Children.Add(frame);
        _preview.Children.Add(root);
        _preview.Visibility = Visibility.Visible;
        Ui.FadeIn(root, 120, 0);
    }

    void ClosePreview()
    {
        _previewItem = null;
        _preview.Visibility = Visibility.Collapsed;
        _preview.Children.Clear();
        _search?.Focus();
    }

    public override bool HandleEscape()
    {
        if (_previewItem == null) return false;
        ClosePreview();
        return true;
    }

    static Brush ImageButtonBg() => Ui.Hex("#AA14152A");

    Border PinBadge(ClipItem it)
    {
        var b = Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it), 22, 10,
            it.Pinned ? Ui.B("Lavender") : Brushes.White, ImageButtonBg());
        b.CornerRadius = new CornerRadius(11);
        b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(0, 5, 5, 0);
        b.Visibility = it.Pinned ? Visibility.Visible : Visibility.Collapsed;
        return b;
    }

    Border TextRow(ClipItem it)
    {
        var g = new Grid { Height = 36 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string glyph = it.Kind switch { ClipKind.Link => Ui.GLink, ClipKind.Files => Ui.GFolder, _ => it.ExpiresAt != null ? Ui.GLock : Ui.GDoc };
        g.Children.Add(Ui.Glyph(glyph, 13, it.Kind == ClipKind.Link ? Ui.B("Lavender") : Ui.B("TextDim")));

        string shown = it.Kind == ClipKind.Files
            ? (it.Files.Count == 1 ? Path.GetFileName(it.Files[0].TrimEnd('\\')) : Loc.F("clip.files", it.Files.Count, string.Join(", ", it.Files.Take(3).Select(f => Path.GetFileName(f.TrimEnd('\\'))))))
            : OneLine(it.Text);
        if (it.ExpiresAt != null) shown = Mask(shown);
        var t = Ui.Text(shown, 12.5, Ui.B("Text"));
        t.Margin = new Thickness(2, 0, 8, 0);
        Grid.SetColumn(t, 1);
        g.Children.Add(t);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pin = Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it), 24, 10, it.Pinned ? Ui.B("Lavender") : Ui.B("TextDim"));
        var del = Ui.IconButton(Ui.GDelete, Loc.T("common.delete"), () => Store.Remove(it), 24, 10);
        pin.Visibility = it.Pinned ? Visibility.Visible : Visibility.Collapsed;
        del.Visibility = Visibility.Collapsed;
        var time = Ui.Text(it.ExpiresAt != null ? Loc.T("clip.sensitive") : Ui.Ago(it.Time), 11, Ui.B("TextFaint"));
        time.Margin = new Thickness(4, 0, 4, 0);
        right.Children.Add(pin);
        right.Children.Add(del);
        right.Children.Add(time);
        Grid.SetColumn(right, 2);
        g.Children.Add(right);

        var copy = Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => { if (Store.CopyToClipboard(it)) Panel.Toast(Loc.T("common.copied")); }, 28, 12, Ui.B("Lavender"));
        Grid.SetColumn(copy, 3);
        g.Children.Add(copy);

        var row = new Border
        {
            Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4),
            Cursor = Cursors.Hand, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Padding = new Thickness(0, 0, 4, 0),
        };
        if (it.Kind != ClipKind.Files && it.ExpiresAt == null)
            row.ToolTip = new TextBlock { Text = it.Text.Length > 600 ? it.Text[..600] + "…" : it.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        row.MouseEnter += (_, _) => { row.Background = Ui.B("CardHover"); del.Visibility = Visibility.Visible; pin.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { row.Background = Ui.B("Card"); del.Visibility = Visibility.Collapsed; pin.Visibility = it.Pinned ? Visibility.Visible : Visibility.Collapsed; };
        row.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; AppRef.UseClipItem(it, true); };
        row.ContextMenu = ItemMenu(it);
        return row;
    }

    static string OneLine(string s)
    {
        s = s.Trim();
        int nl = s.IndexOfAny(new[] { '\r', '\n' });
        var first = nl >= 0 ? s[..nl].Trim() + "  …" : s;
        return first.Length > 300 ? first[..300] : first;
    }

    static string Mask(string s) => s.Length <= 4 ? "••••" : s[..2] + new string('•', Math.Min(10, s.Length - 4)) + s[^2..];

    ContextMenu ItemMenu(ClipItem it)
    {
        var m = new ContextMenu();
        void Add(string text, Action a) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => a(); m.Items.Add(mi); }
        if (AppRef.S.PasteDirectly) Add(Loc.T("clip.paste"), () => AppRef.UseClipItem(it, true));
        Add(Loc.T("common.copy"), () => { if (Store.CopyToClipboard(it)) Panel.Toast(Loc.T("common.copied")); });
        Add(it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it));
        if (it.Kind == ClipKind.Link) Add(Loc.T("common.openLink"), () => Notice.Open(it.Text.StartsWith("www.") ? "https://" + it.Text.Trim() : it.Text.Trim()));
        if (it.Kind == ClipKind.Image)
        {
            Add(Loc.T("clip.saveAs"), () => SaveImage(it));
            Add(Loc.T("clip.qrInImage"), () => { AppRef.OpenTool("scan"); (AppRef.Panel?.View as ScanView)?.ScanImageFile(it.ImagePath); });
        }
        if (it.Kind == ClipKind.Files && it.Files.Count > 0) Add(Loc.T("clip.toShelf"), () => AppRef.AddToShelf(it.Files));
        m.Items.Add(new Separator());
        Add(Loc.T("common.delete"), () => Store.Remove(it));
        return m;
    }

    void SaveImage(ClipItem it)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"{Loc.T("clip.imageName")} {it.Time:yyyy-MM-dd HHmmss}.png", Filter = "PNG|*.png" };
        Panel.KeepOpen++;
        try { if (dlg.ShowDialog(Panel) == true) File.Copy(it.ImagePath, dlg.FileName, true); }
        catch (Exception ex) { App.LogError(ex); }
        finally { Panel.KeepOpen--; }
    }

    // ---------- keyboard ----------

    public override void KeyDown(KeyEventArgs e)
    {
        if (_previewItem != null)
        {
            var imgs = _visible.Where(v => v.Item.Kind == ClipKind.Image).Select(v => v.Item).ToList();
            int i = imgs.IndexOf(_previewItem);
            if (e.Key == WKey.Enter) { AppRef.UseClipItem(_previewItem, true); e.Handled = true; }
            else if (e.Key == WKey.Right && i >= 0 && i < imgs.Count - 1) { ShowPreview(imgs[i + 1]); e.Handled = true; }
            else if (e.Key == WKey.Left && i > 0) { ShowPreview(imgs[i - 1]); e.Handled = true; }
            return;
        }
        if (_visible.Count == 0) return;
        if (e.Key == WKey.Down) { _sel = Math.Min(_visible.Count - 1, _sel + 1); PaintSelection(true); e.Handled = true; }
        else if (e.Key == WKey.Up) { _sel = Math.Max(0, _sel - 1); PaintSelection(true); e.Handled = true; }
        else if (e.Key == WKey.Enter)
        {
            var it = _visible[Math.Max(0, _sel)].Item;
            AppRef.UseClipItem(it, !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        }
        else if (e.Key == WKey.Space && _sel >= 0 && _visible[_sel].Item.Kind == ClipKind.Image && _search.Text.Length == 0) { ShowPreview(_visible[_sel].Item); e.Handled = true; }
        else if (e.Key == WKey.Delete && _sel >= 0 && _search.Text.Length == 0) { Store.Remove(_visible[_sel].Item); e.Handled = true; }
        else if (e.Key == WKey.P && Keyboard.Modifiers == ModifierKeys.Control && _sel >= 0) { Store.TogglePin(_visible[_sel].Item); e.Handled = true; }
    }

    void PaintSelection(bool scroll = false)
    {
        for (int i = 0; i < _visible.Count; i++)
        {
            var (it, v) = _visible[i];
            bool on = i == _sel;
            if (it.Kind == ClipKind.Image) v.BorderBrush = on ? Ui.B("Accent") : v.IsMouseOver ? Ui.B("Accent") : Ui.B("Line");
            else v.BorderBrush = on ? Ui.B("Accent") : Brushes.Transparent;
        }
        if (scroll && _sel >= 0) _visible[_sel].View.BringIntoView();
    }
}
