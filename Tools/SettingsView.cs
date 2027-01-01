using WKey = System.Windows.Input.Key;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Creaps.Updates;

namespace Toolbelt;

/// <summary>Settings (the dock's gear). Every change is applied and saved at once.</summary>
public sealed class SettingsView : ToolView
{
    public override string Key => "settings";
    public override string Title => Loc.T("settings.title");
    public override string IconData => "";
    public override string IconGlyph => Ui.GSettings;

    Settings S => AppRef.S;
    StackPanel _sp;
    TextBlock _hotkeyText, _hotkeyStatus, _diskText;
    Border _hotkeyBox;
    bool _recording;
    Border _restartRow;

    public override bool TakesKeys => _recording;

    int _tab = NextTab;
    ScrollViewer _scroll;
    /// <summary>The tab the next settings window opens on (then back to General).</summary>
    public static int NextTab;

    /// <summary>Tabs: General, then one per tool, so each page stays short.</summary>
    public override UIElement Body()
    {
        NextTab = 0;
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        var tabs = Ui.Segmented(new[] { Loc.T("settings.tab.general"), Loc.T("tool.clipboard"), Loc.T("tool.scan"), Loc.T("tool.shelf"), Loc.T("settings.tab.memory") }, _tab, i => { _tab = i; Build(); }, itemPad: 4, stretch: true);
        tabs.Margin = new Thickness(16, 10, 16, 4);
        g.Children.Add(tabs);
        _sp = new StackPanel { Margin = new Thickness(16, 4, 14, 16) };
        _scroll = new ScrollViewer { Content = _sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) };
        Grid.SetRow(_scroll, 1);
        g.Children.Add(_scroll);
        Build();
        return g;
    }

    void Build()
    {
        if (_recording) { StopRecording(); AppRef.ResumeHotkey(); }
        CreapsHub.Changed -= OnHubChanged;
        _hubHost = null;
        _sp.Children.Clear();
        _scroll.ScrollToTop();
        switch (_tab)
        {
            case 1: ClipTab(); break;
            case 2: ScanTab(); break;
            case 3: ShelfTab(); break;
            case 4: MemoryTab(); break;
            default: GeneralTab(); break;
        }
        foreach (UIElement c in _sp.Children) Ui.FadeIn(c, 110, 0);
    }

    void GeneralTab()
    {
        Row(Loc.T("settings.hotkey"), Loc.T("settings.hotkey.desc"), HotkeyControl());
        _hotkeyStatus = Ui.Text("", 11, Ui.B("Danger"));
        _hotkeyStatus.Margin = new Thickness(0, -4, 0, 6);
        _hotkeyStatus.TextWrapping = TextWrapping.Wrap;
        _sp.Children.Add(_hotkeyStatus);
        if (!AppRef.HotkeyOk) _hotkeyStatus.Text = Loc.T("settings.hotkey.inUse");
        _hotkeyStatus.Visibility = _hotkeyStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Row(Loc.T("settings.hotkeyAction"), null, Ui.Dropdown(new[] { Loc.T("settings.hotkeyAction.dock"), Loc.T("settings.hotkeyAction.last") },
            S.HotkeyOpensLastTool ? 1 : 0, i => { S.HotkeyOpensLastTool = i == 1; S.Save(); }, 140));
        Row(Loc.T("settings.dockKeys"), Loc.T("settings.dockKeys.desc"), Ui.Toggle(S.DockKeys, v => { S.DockKeys = v; S.Save(); AppRef.Dock.Refresh(); }));
        Row(Loc.T("settings.tools"), Loc.T("settings.tools.desc"), new Border());
        _tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _sp.Children.Add(_tools);
        PaintTools();
        Row(Loc.T("settings.edge"), null, Ui.Segmented(new[] { Loc.T("dock.edge.left"), Loc.T("dock.edge.bottom"), Loc.T("dock.edge.right") },
            S.Edge switch { DockEdge.Left => 0, DockEdge.Bottom => 1, _ => 2 },
            i => AppRef.Dock.SetEdge(i switch { 0 => DockEdge.Left, 1 => DockEdge.Bottom, _ => DockEdge.Right })));
        Row(Loc.T("settings.startup"), Loc.T("settings.startup.desc"), Ui.Toggle(S.StartWithWindows, v => { S.StartWithWindows = v; Settings.ApplyStartup(v); S.Save(); }));
        Row(Loc.T("settings.language"), null, Ui.Dropdown(new[] { Loc.T("settings.language.system"), "English", "T\u00fcrk\u00e7e" },
            S.Language switch { "en" => 1, "tr" => 2, _ => 0 },
            i => { S.Language = i switch { 1 => "en", 2 => "tr", _ => "" }; S.Save(); _restartRow.Visibility = Visibility.Visible; }, 150));
        var restart = Ui.Button(Loc.T("settings.restart"), App.Restart, Ui.GRefresh, accent: true, height: 26);
        restart.HorizontalAlignment = HorizontalAlignment.Right;
        _restartRow = new Border { Child = restart, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
        _sp.Children.Add(_restartRow);
        AboutBlock();
    }

    WrapPanel _tools;

    /// <summary>The tools as chips: a click takes one off the dock or puts it back.</summary>
    void PaintTools()
    {
        _tools.Children.Clear();
        foreach (var t in ToolList.All)
        {
            bool on = ToolList.IsShown(S, t.Key);
            var chip = Ui.Clickable(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new Border { Child = Ui.Icon(t.Icon, 14, Ui.B(on ? "Lavender" : "TextFaint"), 1.9), Margin = new Thickness(0, 0, 6, 0) }, Ui.Text(Loc.T(t.Name), 12, Ui.B(on ? "Text" : "TextFaint")) },
            }, () =>
            {
                if (!ToolList.Show(S, t.Key, !on)) { Panel.Toast(Loc.T("settings.tools.last")); return; }
                S.Save();
                AppRef.Dock.Refresh();
                AppRef.RegisterDictateHotkey();
                PaintTools();
            }, Loc.T(on ? "settings.tools.hide" : "settings.tools.show"), 8, Ui.B(on ? "AccentSoft" : "Bg0"));
            chip.Height = 28;
            chip.Padding = new Thickness(9, 0, 10, 0);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.BorderThickness = new Thickness(1);
            chip.BorderBrush = Ui.B(on ? "Accent" : "Line");
            _tools.Children.Add(chip);
        }
    }

    void ClipTab()
    {
        Row(Loc.T("settings.clip.save"), Loc.T("settings.clip.save.desc"), Ui.Toggle(S.SaveHistory, v => { S.SaveHistory = v; S.Save(); }));
        Row(Loc.T("settings.clip.keep"), Loc.T("settings.clip.keep.desc"), Ui.Dropdown(
            new[] { Loc.T("settings.clip.keep.session"), Loc.T("settings.clip.keep.day"), Loc.T("settings.clip.keep.week"), Loc.T("settings.clip.keep.month"), Loc.T("settings.clip.keep.forever") },
            (int)S.Retention, i => { S.Retention = (Retention)i; S.Save(); AppRef.Store.ApplyRetention(); }, 150));
        int[] limits = { 50, 100, 200, 500, 1000 };
        Row(Loc.T("settings.clip.limit"), Loc.T("settings.clip.limit.desc"), Ui.Dropdown(limits.Select(n => n.ToString()).ToArray(),
            Math.Max(0, Array.IndexOf(limits, S.HistoryLimit)), i => { S.HistoryLimit = limits[i]; S.Save(); }, 76));
        Row(Loc.T("settings.clip.images"), null, Ui.Toggle(S.KeepImages, v => { S.KeepImages = v; S.Save(); }));
        int[] quotas = { 50, 100, 200, 500, 1000 };
        Row(Loc.T("settings.clip.quota"), Loc.T("settings.clip.quota.desc"), Ui.Dropdown(quotas.Select(n => n >= 1000 ? "1 GB" : n + " MB").ToArray(),
            Math.Max(0, Array.IndexOf(quotas, S.ImageQuotaMB)), i => { S.ImageQuotaMB = quotas[i]; S.Save(); }, 84));
        Row(Loc.T("settings.clip.sensitive"), Loc.T("settings.clip.sensitive.desc"), Ui.Dropdown(
            new[] { Loc.T("settings.clip.sensitive.off"), Loc.T("settings.clip.sensitive.expire"), Loc.T("settings.clip.sensitive.skip") },
            (int)S.Sensitive, i => { S.Sensitive = (SensitiveMode)i; S.Save(); }, 150));
        Row(Loc.T("settings.clip.paste"), Loc.T("settings.clip.paste.desc"), Ui.Toggle(S.PasteDirectly, v => { S.PasteDirectly = v; S.Save(); }));
        Border add = null;
        add = Ui.Button(Loc.T("settings.clip.exclude.add"), () => ShowAppPicker(add), Ui.GAdd, height: 26);
        Row(Loc.T("settings.clip.exclude"), Loc.T("settings.clip.exclude.desc"), add);
        _exChips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _sp.Children.Add(_exChips);
        RefreshExcluded();
        var clear = Ui.Button(Loc.T("clip.clear.unpinned"), () => { AppRef.Store.Clear(false); UpdateDisk(); Panel.Toast(Loc.T("settings.cleared")); }, Ui.GDelete, height: 26);
        _diskText = Ui.Text("", 11, Ui.B("TextFaint"));
        UpdateDisk();
        Row(Loc.T("settings.clip.clear"), null, clear, _diskText);
    }

    void ScanTab()
    {
        Row(Loc.T("settings.scan.auto"), Loc.T("settings.scan.auto.desc"), Ui.Toggle(S.AutoQr, v => { S.AutoQr = v; S.Save(); }));
        Row(Loc.T("settings.scan.onOpen"), Loc.T("settings.scan.onOpen.desc"), Ui.Toggle(S.ScanOnOpen, v => { S.ScanOnOpen = v; S.Save(); }));
        // the text-reading language: only when Windows has more than one recognizer to choose from
        var langs = OcrService.Installed();
        if (langs.Count > 1)
        {
            var names = new[] { Loc.T("settings.scan.ocrLang.auto") }.Concat(langs.Select(LanguageName)).ToArray();
            int sel = 1 + langs.FindIndex(t => string.Equals(t, S.OcrLanguage, StringComparison.OrdinalIgnoreCase));
            Row(Loc.T("settings.scan.ocrLang"), Loc.T("settings.scan.ocrLang.desc"), Ui.Dropdown(names, sel,
                i => { S.OcrLanguage = i == 0 ? "" : langs[i - 1]; S.Save(); }, 150));
        }
    }

    static string LanguageName(string tag)
    {
        try { return Loc.Cap(new Windows.Globalization.Language(tag).NativeName); } catch { return tag; }
    }

    void ShelfTab()
    {
        Row(Loc.T("settings.shelf.keep"), Loc.T("settings.shelf.keep.desc"), Ui.Toggle(S.ShelfKeep, v => { S.ShelfKeep = v; S.Save(); }));
    }

    void MemoryTab()
    {
        Part("programs", MemoryParts.Programs);
        Part("cache", MemoryParts.Cache);
        Part("writes", MemoryParts.Writes);
        _sp.Children.Add(new TextBlock { Text = Loc.T("settings.memory.about"), FontFamily = Ui.Font, FontSize = 11, Foreground = Ui.B("TextFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });

        void Part(string name, MemoryParts part) => Row(Loc.T("settings.memory." + name), Loc.T("settings.memory." + name + ".desc"), Ui.Toggle(S.MemoryParts.HasFlag(part), v =>
        {
            var now = v ? S.MemoryParts | part : S.MemoryParts & ~part;
            if (now == MemoryParts.None) { Panel.Toast(Loc.T("settings.memory.last")); Build(); return; }
            S.MemoryParts = now;
            S.Save();
        }));
    }

    void AboutBlock()
    {
        Section(Loc.T("settings.about"));
        var about = new StackPanel();
        about.Children.Add(Ui.Text($"{AppPaths.Name} {Updates.Installed?.Version ?? AppPaths.Version}", 12.5, Ui.B("Text"), FontWeights.SemiBold));
        var status = Ui.Text(Updates.Installed == null ? Loc.T("settings.updates.devbuild") : "© 2026 Onur AVCI · Creaps", 11, Ui.B("TextFaint"));
        about.Children.Add(status);
        var folder = Ui.Button(Loc.T("settings.dataFolder"), () =>
        {
            try { Directory.CreateDirectory(AppPaths.Data); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Data}\"") { UseShellExecute = true }); } catch { }
        }, Ui.GFolder, height: 26);
        if (Updates.Installed != null)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var check = Ui.Button(Loc.T("settings.updates.check"), () => Updates.Check(S, manual: true, msg => status.Text = msg), Ui.GRefresh, height: 26);
            check.Margin = new Thickness(0, 0, 6, 0);
            buttons.Children.Add(check);
            buttons.Children.Add(folder);
            Row(null, null, buttons, about);
            Row(Loc.T("settings.updates.auto"), Loc.T("settings.updates.auto.desc"), Ui.Toggle(S.CheckForUpdatesAutomatically, v => { S.CheckForUpdatesAutomatically = v; S.Save(); }));
        }
        else Row(null, null, folder, about);
        CreapsBlock();
    }

    // ---------- Creaps: Hub, feedback, coffee ----------

    Border _hubHost;
    TextBlock _hubNote;
    /// <summary>Tests only: shows the coffee button although it is off, to check its design.</summary>
    internal static bool PreviewCoffee { get; set; }

    void CreapsBlock()
    {
        Section("Creaps");
        var wrap = new WrapPanel();
        _hubHost = new Border { Margin = new Thickness(0, 0, 6, 6) };
        wrap.Children.Add(_hubHost);
        var mail = PathButton(Loc.T("creaps.feedback"), Icons.Mail, CreapsHub.SendFeedback, Loc.T("creaps.feedback.tip"));
        mail.Margin = new Thickness(0, 0, 6, 6);
        wrap.Children.Add(mail);
        var coffee = CoffeeButton();
        coffee.Margin = new Thickness(0, 0, 6, 6);
        coffee.Visibility = CreapsLinks.CoffeeEnabled || PreviewCoffee ? Visibility.Visible : Visibility.Collapsed;
        wrap.Children.Add(coffee);
        _sp.Children.Add(wrap);
        _hubNote = new TextBlock { FontFamily = Ui.Font, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, -2, 0, 4), Visibility = Visibility.Collapsed };
        _sp.Children.Add(_hubNote);
        CreapsHub.Changed -= OnHubChanged;
        CreapsHub.Changed += OnHubChanged;
        PaintHub();
    }

    void OnHubChanged()
    {
        if (_hubHost == null || Panel == null || !Panel.IsLoaded) return;
        PaintHub();
        if (CreapsHub.Message != null && !CreapsHub.Installing)
        {
            _hubNote.Text = CreapsHub.Message;
            _hubNote.Foreground = CreapsHub.Failed ? Ui.B("Danger") : Ui.B("TextDim");
            _hubNote.Visibility = Visibility.Visible;
        }
        else _hubNote.Visibility = Visibility.Collapsed;
    }

    /// <summary>"Open Creaps Hub" when it is installed, else "Install Creaps Hub"; while installing, a quiet busy button.</summary>
    void PaintHub()
    {
        Border b;
        if (CreapsHub.Installing)
        {
            string t = CreapsHub.Percent >= 0 ? Loc.F("creaps.hub.downloading", CreapsHub.Percent) : Loc.T("creaps.hub.installing");
            b = PathButton(t, Icons.Hub, null, null);
            b.Opacity = 0.75;
            b.Cursor = Cursors.Wait;
        }
        else if (CreapsLinks.HubInstalled) b = PathButton(Loc.T("creaps.hub.open"), Icons.Hub, () => { if (!CreapsLinks.OpenHub()) CreapsHub.Install(); }, Loc.T("creaps.hub.tip"));
        else b = PathButton(Loc.T("creaps.hub.install"), Icons.Hub, CreapsHub.Install, Loc.T("creaps.hub.tip"));
        _hubHost.Child = b;
    }

    /// <summary>A quiet card button with a line icon in front.</summary>
    static Border PathButton(string text, string icon, Action click, string tip)
    {
        var b = Ui.Button(text, click, null, tip: tip, height: 26);
        ((StackPanel)b.Child).Children.Insert(0, new Border { Child = Ui.Icon(icon, 13, Ui.B("Lavender"), 1.9), Margin = new Thickness(0, 0, 6, 0) });
        return b;
    }

    /// <summary>"Buy me a coffee": small, warm amber on the dark card colours, a cup in front.</summary>
    static Border CoffeeButton()
    {
        var warm = Ui.Hex("#FFC285");
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new Border { Child = Ui.Icon(Icons.Cup, 14, warm, 1.8), Margin = new Thickness(0, 0, 6, 0) });
        sp.Children.Add(Ui.Text(Loc.T("creaps.coffee"), 12, warm, FontWeights.SemiBold));
        var b = Ui.Clickable(sp, CreapsHub.BuyCoffee, null, 8, Ui.Hex("#2B2026"), Ui.Hex("#382830"), Ui.Hex("#45303A"));
        b.Height = 26;
        b.Padding = new Thickness(10, 0, 11, 0);
        b.BorderBrush = Ui.Hex("#5C3E3A");
        b.BorderThickness = new Thickness(1);
        return b;
    }

    // ---------- ignored apps: picked from the running apps, shown with their icons ----------

    WrapPanel _exChips;

    void RefreshExcluded()
    {
        _exChips.Children.Clear();
        _exChips.Visibility = S.ExcludedApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var name in S.ExcludedApps.ToList())
        {
            S.ExcludedAppPaths.TryGetValue(name, out var exe);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(AppIcon(exe, 16));
            var t = Ui.Text(name, 11.5, Ui.B("Text"));
            t.Margin = new Thickness(6, 0, 4, 0);
            sp.Children.Add(t);
            var x = Ui.IconButton(Ui.GClose, Loc.T("settings.clip.exclude.remove"), () =>
            {
                S.ExcludedApps.RemoveAll(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
                S.ExcludedAppPaths.Remove(name);
                S.Save();
                RefreshExcluded();
            }, 20, 8);
            sp.Children.Add(x);
            _exChips.Children.Add(new Border
            {
                Child = sp, Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 2, 2, 2), Margin = new Thickness(0, 0, 6, 6),
            });
        }
    }

    static FrameworkElement AppIcon(string exe, double size)
    {
        var src = exe != null && File.Exists(exe) ? ShelfView.ShellIcon(exe) : null;
        if (src == null) return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(4), Background = Ui.B("Line2") };
        var img = new System.Windows.Controls.Image { Source = src, Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>The apps that have a window open right now, with their icons; plus "Browse…" for any other program.</summary>
    void ShowAppPicker(FrameworkElement target)
    {
        var apps = new Dictionary<string, (string Name, string Exe)>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == self || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                if (apps.ContainsKey(p.ProcessName) || S.ExcludedApps.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;
                string exe = null, title = p.ProcessName;
                try { exe = p.MainModule?.FileName; } catch { }
                try { if (exe != null) { var d = FileVersionInfo.GetVersionInfo(exe).FileDescription; if (!string.IsNullOrWhiteSpace(d)) title = d.Trim(); } } catch { }
                apps[p.ProcessName] = (title, exe);
            }
            catch { }
            finally { p.Dispose(); }
        }
        var m = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 360 };
        foreach (var kv in apps.OrderBy(a => a.Value.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var key = kv.Key; var (name, exe) = kv.Value;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(AppIcon(exe, 18));
            var t = Ui.Text(name, 12.5, Ui.B("Text"));
            t.Margin = new Thickness(8, 0, 0, 0);
            sp.Children.Add(t);
            var mi = new MenuItem { Header = sp };
            mi.Click += (_, _) => AddExcluded(key, exe);
            m.Items.Add(mi);
        }
        if (apps.Count > 0) m.Items.Add(new Separator());
        var browse = new MenuItem { Header = Loc.T("settings.clip.exclude.browse") };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("settings.clip.exclude.programs") + "|*.exe" };
            Panel.KeepOpen++;
            try { if (dlg.ShowDialog(Panel) == true) AddExcluded(Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName); }
            finally { Panel.KeepOpen--; }
        };
        m.Items.Add(browse);
        m.IsOpen = true;
    }

    void AddExcluded(string name, string exe)
    {
        if (!S.ExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase)) S.ExcludedApps.Add(name);
        if (exe != null) S.ExcludedAppPaths[name] = exe;
        S.Save();
        RefreshExcluded();
    }

    void UpdateDisk() => _diskText.Text = Loc.F("settings.disk", AppRef.Store.Items.Count, AppRef.Store.DiskBytes() / 1024.0 / 1024.0);

    void Section(string title)
    {
        var t = Ui.Text(Loc.Upper(title), 10.5, Ui.B("Lavender"), FontWeights.Bold);
        t.Margin = new Thickness(0, 16, 0, 4);
        _sp.Children.Add(t);
    }

    void Row(string title, string desc, UIElement control, UIElement leftOverride = null)
    {
        var g = new Grid { MinHeight = 38, Margin = new Thickness(0, 0, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        UIElement left;
        if (leftOverride != null && title == null) left = leftOverride;
        else
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            sp.Children.Add(new TextBlock { Text = title, FontFamily = Ui.Font, FontSize = 12.5, Foreground = Ui.B("Text"), TextWrapping = TextWrapping.Wrap });
            if (desc != null) sp.Children.Add(new TextBlock { Text = desc, FontFamily = Ui.Font, FontSize = 11, Foreground = Ui.B("TextFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
            if (leftOverride != null) sp.Children.Add(leftOverride);
            left = sp;
        }
        if (left is FrameworkElement lf) lf.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.HorizontalAlignment = HorizontalAlignment.Right; }
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        _sp.Children.Add(g);
    }

    // ---------- hotkey recorder ----------

    UIElement HotkeyControl()
    {
        _hotkeyText = Ui.Text(HotkeyName(S.HotkeyMods, S.HotkeyKey), 12, Ui.B("Text"), FontWeights.SemiBold);
        _hotkeyText.HorizontalAlignment = HorizontalAlignment.Center;
        _hotkeyBox = new Border
        {
            Child = _hotkeyText, MinWidth = 104, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0"),
            BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0), Cursor = Cursors.Hand,
            ToolTip = Loc.T("settings.hotkey.tip"),
        };
        _hotkeyBox.MouseLeftButtonUp += (_, _) => StartRecording();
        return _hotkeyBox;
    }

    void StartRecording()
    {
        if (_recording) return;
        _recording = true;
        AppRef.PauseHotkey();
        _hotkeyBox.BorderBrush = Ui.B("Accent");
        _hotkeyText.Text = Loc.T("settings.hotkey.press");
        _hotkeyText.Foreground = Ui.B("Lavender");
        Panel.PreviewKeyDown += Record;
    }

    void StopRecording()
    {
        _recording = false;
        Panel.PreviewKeyDown -= Record;
        _hotkeyBox.BorderBrush = Ui.B("Line");
        _hotkeyText.Foreground = Ui.B("Text");
        _hotkeyText.Text = HotkeyName(S.HotkeyMods, S.HotkeyKey);
    }

    void Record(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == WKey.System ? e.SystemKey : e.Key;
        if (key == WKey.Escape) { StopRecording(); AppRef.ResumeHotkey(); return; }
        if (key is WKey.LeftAlt or WKey.RightAlt or WKey.LeftCtrl or WKey.RightCtrl or WKey.LeftShift or WKey.RightShift or WKey.LWin or WKey.RWin) return;
        uint mods = 0;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= TrayIcon.MOD_ALT;
        if (m.HasFlag(ModifierKeys.Control)) mods |= TrayIcon.MOD_CONTROL;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= TrayIcon.MOD_SHIFT;
        if (Keyboard.IsKeyDown(WKey.LWin) || Keyboard.IsKeyDown(WKey.RWin)) mods |= TrayIcon.MOD_WIN;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        bool isF = key >= WKey.F1 && key <= WKey.F24;
        if (mods == 0 && !isF) { _hotkeyText.Text = Loc.T("settings.hotkey.needMod"); return; }
        StopRecording();
        if (AppRef.ApplyHotkey(mods, vk)) _hotkeyStatus.Text = "";
        else _hotkeyStatus.Text = Loc.F("settings.hotkey.taken", HotkeyName(mods, vk));
        _hotkeyStatus.Visibility = _hotkeyStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hotkeyText.Text = HotkeyName(S.HotkeyMods, S.HotkeyKey);
    }

    public override void Closed()
    {
        CreapsHub.Changed -= OnHubChanged;
        if (_recording) { StopRecording(); AppRef.ResumeHotkey(); }
    }

    public static string HotkeyName(uint mods, uint vk)
    {
        var parts = new List<string>();
        if ((mods & TrayIcon.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & TrayIcon.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & TrayIcon.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & TrayIcon.MOD_WIN) != 0) parts.Add("Win");
        var k = KeyInterop.KeyFromVirtualKey((int)vk);
        string name = k switch
        {
            >= WKey.D0 and <= WKey.D9 => ((char)('0' + (k - WKey.D0))).ToString(),
            WKey.Space => "Space",
            WKey.Oem3 => "\"",
            _ => k.ToString(),
        };
        parts.Add(name);
        return string.Join(" + ", parts);
    }
}
