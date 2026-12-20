using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

/// <summary>Colour: pick any pixel on the screen (HEX / RGB / HSL), and pull the 10 main colours (a theme) out of the screen or an area.</summary>
public sealed class ColorView : ToolView
{
    public override string Key => "color";
    public override string Title => Loc.T("tool.color");
    public override string IconData => Icons.Drop;

    Color _cur;
    Border _swatch;
    TextBox _hex;
    TextBlock _rgb, _hsl;
    WrapPanel _recent;
    Grid _palette;
    TextBlock _paletteHint;
    StackPanel _paletteActions;
    List<Palette.Swatch> _swatches = new();
    bool _settingHex;

    Settings S => AppRef.S;

    public override UIElement Body()
    {
        var sp = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        sp.Children.Add(PickerCard());
        var cap = Ui.Text(Loc.T("color.palette"), 10.5, Ui.B("Lavender"), FontWeights.Bold);
        cap.Margin = new Thickness(2, 14, 0, 7);
        sp.Children.Add(cap);
        sp.Children.Add(PaletteCard());
        var start = S.RecentColors.Count > 0 && ColorText.TryParse(S.RecentColors[0], out var c0) ? c0 : Color.FromRgb(0x8B, 0x6C, 0xFF);
        SetColor(start, remember: false);
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // ---------- picker ----------

    UIElement PickerCard()
    {
        // the swatch (the pick button) sits on the side nearest the dock, so the mouse travels as little as possible
        bool swatchLeft = S.Edge == DockEdge.Left;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = swatchLeft ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = swatchLeft ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        // the swatch is the pick button: click it, then click any colour on the screen
        _pipette = Ui.Icon(Icons.Pipette, 22, Brushes.White, 2);
        _pipette.HorizontalAlignment = HorizontalAlignment.Center;
        _pipette.Opacity = 0.9;
        _swatch = new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(14), BorderBrush = Ui.Hex("#22FFFFFF"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = Loc.T("color.pick.tip"), Child = _pipette,
        };
        _swatch.MouseEnter += (_, _) => _pipette.Opacity = 1;
        _swatch.MouseLeave += (_, _) => _pipette.Opacity = 0.9;
        _swatch.MouseLeftButtonUp += (_, _) => _ = Pick();
        Grid.SetColumn(_swatch, swatchLeft ? 0 : 1);
        g.Children.Add(_swatch);

        var rows = new StackPanel { Margin = swatchLeft ? new Thickness(12, 0, 0, 0) : new Thickness(0, 0, 12, 0) };
        var hexRow = new Grid { Height = 30 };
        hexRow.ColumnDefinitions.Add(new ColumnDefinition());
        hexRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var (hexBox, hex) = Ui.Input("", "#RRGGBB", 30);
        hex.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        hex.FontSize = 14;
        hex.FontWeight = FontWeights.SemiBold;
        hex.MaxLength = 7;
        _hex = hex;
        hex.TextChanged += (_, _) =>
        {
            if (_settingHex) return;
            if (ColorText.TryParse(hex.Text, out var c)) SetColor(c, remember: false, fromHex: true);
        };
        hex.LostKeyboardFocus += (_, _) => { if (ColorText.TryParse(hex.Text, out var c)) Remember(c); };
        hexRow.Children.Add(hexBox);
        var copyHex = Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => AppRef.CopyText(ColorText.Hex(_cur)), 30, 12, Ui.B("Lavender"));
        copyHex.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(copyHex, 1);
        hexRow.Children.Add(copyHex);
        rows.Children.Add(hexRow);

        // short values; a click copies the CSS form
        var chips = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0) };
        chips.Children.Add(Chip("RGB", out _rgb, () => AppRef.CopyText(ColorText.Rgb(_cur)), new Thickness(0, 0, 3, 0)));
        chips.Children.Add(Chip("HSL", out _hsl, () => AppRef.CopyText(ColorText.Hsl(_cur)), new Thickness(3, 0, 0, 0)));
        rows.Children.Add(chips);
        _recent = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        rows.Children.Add(_recent);
        Grid.SetColumn(rows, swatchLeft ? 1 : 0);
        g.Children.Add(rows);
        RefreshRecent();
        return Ui.Card(g, 12, new Thickness(12));
    }

    FrameworkElement _pipette;

    static Border Chip(string label, out TextBlock value, Action copy, Thickness margin)
    {
        var l = Ui.Text(label, 9.5, Ui.B("TextFaint"), FontWeights.Bold);
        l.Margin = new Thickness(0, 1, 6, 0);
        value = Ui.Text("", 11.5, Ui.B("Text"));
        value.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Children = { l, value }, HorizontalAlignment = HorizontalAlignment.Center };
        var b = Ui.Clickable(sp, copy, Loc.T("common.copy"), 8, Ui.B("Bg0"), Ui.B("CardHover"), Ui.B("CardPress"));
        b.Height = 26; b.Margin = margin;
        b.BorderBrush = Ui.B("Line"); b.BorderThickness = new Thickness(1);
        return b;
    }

    void SetColor(Color c, bool remember, bool fromHex = false)
    {
        _cur = c;
        _swatch.Background = new SolidColorBrush(c);
        if (!fromHex) { _settingHex = true; _hex.Text = ColorText.Hex(c); _settingHex = false; }
        _rgb.Text = $"{c.R} {c.G} {c.B}";
        _hsl.Text = ColorText.HslShort(c);
        ((System.Windows.Shapes.Path)((Canvas)((Viewbox)_pipette).Child).Children[0]).Stroke = ColorText.On(c);
        if (remember) Remember(c);
    }

    void Remember(Color c)
    {
        var h = ColorText.Hex(c);
        S.RecentColors.RemoveAll(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase));
        S.RecentColors.Insert(0, h);
        if (S.RecentColors.Count > 12) S.RecentColors.RemoveRange(12, S.RecentColors.Count - 12);
        RefreshRecent();
    }

    void RefreshRecent()
    {
        _recent.Children.Clear();
        foreach (var h in S.RecentColors)
        {
            if (!ColorText.TryParse(h, out var c)) continue;
            var dot = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 5, 4),
                BorderBrush = Ui.Hex("#33FFFFFF"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = h,
            };
            dot.MouseLeftButtonUp += (_, _) => { SetColor(c, false); AppRef.CopyText(h); };
            _recent.Children.Add(dot);
        }
    }

    async Task Pick()
    {
        var c = await Panel.WhileHidden(() => ScreenPick.PickColor(Loc.T("color.pick.hint")));
        if (c == null) return;
        SetColor(c.Value, remember: true);
        AppRef.CopyText(ColorText.Hex(c.Value)); // picking is for using: the HEX goes on the clipboard at once
    }

    // ---------- palette ----------

    UIElement PaletteCard()
    {
        var sp = new StackPanel();
        var buttons = new WrapPanel();
        void Btn(Border b) { b.Margin = new Thickness(0, 0, 6, 0); buttons.Children.Add(b); }
        Btn(Ui.Button(Loc.T("color.fromScreen"), () => _ = FromScreen(), Ui.GScreen, accent: true));
        Btn(Ui.Button(Loc.T("color.fromArea"), () => _ = FromArea(), Ui.GSelect));
        Btn(Ui.Button(Loc.T("color.fromImage"), FromFile, Ui.GPicture, tip: Loc.T("color.fromImage.tip")));
        sp.Children.Add(buttons);

        _palette = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        _paletteHint = new TextBlock { Text = Loc.T("color.palette.hint"), FontFamily = Ui.Font, FontSize = 11.5, Foreground = Ui.B("TextFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 0, 2) };
        sp.Children.Add(_paletteHint);
        sp.Children.Add(_palette);

        _paletteActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        Border copyAll = null;
        copyAll = Ui.Button(Loc.T("color.copyAll"), () =>
        {
            var m = new ContextMenu { PlacementTarget = copyAll, Placement = PlacementMode.Bottom };
            void Add(string t, Func<string> f) { var mi = new MenuItem { Header = t }; mi.Click += (_, _) => AppRef.CopyText(f()); m.Items.Add(mi); }
            Add(Loc.T("color.copy.hexList"), () => string.Join(", ", _swatches.Select(s => ColorText.Hex(s.Color))));
            Add(Loc.T("color.copy.css"), () => ":root {\n" + string.Join("\n", _swatches.Select((s, i) => $"  --color-{i + 1}: {ColorText.Hex(s.Color)};")) + "\n}");
            Add(Loc.T("color.copy.json"), () => "[" + string.Join(", ", _swatches.Select(s => $"\"{ColorText.Hex(s.Color)}\"")) + "]");
            m.IsOpen = true;
        }, Ui.GCopy);
        var savePng = Ui.Button(Loc.T("color.savePng"), SavePalettePng, Ui.GSave);
        savePng.Margin = new Thickness(6, 0, 0, 0);
        _paletteActions.Children.Add(copyAll);
        _paletteActions.Children.Add(savePng);
        sp.Children.Add(_paletteActions);
        return Ui.Card(sp, 12, new Thickness(12));
    }

    async Task FromScreen()
    {
        var img = await Panel.WhileHidden(() => Task.FromResult(ScreenPick.CaptureMonitorAtCursor()));
        await Analyze(img);
    }

    async Task FromArea()
    {
        var r = await Panel.WhileHidden(() => ScreenPick.SelectRegion(Loc.T("color.area.hint")));
        if (r != null) await Analyze(r.Image);
    }

    void FromFile()
    {
        // the clipboard image first; otherwise ask for a file
        BitmapSource img = null;
        try { if (Clipboard.ContainsImage()) { img = Clipboard.GetImage(); img?.Freeze(); } } catch { }
        if (img != null) { _ = Analyze(img); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("scan.filter") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff" };
        Panel.KeepOpen++;
        try { if (dlg.ShowDialog(Panel) != true) return; }
        finally { Panel.KeepOpen--; }
        AnalyzeFile(dlg.FileName);
    }

    void AnalyzeFile(string path)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = 800; // plenty for a palette, keeps memory low
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            _ = Analyze(bi);
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    async Task Analyze(BitmapSource img)
    {
        _paletteHint.Text = Loc.T("color.working");
        _paletteHint.Visibility = Visibility.Visible;
        try { _swatches = await Task.Run(() => Palette.Extract(img, 10)); }
        catch (Exception ex) { App.LogError(ex); _swatches = new(); }
        if (Panel == null || !Panel.IsLoaded) return;
        ShowPalette();
    }

    void ShowPalette()
    {
        _palette.Children.Clear();
        _palette.ColumnDefinitions.Clear();
        _palette.RowDefinitions.Clear();
        if (_swatches.Count == 0) { _paletteHint.Text = Loc.T("color.palette.none"); return; }
        _paletteHint.Visibility = Visibility.Collapsed;
        _paletteActions.Visibility = Visibility.Visible;
        int cols = Math.Min(5, _swatches.Count);
        for (int k = 0; k < cols; k++) _palette.ColumnDefinitions.Add(new ColumnDefinition());
        int rows = (_swatches.Count + cols - 1) / cols;
        _palette.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int k = 0; k < rows; k++) _palette.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // how much of the area each colour covers, as one proportional strip
        var strip = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 7) };
        double total = _swatches.Sum(x => x.Share);
        for (int i = 0; i < _swatches.Count; i++)
        {
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.004, _swatches[i].Share / total), GridUnitType.Star) });
            var seg = new Border { Background = new SolidColorBrush(_swatches[i].Color), ToolTip = Loc.F("color.swatch.tip", ColorText.Hex(_swatches[i].Color), _swatches[i].Share * 100) };
            Grid.SetColumn(seg, i);
            strip.Children.Add(seg);
        }
        strip.Loaded += (_, _) => strip.Clip = new RectangleGeometry(new Rect(0, 0, strip.ActualWidth, strip.ActualHeight), 4, 4);
        Grid.SetColumnSpan(strip, cols);
        _palette.Children.Add(strip);

        for (int i = 0; i < _swatches.Count; i++)
        {
            var s = _swatches[i];
            var hex = ColorText.Hex(s.Color);
            var txt = Ui.Text(hex.TrimStart('#'), 9, ColorText.On(s.Color), FontWeights.SemiBold);
            txt.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            txt.HorizontalAlignment = HorizontalAlignment.Center;
            txt.VerticalAlignment = VerticalAlignment.Bottom;
            txt.Margin = new Thickness(0, 0, 0, 3);
            txt.Opacity = 0.85;
            var sw = new Border
            {
                Height = 32, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(s.Color), Child = txt,
                BorderBrush = Ui.Hex("#22FFFFFF"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
                ToolTip = Loc.F("color.swatch.tip", hex, s.Share * 100),
            };
            int col = i % cols;
            sw.Margin = new Thickness(col == 0 ? 0 : 2.5, 0, col == cols - 1 ? 0 : 2.5, 5);
            sw.MouseEnter += (_, _) => sw.BorderBrush = Brushes.White;
            sw.MouseLeave += (_, _) => sw.BorderBrush = Ui.Hex("#22FFFFFF");
            var c = s.Color;
            sw.MouseLeftButtonUp += (_, _) => { SetColor(c, true); AppRef.CopyText(hex); };
            Grid.SetColumn(sw, col);
            Grid.SetRow(sw, 1 + i / cols);
            _palette.Children.Add(sw);
            Ui.FadeIn(sw, 120 + i * 25);
        }
    }

    void SavePalettePng()
    {
        if (_swatches.Count == 0) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = Loc.T("color.paletteFile") + ".png", Filter = "PNG|*.png" };
        Panel.KeepOpen++;
        try
        {
            if (dlg.ShowDialog(Panel) != true) return;
            int cw = 160, ch = 220;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                for (int i = 0; i < _swatches.Count; i++)
                {
                    var s = _swatches[i];
                    dc.DrawRectangle(new SolidColorBrush(s.Color), null, new Rect(i * cw, 0, cw, ch));
                    var ft = new FormattedText(ColorText.Hex(s.Color), Loc.Culture, FlowDirection.LeftToRight, new Typeface("Consolas"), 18, ColorText.On(s.Color), 1.0);
                    dc.DrawText(ft, new Point(i * cw + (cw - ft.Width) / 2, ch - 36));
                }
            }
            var rt = new RenderTargetBitmap(cw * _swatches.Count, ch, 96, 96, PixelFormats.Pbgra32);
            rt.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rt));
            using var fs = File.Create(dlg.FileName);
            enc.Save(fs);
        }
        catch (Exception ex) { App.LogError(ex); }
        finally { Panel.KeepOpen--; }
    }

    public override bool AcceptsDrop(IDataObject d) => d.GetDataPresent(DataFormats.FileDrop);
    public override void Dropped(IDataObject d) { if (d.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) AnalyzeFile(f[0]); }
    public override void Closed() { S.Save(); _swatches = null; }
}
