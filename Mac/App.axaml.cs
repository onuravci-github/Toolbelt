using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>
/// The controller: settings, menu bar icon + shortcut + clipboard, the dock, and at most one tool window.
/// At rest only the hidden dock exists; a tool's window is built when it opens and freed when it closes.
/// </summary>
public partial class App : Application
{
    public Settings S { get; private set; }
    public ClipboardStore Store { get; private set; }
    public SnippetStore Snippets { get; private set; }
    public DockWindow Dock { get; private set; }
    public PanelWindow Panel { get; private set; }
    public bool HotkeyOk { get; private set; } = true;
    /// <summary>The app the user was in before opening a tool (where a chosen clipboard item is pasted).</summary>
    AppInfo _previous;
    DispatcherTimer _trim;
    TrayIcon _tray;
    bool _system;

    public static new App Current => Application.Current as App;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Avalonia looks for the app menu only once, right after this method; without one it shows its own "About Avalonia"
        var settings = new NativeMenuItem(Loc.T("mac.settings"));
        settings.Click += (_, _) => OpenTool("settings");
        NativeMenu.SetMenu(this, new NativeMenu { settings });
        // ⌃-click opens the right-click menu on a Mac
        InputElement.PointerReleasedEvent.AddClassHandler<Control>((c, e) =>
        {
            if (!e.Handled && e.InitialPressMouseButton == MouseButton.Left && Ui.ControlClick(e) && c.ContextMenu is { } m) { m.Open(c); e.Handled = true; }
        }, RoutingStrategies.Bubble);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
        {
            life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.UnhandledException += (_, e) => { LogError(e.Exception); e.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, e) => { LogError(e.Exception); e.SetObserved(); };
            S = Settings.Load();
            // like on Windows: ready after every start until the user says otherwise. This waits for the first start from
            // Applications, because many people open the app inside the disk image first
            if (S.IsFirstRun) S.StartWithWindows = false;
            if (!S.LoginDefaultDone && LoginItem.Installed) S.StartWithWindows = S.LoginDefaultDone = true;
            CheckPermissions();
            S.Save();
            life.Exit += (_, _) =>
            {
                Hotkey.Clear(); Hotkey.Clear(Hotkey.Dictate); Dictation?.Cancel(); _watch?.Dispose(); Store.OnExit();
                // a system call that never came back must not keep the app (and an update) waiting
                new Thread(() => { Thread.Sleep(3000); MacNative.ExitNow(0); }) { IsBackground = true }.Start();
                MacNative.EndIfStuck();
            };
            // started at login: nothing on screen, only the menu bar icon and ⌃⌥Q; opened by hand: the dock shows once
            StartCore(showDock: life.Args?.Contains(AppPaths.ArgTray) != true);
            if (life.Args?.Contains(AppPaths.ArgTray) == true) DispatcherTimer.RunOnce(MacNative.StepBack, TimeSpan.FromMilliseconds(200));
            Program.ListenForOthers(() => Dispatcher.UIThread.Post(() => Dock.ShowDock(activate: true)));
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act) act.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) Dock.ShowDock(activate: true); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Tests: the app without its lifetime.</summary>
    internal void UseSettings(Settings s) => S = s;

    /// <summary>Everything the running app needs. <paramref name="system"/> false: no shortcut, menu bar icon or clipboard (tests).</summary>
    public void StartCore(bool showDock, bool system = true)
    {
        _system = system;
        MenuTexts();
        Store = new ClipboardStore(S);
        Snippets = new SnippetStore();
        Store.ImageAdded += OnImageAdded;
        if (system)
        {
            MacNative.StayAwake();
            Store.Watch();
            RegisterHotkey();
            // another keyboard layout may have the shortcut's letter on another key
            MacNative.WatchKeyboardLayout(() => { if (!_hotkeyPaused && Keys.Find(S.HotkeyLetter, S.HotkeyKey) != _hotkeyCode) { RegisterHotkey(); RegisterDictateHotkey(); } });
            if (S.StartWithWindows && LoginItem.Installed) Settings.ApplyStartup(true); // the app may have been moved
            SetupMenuBar();
            if (MacNative.Mac)
            {
                _watch = new DragWatcher();
                _watch.NearEdge += OnDragNearEdge;
                _watch.Released += OnDragReleased;
            }
            MacUpdate.AtStart(S);
            DispatcherTimer.RunOnce(() => _ = MacUpdate.Check(S, manual: false), TimeSpan.FromSeconds(8));
            // Toolbelt can run for weeks; the check itself asks GitHub at most once a day (this constructor starts the timer)
            _ = new DispatcherTimer(TimeSpan.FromHours(3), DispatcherPriority.Background, (_, _) => _ = MacUpdate.Check(S, manual: false));
        }
        SetUpDictation();
        Dock = new DockWindow(S);
        Dock.ToolClicked += OpenTool;
        Dock.SettingsClicked += () => OpenTool("settings");
        Dock.FilesDropped += f =>
        {
            AddToShelf(f);
            if (_catcher?.IsArmed == true) { _dropped = true; _catcher.Disarm(); if (_dockByDrag) PutAwayAfterDrag(1200); }
        };
        Dock.EscapePressed += () => { PutDockAway(); MacNative.ActivateNow(_previous); };
        Dock.MenuOpening += FillDockMenu;
        Dock.Moved += () => { PlacePanel(recenter: true); UpdateDropZone(); };
        // clicks elsewhere never put the dock away: only the shortcut (or Esc on the dock) does
        Dock.Deactivated += (_, _) => { Dock.Disarm(); CheckClickedAway(); };
        if (!S.ShelfKeep) S.Shelf.Clear();
        else S.Shelf = S.Shelf.Select(Files.Clean).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Dock.SetBadge("shelf", S.Shelf.Count);
        Dock.Screens.Changed += (_, _) => Dispatcher.UIThread.Post(() => { if (Dock.IsVisible) Dock.Place(); PlacePanel(recenter: true); UpdateDropZone(); });
        UpdateDropZone();
        if (showDock) Dock.ShowDock(activate: true);
        ScheduleTrim(3000);
    }

    // ---------- shortcut ----------

    public string HotkeyName => Keys.Name(S.HotkeyMods, S.HotkeyKey, S.HotkeyLetter);
    uint _hotkeyCode;
    bool _hotkeyPaused;

    void RegisterHotkey()
    {
        _hotkeyPaused = false;
        _hotkeyCode = Keys.Find(S.HotkeyLetter, S.HotkeyKey);
        HotkeyOk = Hotkey.Register(S.HotkeyMods, _hotkeyCode, OnHotkey);
    }

    void RememberApp() => _previous = MacNative.FrontApp() ?? Store.LastApp ?? _previous;

    /// <summary>
    /// ⌃⌥Q is a plain toggle, whatever window has the focus: a tool is open → close it and put the dock away; the dock is
    /// out → put it away; otherwise → bring the dock out (1, 2, 3… open a tool, Esc puts it away).
    /// </summary>
    internal void OnHotkey()
    {
        if (ScreenPick.Open.Count > 0) return;
        RememberApp();
        if (Panel != null) { ClosePanel(); PutDockAway(); MacNative.ActivateNow(_previous); return; }
        if (S.HotkeyOpensLastTool) { OpenTool(ToolList.Last(S)); return; }
        if (Dock.IsVisible) { PutDockAway(); MacNative.ActivateNow(_previous); return; }
        Dock.ShowDock(activate: true);
    }

    void PutDockAway() { Dock.Disarm(); Dock.HideDock(); }

    public bool ApplyHotkey(uint mods, uint code)
    {
        if (_system && !Hotkey.Register(mods, code, OnHotkey)) { RegisterHotkey(); return false; } // keep the old one
        S.HotkeyMods = mods; S.HotkeyKey = code; S.HotkeyLetter = Keys.Letter((ushort)code);
        HotkeyOk = true; _hotkeyCode = code; _hotkeyPaused = false;
        S.Save();
        return true;
    }

    public void PauseHotkey() { if (_system) { _hotkeyPaused = true; Hotkey.Clear(); } }
    public void ResumeHotkey() { if (_system) RegisterHotkey(); }

    // ---------- permissions ----------

    /// <summary>
    /// Without an Apple certificate every new version is a new app to macOS: what was allowed is gone although its switch may still
    /// look on. Then the permission notes also say what to do about it.
    /// </summary>
    void CheckPermissions()
    {
        bool paste = MacNative.CanPaste, screen = MacNative.CanSeeScreen;
        if (S.PermissionVersion != AppPaths.Version && (S.HadPaste && !paste || S.HadScreen && !screen)) S.PermissionsLost = true;
        if ((paste || !S.HadPaste) && (screen || !S.HadScreen)) S.PermissionsLost = false;
        if (paste) S.HadPaste = true;
        if (screen) S.HadScreen = true;
        S.PermissionVersion = AppPaths.Version;
    }

    public void AskPaste()
    {
        if (S.AskedPaste) MacNative.OpenPrivacy("Privacy_Accessibility"); else MacNative.AskPaste();
        S.AskedPaste = true;
        S.Save();
    }

    public void AskScreen()
    {
        if (S.AskedScreen) MacNative.OpenPrivacy("Privacy_ScreenCapture"); else MacNative.AskScreen();
        S.AskedScreen = true;
        S.Save();
    }

    // ---------- tool windows ----------

    static ToolView CreateView(string key) => key switch
    {
        "clipboard" => new ClipboardView(),
        "scan" => new ScanView(),
        "shelf" => new ShelfView(),
        "color" => new ColorView(),
        "snippets" => new SnippetsView(),
        "phone" => new PhoneView(),
        "dictate" => new DictateView(),
        _ => new SettingsView(),
    };

    public void OpenTool(string key)
    {
        if (Panel != null && Panel.View.Key == key) { ClosePanel(); MacNative.ActivateNow(_previous); return; }
        if (Panel == null) RememberApp();
        ClosePanel(trim: false);
        var view = CreateView(key);
        // read the screen before our own windows cover it; never the reason for a permission question
        if (view is ScanView sv && S.ScanOnOpen && MacNative.CanSeeScreen) sv.PreCapture = MacCapture.AtCursor();
        Dock.ShowDock(activate: false);
        var mon = Monitor();
        var p = new PanelWindow(view, mon.Work.Height / mon.Scale - 40);
        Panel = p;
        p.CloseRequested += () => { ClosePanel(); MacNative.ActivateNow(_previous); };
        p.HeightChanged += () => { if (Panel == p) PlacePanel(); };
        p.Open(() => PlacePanel(recenter: true)); // no entrance animation: the window simply appears
        MacNative.Front(p);
        if (!view.StaysOpen) p.Deactivated += (_, _) => CloseWhenClickedAway(p);
        Dock.SetActive(key);
        if (key != "settings") S.LastTool = key;
    }

    MacNative.Monitor Monitor()
    {
        if (!Dock.IsVisible) return Dock.CurrentMonitor();
        var r = Dock.ScreenRect;
        return MacNative.MonitorAt(Dock, r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    void PlacePanel(bool recenter = false)
    {
        if (Panel != null) Panel.PlaceBeside(Dock.RailRect(), S.Edge, Monitor(), recenter);
    }

    /// <summary>
    /// A tool (except the shelf) closes when you click elsewhere, but not while something is being dragged in:
    /// wait until the mouse button is released, and keep the window if the pointer ended on it (a drop) or on the dock.
    /// </summary>
    async void CloseWhenClickedAway(PanelWindow p)
    {
        await Task.Delay(40);
        bool Stay() => Panel != p || p.KeepOpen > 0 || p.IsActive || Dock.IsActive || Ui.OpenMenus > 0;
        if (Stay()) return;
        for (int i = 0; i < 300 && (MacNative.LeftDown || MacNative.RightDown); i++) await Task.Delay(50);
        await Task.Delay(60);
        if (Stay()) return;
        var (x, y) = MacNative.CursorPos();
        if (Placement.Contains(p.ScreenRect, x, y) || Placement.Contains(Dock.RailRect(), x, y)) { MacNative.Front(p); return; }
        ClosePanel();
    }

    /// <summary>A menu of a tool window closed: was the click outside?</summary>
    public void CheckClickedAway() { if (Panel is { View.StaysOpen: false, IsActive: false } p) CloseWhenClickedAway(p); }

    public void ClosePanel(bool trim = true)
    {
        var p = Panel;
        if (p == null) return;
        Panel = null;
        try { p.View.Closed(); } catch (Exception ex) { LogError(ex); }
        p.Close();
        Dock.SetActive(null);
        Dock.Disarm(); // closing a tool leaves the dock where it is
        S.Save();
        if (trim) ScheduleTrim(1500);
    }

    /// <summary>Gives memory back a moment after a tool closes.</summary>
    public void ScheduleTrim(int ms)
    {
        if (_trim == null) { _trim = new DispatcherTimer(); _trim.Tick += (_, _) => { _trim.Stop(); if (Panel == null) MacNative.TrimMemory(); }; }
        _trim.Stop();
        _trim.Interval = TimeSpan.FromMilliseconds(ms);
        _trim.Start();
    }

    // ---------- clipboard: choose an item ----------

    /// <summary>Copies the item, and pastes it into the app the user came from when that is wanted and allowed.</summary>
    public async void UseClipItem(ClipItem it, bool paste = true)
    {
        if (!Store.CopyToClipboard(it)) { Panel?.Toast(Loc.T("clip.copyFailed")); return; }
        await PasteBack(paste);
    }

    /// <summary>A ready text: pasted where the user was (or only copied). It doesn't go into the clipboard history.</summary>
    public async void UseText(string text, bool paste = true)
    {
        if (!Store.SetTextQuiet(text.ReplaceLineEndings("\n"))) { Panel?.Toast(Loc.T("clip.copyFailed")); return; }
        await PasteBack(paste);
    }

    /// <summary>Pastes what was just put on the clipboard into the app the user came from, when that is wanted and allowed.</summary>
    async Task PasteBack(bool paste)
    {
        if (!paste || !S.PasteDirectly || _previous == null || !MacNative.CanPaste) { Panel?.Toast(Loc.T("common.copied")); return; }
        ClosePanel();
        // wait until the shortcut's modifiers are released, otherwise ⌘V arrives as ⌃⌥⌘V
        for (int i = 0; i < 40 && MacNative.ModifiersDown; i++) await Task.Delay(25);
        if (!await MacNative.Activate(_previous)) return; // never paste into some other app; the item is on the clipboard
        await Task.Delay(80);
        MacNative.SendPaste();
    }

    public void CopyText(string text) => Panel?.Toast(Loc.T(Store.SetTextQuiet(text) ? "common.copied" : "clip.copyFailed"));

    // ---------- automatic QR check on copied images ----------

    async void OnImageAdded(ClipItem it)
    {
        if (!S.AutoQr) return;
        try
        {
            var found = await Task.Run(() => ClipboardStore.LoadFull(it) is { } p ? QrService.Decode(p.Bgra, p.Width, p.Height) : new());
            if (found.Count > 0) Notice.Show(found[0]);
        }
        catch (Exception ex) { LogError(ex); }
        ScheduleTrim(3000);
    }

    // ---------- shelf ----------

    // dragging files toward the dock edge: a large "drop on the shelf" target appears there
    DragWatcher _watch;
    DropCatcher _catcher;
    bool _dockByDrag, _dropped;
    int _leaveCount;
    /// <summary>True while files are being dragged out of the shelf (nothing of ours takes them back).</summary>
    public bool ShelfDragging;

    void UpdateDropZone() { if (_watch != null) { var m = Monitor(); _watch.Zone = Placement.DropStrip(S.Edge, m.Work, m.Scale); } }

    void OnDragNearEdge(int downX, int downY)
    {
        if (ShelfDragging || !ToolList.IsShown(S, "shelf")) return;
        // a press that started on our own windows (moving the dock, a click in a tool) is not a drop
        if (Dock.IsVisible && Placement.Contains(Dock.ScreenRect, downX, downY) || Panel != null && Placement.Contains(Panel.ScreenRect, downX, downY)) return;
        if (_catcher == null)
        {
            _catcher = new DropCatcher();
            _catcher.Entered += OnCatcherEntered;
            _catcher.Exited += OnCatcherExited;
            _catcher.FilesDropped += f => { _dropped = true; _catcher.Disarm(); AddToShelf(f); if (_dockByDrag) PutAwayAfterDrag(1200); };
        }
        _dropped = false;
        var m = Monitor();
        _catcher.Arm(Placement.DropStrip(S.Edge, m.Work, m.Scale), S.Edge, m.Scale);
    }

    void OnCatcherEntered()
    {
        _leaveCount++;
        if (_catcher.ZoneShown) return;
        if (!Dock.IsVisible) { _dockByDrag = true; Dock.ShowDock(activate: false); }
        Dispatcher.UIThread.Post(() => { if (_catcher.IsArmed) _catcher.ShowZone(Dock.RailRect(), Dock.ButtonRect("shelf"), S.Edge, Monitor().Scale); }, DispatcherPriority.Loaded);
    }

    /// <summary>The drag left the band and the tab: unless it went onto the dock, put things back shortly.</summary>
    async void OnCatcherExited()
    {
        int mine = ++_leaveCount;
        await Task.Delay(250);
        if (mine != _leaveCount || !_catcher.IsArmed) return; // came back in meanwhile
        var (x, y) = MacNative.CursorPos();
        if (_catcher.Under(x, y) || Dock.IsVisible && Placement.Contains(Dock.RailRect(), x, y)) return;
        _catcher.HideZone();
        if (_dockByDrag && !_dropped) PutAwayAfterDrag(0);
    }

    async void OnDragReleased()
    {
        // the drop arrives around the button release: give it a moment before tidying up
        await Task.Delay(400);
        if (_catcher?.IsArmed == true) _catcher.Disarm();
        if (_dockByDrag && !_dropped) PutAwayAfterDrag(0);
    }

    async void PutAwayAfterDrag(int ms)
    {
        if (ms > 0) await Task.Delay(ms);
        _dockByDrag = false;
        if (Panel == null && !Dock.Armed) Dock.HideDock();
    }

    public List<string> Shelf => S.Shelf;
    public event Action ShelfChanged;

    public void AddToShelf(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths.Select(Files.Clean)) if (!S.Shelf.Contains(p, StringComparer.OrdinalIgnoreCase)) { S.Shelf.Add(p); added++; }
        if (added == 0) return;
        SaveShelf();
        Dock.Flash("shelf");
    }

    public void RemoveFromShelf(IEnumerable<string> paths)
    {
        foreach (var p in paths.ToList()) S.Shelf.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
        SaveShelf();
    }

    public void SaveShelf()
    {
        Dock.SetBadge("shelf", S.Shelf.Count);
        if (S.ShelfKeep) S.Save();
        ShelfChanged?.Invoke();
    }

    // ---------- menus ----------

    void FillDockMenu(ContextMenu m)
    {
        foreach (var (e, key) in new[] { (DockEdge.Right, "dock.edge.right"), (DockEdge.Left, "dock.edge.left"), (DockEdge.Bottom, "dock.edge.bottom") })
            m.Add(Loc.T(key), () => { ClosePanel(); Dock.SetEdge(e); }, S.Edge == e);
        m.Line();
        if (Store.IsPaused) m.Add(Loc.T("clip.resume"), () => Store.Pause(TimeSpan.Zero)); else m.Add(Loc.T("clip.pause10"), () => Store.Pause(TimeSpan.FromMinutes(10)));
        m.Line().Add(Loc.T("mac.settings"), () => OpenTool("settings")).Add(Loc.T("tray.quit"), Quit);
    }

    internal NativeMenu TrayMenu => _tray?.Menu;

    /// <summary>Makes the icon the first time, later only renews its texts.</summary>
    internal void SetupMenuBar()
    {
        if (_tray == null)
        {
            // Avalonia ties the icon to the menu it has when it is attached (an empty one of its own if there is none) and refuses any
            // other later. So: the menu first, then the icon, and from then on only the texts change
            using var s = AssetLoader.Open(new Uri("avares://Toolbelt/Assets/menubar.png"));
            _tray = new TrayIcon { Icon = new WindowIcon(s), ToolTipText = AppPaths.Name, Menu = MenuBarMenu() };
            MacOSProperties.SetIsTemplateIcon(_tray, true);
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
        }
        _menuBarTexts();
    }

    Action _menuBarTexts, _menuBarTools;

    /// <summary>A tool was shown or hidden in the settings.</summary>
    public void ToolsChanged() { Dock.Refresh(); _menuBarTools?.Invoke(); RegisterDictateHotkey(); }

    NativeMenu MenuBarMenu()
    {
        var texts = new List<(NativeMenuItem Item, Func<string> Text)>();
        NativeMenuItem I(Func<string> text, Action act) { var i = new NativeMenuItem(text()); i.Click += (_, _) => act(); texts.Add((i, text)); return i; }
        KeyGesture ShownKey() => Keys.Gesture(S.HotkeyMods, S.HotkeyKey, S.HotkeyLetter);
        var show = I(() => Loc.T("tray.show") + (HotkeyOk && ShownKey() == null ? "   " + HotkeyName : ""), () => { RememberApp(); Dock.ShowDock(activate: true); });
        var pause = I(() => Loc.T(Store.IsPaused ? "clip.resume" : "clip.pause10"), () => Store.Pause(Store.IsPaused ? TimeSpan.Zero : TimeSpan.FromMinutes(10)));
        _menuBarTexts = () =>
        {
            foreach (var (item, text) in texts) if (item.Header != text()) item.Header = text();
            var key = HotkeyOk ? ShownKey() : null;
            if (!Equals(show.Gesture, key)) show.Gesture = key;
            if (NativeMenu.GetMenu(this)?.Items.FirstOrDefault() is NativeMenuItem s) s.Header = Loc.T("mac.settings"); // the app menu
        };
        var menu = new NativeMenu();
        menu.Add(show);
        // hidden tools stay in the one menu, only not visible
        var tools = ToolList.All.Select(t => (t.Key, Item: I(() => Loc.T(t.Name), () => OpenTool(t.Key)))).ToList();
        _menuBarTools = () => { foreach (var (key, item) in tools) item.IsVisible = ToolList.IsShown(S, key); };
        _menuBarTools();
        foreach (var t in tools) menu.Add(t.Item);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(pause);
        var settings = I(() => Loc.T("mac.settings"), () => OpenTool("settings"));
        settings.Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta);
        menu.Add(settings);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(I(() => Loc.T("tray.quit"), Quit));
        menu.NeedsUpdate += (_, _) => _menuBarTexts();
        return menu;
    }

    /// <summary>The right-click menu of text fields in the app's language.</summary>
    void MenuTexts()
    {
        foreach (var (k, t) in new[] { ("StringTextFlyoutCutText", "mac.cut"), ("StringTextFlyoutCopyText", "common.copy"), ("StringTextFlyoutPasteText", "clip.paste") }) Resources[k] = Loc.T(t);
    }

    /// <summary>Another language: everything is built again at once, no restart needed.</summary>
    public void LanguageChanged()
    {
        Loc.Init(S.Language);
        MenuTexts();
        if (_tray != null) SetupMenuBar();
        ClosePanel(trim: false);
        Dock.Build();
        OpenTool("settings");
    }

    public static void Quit()
    {
        Current.ClosePanel(trim: false);
        Current.S.Save();
        (Current.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    /// <summary>Closes and opens again (macOS gives a new screen permission only to a fresh start).</summary>
    public static void Restart()
    {
        if (MacUpdate.Bundle is { } b)
        {
            try { MacNative.SpawnDetached("/usr/bin/open", "-n", b, "--args", AppPaths.ArgRestart); } catch (Exception e) { LogError(e); return; }
        }
        Quit();
    }

    internal static void LogError(Exception ex)
    {
        try { Directory.CreateDirectory(Settings.Dir); File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n"); } catch { }
    }
}
