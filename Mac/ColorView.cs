using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SkiaSharp;

namespace Toolbelt;

/// <summary>Colour: pick any pixel on the screen (HEX / RGB / HSL), and pull the 10 main colours (a theme) out of the screen or an area.</summary>
public sealed class ColorView : ToolView
{
    public override string Key => "color";
    public override string Title => Loc.T("tool.color");
    public override string IconData => Icons.Drop;

    Color _cur;
    Border _swatch, _permission;
    TextBox _hex;
    TextBlock _rgb, _hsl, _paletteHint;
    WrapPanel _recent;
    StackPanel _palette;
    Control _paletteActions;
    Viewbox _pipette;
    List<Palette.Swatch> _swatches = new();
    bool _settingHex;

    Settings S => AppRef.S;

    public override Control Body()
    {
        var cap = Ui.Text(Loc.T("color.palette"), 10.5, Ui.B("Lavender"), FontWeight.Bold);
        cap.Margin = new Thickness(2, 14, 0, 7);
        _permission = new Border { IsVisible = false, Margin = new Thickness(0, 0, 0, 10) };
        var sp = new StackPanel { Margin = new Thickness(16, 12, 16, 14), Children = { _permission, PickerCard(), cap, PaletteCard() } };
        SetColor(S.RecentColors.Count > 0 && ColorText.TryParse(S.RecentColors[0], out var c0) ? c0 : Color.FromRgb(0x8B, 0x6C, 0xFF), remember: false);
        return Ui.Scroll(sp);
    }

    /// <summary>Without the Screen Recording permission macOS only gives an empty desktop: explain instead.</summary>
    bool MaySeeScreen()
    {
        bool ok = MacNative.CanSeeScreen;
        _permission.Child = ok ? null : Permission.Screen(AppRef);
        _permission.IsVisible = !ok;
        return ok;
    }

    // ---------- picker ----------

    Control PickerCard()
    {
        // the swatch (the pick button) sits on the side nearest the dock, so the mouse travels as little as possible
        bool swatchLeft = S.Edge == DockEdge.Left;
        // click it, then click any colour on the screen
        _pipette = Ui.Icon(Icons.Pipette, 22, Brushes.White, 2);
        _pipette.HorizontalAlignment = HorizontalAlignment.Center;
        _swatch = Ui.Tip(new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(14), BorderBrush = Ui.Hex("#22FFFFFF"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Cursor = new Cursor(StandardCursorType.Hand), Child = _pipette,
        }, Loc.T("color.pick.tip"));
        _swatch.PointerEntered += (_, _) => _swatch.BorderBrush = Brushes.White;
        _swatch.PointerExited += (_, _) => _swatch.BorderBrush = Ui.Hex("#22FFFFFF");
        Ui.OnClick(_swatch, async _ => await Pick());

        var (hexBox, hex) = Ui.Input("", "#RRGGBB", 30);
        hex.FontFamily = Ui.Mono; hex.FontSize = 14; hex.FontWeight = FontWeight.SemiBold; hex.MaxLength = 7;
        _hex = hex;
        hex.TextChanged += (_, _) => { if (!_settingHex && ColorText.TryParse(hex.Text, out var c)) SetColor(c, remember: false, fromHex: true); };
        hex.LostFocus += (_, _) => { if (ColorText.TryParse(hex.Text, out var c)) Remember(c); };
        var copyHex = Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => AppRef.CopyText(ColorText.Hex(_cur)), 30, 14, Ui.B("Lavender"));
        copyHex.Margin = new Thickness(4, 0, 0, 0);

