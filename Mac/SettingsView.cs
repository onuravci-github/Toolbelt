using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>Settings (the last button of the dock). Every change is applied and saved at once.</summary>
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
    public override bool TakesKeys => _recording;
    int _tab = NextTab;
    ScrollViewer _scroll;
    DispatcherTimer _watch;
    /// <summary>The tab the next settings window opens on (then back to General).</summary>
    public static int NextTab;

    /// <summary>Tabs: General, then one per tool, so each page stays short.</summary>
    public override Control Body()
    {
        NextTab = 0;
        var tabs = Ui.Segmented(new[] { Loc.T("settings.tab.general"), Loc.T("tool.clipboard"), Loc.T("tool.scan"), Loc.T("tool.shelf") }, _tab, i => { _tab = i; Build(); }, stretch: true, tabs: true);
        tabs.Margin = new Thickness(16, 10, 16, 4);
        _sp = new StackPanel { Margin = new Thickness(16, 4, 18, 10) };
        _scroll = Ui.Scroll(_sp);
        Build();
        return Ui.Rows("Auto,*", tabs, _scroll);
    }

    void Build()
    {
        if (_recording) StopRecording(resume: true);
        _watch?.Stop();
        _sp.Children.Clear();
        _scroll.Offset = default;
        switch (_tab)
        {
            case 1: ClipTab(); break;
            case 2: ScanTab(); break;
            case 3: Row(Loc.T("settings.shelf.keep"), Loc.T("settings.shelf.keep.desc"), Ui.Toggle(S.ShelfKeep, v => { S.ShelfKeep = v; S.Save(); })); break;
            default: GeneralTab(); break;
        }
    }

    void GeneralTab()
    {
        Row(Loc.T("settings.hotkey"), Loc.T("settings.hotkey.desc"), HotkeyControl());
        _hotkeyStatus = Ui.Wrapped("", 12, Ui.B("Danger"));
        _hotkeyStatus.Margin = new Thickness(0, -4, 0, 6);
        _sp.Children.Add(_hotkeyStatus);
        Status(AppRef.HotkeyOk ? "" : Loc.T("settings.hotkey.inUse"));
        Row(Loc.T("settings.hotkeyAction"), null, Ui.Dropdown(new[] { Loc.T("settings.hotkeyAction.dock"), Loc.T("settings.hotkeyAction.last") }, S.HotkeyOpensLastTool ? 1 : 0, i => { S.HotkeyOpensLastTool = i == 1; S.Save(); }, 140));
        Row(Loc.T("settings.dockKeys"), Loc.T("settings.dockKeys.desc"), Ui.Toggle(S.DockKeys, v => { S.DockKeys = v; S.Save(); AppRef.Dock.Refresh(); }));
        Row(Loc.T("settings.tools"), Loc.T("settings.tools.desc"), new Panel());
        _tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _sp.Children.Add(_tools);
        PaintTools();
        Row(Loc.T("settings.edge"), null, Ui.Segmented(new[] { Loc.T("dock.edge.left"), Loc.T("dock.edge.bottom"), Loc.T("dock.edge.right") },
            S.Edge switch { DockEdge.Left => 0, DockEdge.Bottom => 1, _ => 2 }, i => AppRef.Dock.SetEdge(i switch { 0 => DockEdge.Left, 1 => DockEdge.Bottom, _ => DockEdge.Right })));
        Row(Loc.T("settings.startup"), LoginItem.Installed || !MacNative.Mac ? Loc.T("settings.startup.desc") : Loc.T("mac.startup.move"), LoginItem.Installed || !MacNative.Mac
            ? Ui.Toggle(S.StartWithWindows, v => { S.StartWithWindows = v; S.LoginDefaultDone = true; Settings.ApplyStartup(v); S.Save(); }) : new Panel());
        Row(Loc.T("settings.language"), null, Ui.Dropdown(new[] { Loc.T("settings.language.system"), "English", "Türkçe" }, S.Language switch { "en" => 1, "tr" => 2, _ => 0 },
            i => { S.Language = i switch { 1 => "en", 2 => "tr", _ => "" }; S.Save(); Dispatcher.UIThread.Post(AppRef.LanguageChanged); }, 150));
        Permissions();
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
            var chip = Ui.Clickable(Ui.Row(6, Ui.Icon(t.Icon, 15, Ui.B(on ? "Lavender" : "TextFaint"), 1.9), Ui.Text(Loc.T(t.Name), 13, Ui.B(on ? "Text" : "TextFaint"))), () =>
            {
                if (!ToolList.Show(S, t.Key, !on)) { Panel.Toast(Loc.T("settings.tools.last")); return; }
                S.Save();
                AppRef.ToolsChanged();
                PaintTools();
            }, Loc.T(on ? "settings.tools.hide" : "settings.tools.show"), 8, Ui.B(on ? "AccentSoft" : "Bg0"));
            chip.Height = 30;
            chip.Padding = new Thickness(9, 0, 10, 0);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.BorderThickness = new Thickness(1);
            chip.BorderBrush = Ui.B(on ? "Accent" : "Line");
            _tools.Children.Add(chip);
        }
    }

    /// <summary>What macOS allows Toolbelt to do; the ticks follow what is switched in System Settings.</summary>
    void Permissions()
    {
        Section(Loc.T("mac.permissions"));
        if (S.PermissionsLost) { var lost = Ui.Wrapped(Loc.T("mac.lost"), 12, Ui.B("TextDim")); lost.Margin = new Thickness(0, 0, 0, 4); _sp.Children.Add(lost); }
        var marks = new List<(Border Host, Func<bool> Ok, Action Ask)>();
        void Add(string name, string desc, Func<bool> ok, Action ask)
        {
            var host = new Border();
            marks.Add((host, ok, ask));
            Row(name, desc, host);
        }
        Add(Loc.T("mac.perm.paste"), Loc.T("mac.perm.paste.desc"), () => MacNative.CanPaste, AppRef.AskPaste);
        Add(Loc.T("mac.perm.screen"), Loc.T("mac.perm.screen.desc"), () => MacNative.CanSeeScreen, AppRef.AskScreen);
        if (MacBoard.Access is 1 or 3) Add(Loc.T("mac.perm.board"), Loc.T("mac.perm.board.desc"), () => MacBoard.Access is not (1 or 3), () => MacNative.OpenPrivacy("Privacy_Pasteboard"));
        bool?[] last = new bool?[marks.Count];
        void Paint()
        {
            for (int i = 0; i < marks.Count; i++)
            {
                bool ok = marks[i].Ok();
                if (ok == last[i]) continue;
                last[i] = ok;
                marks[i].Host.Child = ok ? Ui.Row(6, Ui.Glyph(Ui.GCheck, 14, Ui.B("Ok")), Ui.Text(Loc.T("mac.allowed"), 13, Ui.B("TextDim"))) : Ui.Button(Loc.T("mac.allow"), marks[i].Ask, height: 30);
            }
        }
        Paint();
        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _watch.Tick += (_, _) => Paint();
        _watch.Start();
    }

    void ClipTab()
    {
        Row(Loc.T("settings.clip.save"), Loc.T("settings.clip.save.desc"), Ui.Toggle(S.SaveHistory, v => { S.SaveHistory = v; S.Save(); }));
        Row(Loc.T("settings.clip.keep"), Loc.T("settings.clip.keep.desc"), Ui.Dropdown(
            new[] { Loc.T("settings.clip.keep.session"), Loc.T("settings.clip.keep.day"), Loc.T("settings.clip.keep.week"), Loc.T("settings.clip.keep.month"), Loc.T("settings.clip.keep.forever") },
            (int)S.Retention, i => { S.Retention = (Retention)i; S.Save(); AppRef.Store.ApplyRetention(); }, 150));
        int[] limits = { 50, 100, 200, 500, 1000 };
        Row(Loc.T("settings.clip.limit"), Loc.T("settings.clip.limit.desc"), Ui.Dropdown(limits.Select(n => n.ToString()).ToArray(), Math.Max(0, Array.IndexOf(limits, S.HistoryLimit)), i => { S.HistoryLimit = limits[i]; S.Save(); }, 76));
        Row(Loc.T("settings.clip.images"), null, Ui.Toggle(S.KeepImages, v => { S.KeepImages = v; S.Save(); }));
        Row(Loc.T("settings.clip.quota"), Loc.T("settings.clip.quota.desc"), Ui.Dropdown(limits.Select(n => n >= 1000 ? "1 GB" : n + " MB").ToArray(), Math.Max(0, Array.IndexOf(limits, S.ImageQuotaMB)), i => { S.ImageQuotaMB = limits[i]; S.Save(); }, 84));
        Row(Loc.T("settings.clip.sensitive"), Loc.T("settings.clip.sensitive.desc"), Ui.Dropdown(
            new[] { Loc.T("settings.clip.sensitive.off"), Loc.T("settings.clip.sensitive.expire"), Loc.T("settings.clip.sensitive.skip") }, (int)S.Sensitive, i => { S.Sensitive = (SensitiveMode)i; S.Save(); }, 150));
        Row(Loc.T("settings.clip.paste"), Loc.T(MacNative.CanPaste ? "settings.clip.paste.desc" : "mac.paste.desc"), Ui.Toggle(S.PasteDirectly, v => { S.PasteDirectly = v; S.Save(); if (v && !MacNative.CanPaste) AppRef.AskPaste(); }));
        Border add = null;
        add = Ui.Button(Loc.T("settings.clip.exclude.add"), () => ShowAppPicker(add), Ui.GAdd, height: 30);
        Row(Loc.T("settings.clip.exclude"), Loc.T("settings.clip.exclude.desc"), add);
        _exChips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _sp.Children.Add(_exChips);
        RefreshExcluded();
        _diskText = Ui.Text("", 12, Ui.B("TextFaint"));
        UpdateDisk();
        Row(Loc.T("settings.clip.clear"), null, Ui.Button(Loc.T("clip.clear.unpinned"), () => { AppRef.Store.Clear(false); UpdateDisk(); Panel.Toast(Loc.T("settings.cleared")); }, Ui.GDelete, height: 30), _diskText);
    }

    void ScanTab()
    {
        Row(Loc.T("settings.scan.auto"), Loc.T("settings.scan.auto.desc"), Ui.Toggle(S.AutoQr, v => { S.AutoQr = v; S.Save(); }));
        Row(Loc.T("settings.scan.onOpen"), Loc.T("settings.scan.onOpen.desc"), Ui.Toggle(S.ScanOnOpen, v => { S.ScanOnOpen = v; S.Save(); }));
        // the text-reading language: only when macOS has more than one to choose from
        var langs = OcrService.Installed();
        if (langs.Count == 0) _ = AfterLoading();
        if (langs.Count < 2) return;
        var list = langs.Select(t => (Tag: t, Name: LanguageName(t))).OrderBy(l => l.Name, StringComparer.Create(Loc.Culture, true)).ToList();
        int sel = 1 + list.FindIndex(t => string.Equals(t.Tag, S.OcrLanguage, StringComparison.OrdinalIgnoreCase));
        Row(Loc.T("settings.scan.ocrLang"), Loc.T("settings.scan.ocrLang.desc"), Ui.Dropdown(new[] { Loc.T("settings.scan.ocrLang.auto") }.Concat(list.Select(l => l.Name)).ToArray(), sel,
            i => { S.OcrLanguage = i == 0 ? "" : list[i - 1].Tag; S.Save(); }, 150));
    }

    async Task AfterLoading() { if ((await OcrService.LoadLanguages()).Count > 1 && !Panel.IsClosed && _tab == 2) Build(); }

    static string LanguageName(string tag)
    {
        try { return Loc.Cap(System.Globalization.CultureInfo.GetCultureInfo(tag).NativeName); } catch { return tag; }
    }

    void AboutBlock()
    {
        Section(Loc.T("settings.about"));
        var status = Ui.Text(MacUpdate.CanUpdate || !MacNative.Mac ? "© 2026 Onur AVCI · Creaps" : Loc.T("mac.updates.move"), 12, Ui.B("TextFaint"));
        var about = new StackPanel { Children = { Ui.Text($"{AppPaths.Name} {AppPaths.Version}", 13, Ui.B("Text"), FontWeight.SemiBold), status } };
        var folder = Ui.Button(Loc.T("settings.dataFolder"), () => { try { Directory.CreateDirectory(AppPaths.Data); Files.Open(AppPaths.Data); } catch { } }, Ui.GFolder, height: 30);
        var mail = Ui.Button(Loc.T("creaps.feedback"), SendFeedback, height: 30, tip: Loc.T("creaps.feedback.tip"), icon: Icons.Mail);
        Row(null, null, MacUpdate.CanUpdate ? Ui.Button(Loc.T("settings.updates.check"), () => _ = MacUpdate.Check(S, true, m => status.Text = m), Ui.GRefresh, height: 30) : new Panel(), about);
        if (MacUpdate.CanUpdate) Row(Loc.T("settings.updates.auto"), Loc.T("settings.updates.auto.desc"), Ui.Toggle(S.CheckForUpdatesAutomatically, v => { S.CheckForUpdatesAutomatically = v; S.Save(); }));
        var links = new WrapPanel { Children = { mail, folder } };
        // only when it is on this Mac: there is nothing to install it from here
        if (Files.Hub != null) links.Children.Add(Ui.Button(Loc.T("creaps.hub.open"), Files.OpenHub, height: 30, tip: Loc.T("creaps.hub.tip"), icon: Icons.Hub));
        foreach (var l in links.Children) l.Margin = new Thickness(0, 0, 6, 6);
        links.Margin = new Thickness(0, 6, 0, 0);
        _sp.Children.Add(links);
    }

    /// <summary>A ready mail draft; only the versions below the line, nothing personal.</summary>
    static void SendFeedback()
    {
        var subject = Loc.F("mac.feedback.subject", AppPaths.Version);
        var body = Loc.F("mac.feedback.body", AppPaths.Version, Environment.OSVersion.Version, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture);
        Files.OpenUrl("mailto:creapsgame@gmail.com?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body));
    }

    // ---------- ignored apps: picked from the running apps, shown with their icons ----------

    WrapPanel _exChips;

    void RefreshExcluded()
    {
        _exChips.Children.Clear();
        _exChips.IsVisible = S.ExcludedApps.Count > 0;
        foreach (var name in S.ExcludedApps.ToList())
        {
            S.ExcludedAppPaths.TryGetValue(name, out var path);
            var x = Ui.IconButton(Ui.GClose, Loc.T("settings.clip.exclude.remove"), () =>
            {
                S.ExcludedApps.RemoveAll(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
                S.ExcludedAppPaths.Remove(name);
                S.Save();
                RefreshExcluded();
            }, 28, 13);
            _exChips.Children.Add(new Border
            {
                Child = Ui.Row(6, AppIcon(path, 18), Ui.Text(name), x), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 1, 1), Margin = new Thickness(0, 0, 6, 6),
            });
        }
    }

    static Control AppIcon(string path, double size) => Ui.FileIcon(path, size, new Border { Width = size, Height = size, CornerRadius = new CornerRadius(4), Background = Ui.B("Line2") });

    /// <summary>The apps that are open right now, with their icons; plus "Browse…" for any other one.</summary>
    void ShowAppPicker(Control target)
    {
        var m = Ui.Menu();
        m.MaxHeight = 360;
        foreach (var a in MacNative.RunningApps().Where(a => !S.ExcludedApps.Contains(a.Name, StringComparer.OrdinalIgnoreCase)).DistinctBy(a => a.Name).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            m.Add(a.Name, () => AddExcluded(a.Name, a.Path), icon: AppIcon(a.Path, 18));
        if (m.Items.Count > 0) m.Line();
        m.Add(Loc.T("settings.clip.exclude.browse"), async () =>
        {
            var type = new FilePickerFileType(Loc.T("settings.clip.exclude.programs")) { AppleUniformTypeIdentifiers = new[] { "com.apple.application-bundle" }, Patterns = new[] { "*.app" } };
            var p = await Panel.Ask(() => Files.PickFile(Panel, Loc.T("settings.clip.exclude.add"), type, "/Applications"));
            if (p != null && !Panel.IsClosed) AddExcluded(Path.GetFileNameWithoutExtension(p), p);
        }).Show(target);
    }

    void AddExcluded(string name, string path)
    {
        if (!S.ExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase)) S.ExcludedApps.Add(name);
        if (path != null) S.ExcludedAppPaths[name] = path;
        S.Save();
        RefreshExcluded();
    }

    void UpdateDisk() => _diskText.Text = Loc.F("settings.disk", AppRef.Store.Items.Count, AppRef.Store.DiskBytes() / 1024.0 / 1024.0);

    void Section(string title)
    {
        var t = Ui.Text(Loc.Upper(title), 12, Ui.B("Lavender"), FontWeight.Bold);
        t.Margin = new Thickness(0, 16, 0, 4);
        _sp.Children.Add(t);
    }

    void Row(string title, string desc, Control control, Control below = null)
    {
        Control left = below;
        if (title != null)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4), Children = { Ui.Wrapped(title, 13, Ui.B("Text")) } };
            if (desc != null) { var d = Ui.Wrapped(desc, 12, Ui.B("TextFaint")); d.Margin = new Thickness(0, 1, 0, 0); sp.Children.Add(d); }
            if (below != null) sp.Children.Add(below);
            left = sp;
        }
        left.VerticalAlignment = control.VerticalAlignment = VerticalAlignment.Center;
        control.HorizontalAlignment = HorizontalAlignment.Right;
        var g = Ui.Cols("*,Auto", left, control);
        g.MinHeight = 42; g.Margin = new Thickness(0, 0, 0, 1);
        _sp.Children.Add(g);
    }

    // ---------- shortcut recorder ----------

    string HotkeyName => AppRef.HotkeyName;

    Control HotkeyControl()
    {
        _hotkeyText = Ui.Text(HotkeyName, 13, Ui.B("Text"), FontWeight.SemiBold);
        _hotkeyText.HorizontalAlignment = HorizontalAlignment.Center;
        _hotkeyBox = Ui.Tip(new Border
        {
            Child = _hotkeyText, MinWidth = 110, Height = 32, CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 0),
        }, Loc.T("settings.hotkey.tip"));
        Ui.OnClick(_hotkeyBox, _ => StartRecording());
        return _hotkeyBox;
    }

    void Status(string text) { _hotkeyStatus.Text = text; _hotkeyStatus.IsVisible = text.Length > 0; }

    void StartRecording()
    {
        if (_recording) return;
        _recording = true;
        AppRef.PauseHotkey();
        _hotkeyBox.BorderBrush = Ui.B("Accent");
        _hotkeyText.Text = Loc.T("settings.hotkey.press");
        _hotkeyText.Foreground = Ui.B("Lavender");
    }

    void StopRecording(bool resume)
    {
        _recording = false;
        if (resume) AppRef.ResumeHotkey();
        _hotkeyBox.BorderBrush = Ui.B("Line");
        _hotkeyText.Foreground = Ui.B("Text");
        _hotkeyText.Text = HotkeyName;
    }

    public override bool HandleEscape()
    {
        if (!_recording) return false;
        StopRecording(resume: true);
        return true;
    }

    public override void KeyDown(KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        if (Keys.Code(e.PhysicalKey) is not { } code) return; // only a modifier so far
        uint mods = Keys.Mods(e.KeyModifiers);
        // ⇧ alone would take a letter away from every text field
        if ((mods & ~Keys.Shift) == 0 && !Keys.IsFunctionKey(code)) { _hotkeyText.Text = Loc.T("settings.hotkey.needMod"); return; }
        bool ok = AppRef.ApplyHotkey(mods, code);
        Status(ok ? "" : Loc.F("settings.hotkey.taken", Keys.Name(mods, code)));
        StopRecording(resume: false);
    }

    public override void Closed()
    {
        _watch?.Stop();
        if (_recording) StopRecording(resume: true);
    }
}