        // short values; a click copies the CSS form
        var chips = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0) };
        chips.Children.Add(Chip("RGB", out _rgb, () => AppRef.CopyText(ColorText.Rgb(_cur)), new Thickness(0, 0, 3, 0)));
        chips.Children.Add(Chip("HSL", out _hsl, () => AppRef.CopyText(ColorText.Hsl(_cur)), new Thickness(3, 0, 0, 0)));
        _recent = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var rows = new StackPanel { Margin = swatchLeft ? new Thickness(12, 0, 0, 0) : new Thickness(0, 0, 12, 0), Children = { Ui.Cols("*,Auto", hexBox, copyHex), chips, _recent } };
        RefreshRecent();
        return Ui.Card(swatchLeft ? Ui.Cols("Auto,*", _swatch, rows) : Ui.Cols("*,Auto", rows, _swatch), 12, new Thickness(12));
    }

    static Border Chip(string label, out TextBlock value, Action copy, Thickness margin)
    {
        value = Ui.Text("", 11);
        value.FontFamily = Ui.Mono;
        var row = Ui.Row(6, Ui.Text(label, 9.5, Ui.B("TextFaint"), FontWeight.Bold), value);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Ui.Clickable(row, copy, Loc.T("common.copy"), 8, Ui.B("Bg0"), Ui.B("CardHover"), Ui.B("CardPress"));
        b.Height = 26; b.Margin = margin; b.BorderBrush = Ui.B("Line"); b.BorderThickness = new Thickness(1);
        return b;
    }

    void SetColor(Color c, bool remember, bool fromHex = false)
    {
        _cur = c;
        _swatch.Background = new SolidColorBrush(c);
        if (!fromHex) { _settingHex = true; _hex.Text = ColorText.Hex(c); _settingHex = false; }
        _rgb.Text = $"{c.R} {c.G} {c.B}";
        _hsl.Text = ColorText.HslShort(c);
        ((Avalonia.Controls.Shapes.Path)((Canvas)_pipette.Child).Children[0]).Stroke = ColorText.On(c);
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
            var dot = Ui.Tip(new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 5, 4),
                BorderBrush = Ui.Hex("#33FFFFFF"), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand),
            }, h);
            Ui.OnClick(dot, _ => { SetColor(c, false); AppRef.CopyText(h); });
            _recent.Children.Add(dot);
        }
    }

    internal async Task Pick()
    {
        if (!MaySeeScreen()) return;
        var c = await Panel.WhileHidden(() => ScreenPick.PickColor(Loc.T("color.pick.hint")));
        if (c == null || Panel.IsClosed) return;
        SetColor(c.Value, remember: true);
        AppRef.CopyText(ColorText.Hex(c.Value)); // picking is for using: the HEX goes on the clipboard at once
    }

    // ---------- palette ----------

    Control PaletteCard()
    {
        var buttons = Ui.Row(6,
            Ui.Button(Loc.T("color.fromScreen"), () => _ = FromScreen(), Ui.GScreen, accent: true),
            Ui.Button(Loc.T("color.fromArea"), () => _ = FromArea(), Ui.GSelect),
            Ui.Button(Loc.T("color.fromImage"), FromFile, Ui.GPicture, tip: Loc.T("color.fromImage.tip")));
        _paletteHint = Ui.Wrapped(Loc.T("color.palette.hint"), 11.5, Ui.B("TextFaint"));
        _paletteHint.Margin = new Thickness(2, 10, 0, 2);
        _palette = new StackPanel { Margin = new Thickness(0, 10, 0, 0), IsVisible = false };

        Border copyAll = null;
        copyAll = Ui.Button(Loc.T("color.copyAll"), () => Ui.Menu()
            .Add(Loc.T("color.copy.hexList"), () => AppRef.CopyText(string.Join(", ", _swatches.Select(s => ColorText.Hex(s.Color)))))
            .Add(Loc.T("color.copy.css"), () => AppRef.CopyText(":root {\n" + string.Join("\n", _swatches.Select((s, i) => $"  --color-{i + 1}: {ColorText.Hex(s.Color)};")) + "\n}"))
            .Add(Loc.T("color.copy.json"), () => AppRef.CopyText("[" + string.Join(", ", _swatches.Select(s => $"\"{ColorText.Hex(s.Color)}\"")) + "]"))
            .Show(copyAll), Ui.GCopy);
        _paletteActions = Ui.Row(6, copyAll, Ui.Button(Loc.T("color.savePng"), SavePalettePng, Ui.GSave));
        _paletteActions.Margin = new Thickness(0, 5, 0, 0);
        _paletteActions.IsVisible = false;
        return Ui.Card(new StackPanel { Children = { buttons, _paletteHint, _palette, _paletteActions } }, 12, new Thickness(12));
    }

    async Task FromScreen()
    {
        if (!MaySeeScreen()) return;
        if (await Panel.WhileHidden(MacCapture.AtCursor) is { } p) await Analyze(p); else Panel.Toast(Loc.T("mac.screen.failed"));
    }

    async Task FromArea()
    {
        if (!MaySeeScreen()) return;
        if (await Panel.WhileHidden(() => ScreenPick.SelectRegion(Loc.T("color.area.hint"))) is { } p) await Analyze(p);
    }

    async void FromFile()
    {
        // the clipboard image first; otherwise ask for a file
        try { if (MacBoard.Types() is var t && !MacBoard.HasFiles(t) && MacBoard.HasImage(t) && Pix.Decode(MacBoard.Image(), 1200) is { } img) { await Analyze(img); return; } }
        catch (Exception ex) { App.LogError(ex); }
        if (await Panel.Ask(() => Files.PickFile(Panel, Loc.T("color.fromImage"), Files.Images)) is { } f && !Panel.IsClosed) await Analyze(Pix.Load(f, 1200));
    }

    async Task Analyze(Pix img)
    {
        if (Panel.IsClosed) return;
        _paletteHint.IsVisible = true;
        if (img == null) { _paletteHint.Text = Loc.T("scan.badFile"); return; }
        _paletteHint.Text = Loc.T("color.working");
        try { _swatches = await Task.Run(() => Palette.Extract(img.Bgra, img.Width, img.Height, 10)); }
        catch (Exception ex) { App.LogError(ex); _swatches = new(); }
        if (!Panel.IsClosed) ShowPalette();
    }

    void ShowPalette()
    {
        _palette.Children.Clear();
        bool any = _swatches.Count > 0;
        _palette.IsVisible = _paletteActions.IsVisible = any;
        _paletteHint.IsVisible = !any;
        if (!any) { _paletteHint.Text = Loc.T("color.palette.none"); return; }

        // how much of the area each colour covers, as one proportional strip
        double total = _swatches.Sum(x => x.Share);
        var strip = new Grid { Height = 6 };
        for (int i = 0; i < _swatches.Count; i++)
        {
            strip.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0.004, _swatches[i].Share / total), GridUnitType.Star));
            var seg = Ui.Tip(new Border { Background = new SolidColorBrush(_swatches[i].Color) }, Loc.F("color.swatch.tip", ColorText.Hex(_swatches[i].Color), _swatches[i].Share * 100));
            Grid.SetColumn(seg, i);
            strip.Children.Add(seg);
        }
        _palette.Children.Add(new Border { Child = strip, CornerRadius = new CornerRadius(3), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 7) });

        var grid = new UniformGrid { Columns = Math.Min(5, _swatches.Count), Margin = new Thickness(-2.5, 0) };
        foreach (var s in _swatches)
        {
            var hex = ColorText.Hex(s.Color);
            var txt = Ui.Text(hex.TrimStart('#'), 9, ColorText.On(s.Color), FontWeight.SemiBold);
            txt.FontFamily = Ui.Mono; txt.Opacity = 0.85; txt.Margin = new Thickness(0, 0, 0, 3);
            txt.HorizontalAlignment = HorizontalAlignment.Center; txt.VerticalAlignment = VerticalAlignment.Bottom;
            var sw = Ui.Tip(new Border
            {
                Height = 32, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(s.Color), Child = txt, Margin = new Thickness(2.5, 0, 2.5, 5),
                BorderBrush = Ui.Hex("#22FFFFFF"), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand),
            }, Loc.F("color.swatch.tip", hex, s.Share * 100));
            sw.PointerEntered += (_, _) => sw.BorderBrush = Brushes.White;
            sw.PointerExited += (_, _) => sw.BorderBrush = Ui.Hex("#22FFFFFF");
            Ui.OnClick(sw, _ => { SetColor(s.Color, true); AppRef.CopyText(hex); });
            grid.Children.Add(sw);
        }
        _palette.Children.Add(grid);
        Ui.FadeIn(grid);
    }

    /// <summary>The palette as a picture: one column per colour with its HEX code.</summary>
    internal static byte[] PalettePng(List<Palette.Swatch> colors)
    {
        const int cw = 160, ch = 220;
        using var bmp = new SKBitmap(cw * colors.Count, ch);
        using var c = new SKCanvas(bmp);
        using var face = SKTypeface.FromFamilyName("Menlo") ?? SKTypeface.Default;
        using var font = new SKFont(face, 18) { Edging = SKFontEdging.Antialias };
        for (int i = 0; i < colors.Count; i++)
        {
            var s = colors[i].Color;
            using var fill = new SKPaint { Color = new SKColor(s.R, s.G, s.B) };
            c.DrawRect(i * cw, 0, cw, ch, fill);
            using var ink = new SKPaint { Color = ColorText.On(s) == Brushes.White ? SKColors.White : new SKColor(0x1A, 0x1B, 0x2E), IsAntialias = true };
            c.DrawText(ColorText.Hex(s), i * cw + cw / 2f, ch - 20, SKTextAlign.Center, font, ink);
        }
        c.Flush();
        using var d = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return d.ToArray();
    }

    async void SavePalettePng()
    {
        if (_swatches.Count == 0) return;
        var list = _swatches;
        var to = await Panel.Ask(() => Files.SavePng(Panel, Loc.T("color.paletteFile") + ".png"));
        try { if (to != null) File.WriteAllBytes(to, PalettePng(list)); }
        catch (Exception ex) { App.LogError(ex); Panel.Toast(Loc.T("mac.saveFailed")); }
    }

    public override bool AcceptsDrop(IDataTransfer d) => !AppRef.ShelfDragging && HasFiles(d);
    public override void Dropped(IDataTransfer d) { if (DroppedFiles(d) is { Count: > 0 } f) _ = Analyze(Pix.Load(f[0], 1200)); }
    public override void Closed() => S.Save();
}
