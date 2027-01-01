using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Toolbelt;

/// <summary>
/// The controller: settings, tray + hotkey + clipboard listener, the dock, and at most one tool window.
/// At rest only the dock and a hidden message window exist; a tool's UI is built when it opens and freed when it closes.
/// </summary>
public partial class App : Application
{
    public Settings S { get; private set; }
    public ClipboardStore Store { get; private set; }
    public SnippetStore Snippets { get; private set; }
    public DockWindow Dock { get; private set; }
    public PanelWindow Panel { get; private set; }
    public TrayIcon Tray { get; private set; }
    public bool HotkeyOk { get; private set; } = true;
    /// <summary>The window the user was in before opening a tool (where a chosen clipboard item is pasted).</summary>
    IntPtr _prevForeground;
    Mutex _single;
    DispatcherTimer _trim;

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        S = Settings.Load();
        Loc.Init(S.Language);
        try { SetCurrentProcessExplicitAppUserModelID(AppPaths.Id); } catch { }
        DispatcherUnhandledException += (_, ex) => { LogError(ex.Exception); ex.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, ex) => { LogError(ex.Exception); ex.SetObserved(); };
#if LOCAL_TESTS
        if (TestModes.TryRun(this, args)) return;
#endif
        if (args.Contains(AppPaths.ArgQuit))
        {
            try { using var ev = EventWaitHandle.OpenExisting(AppPaths.InstanceId + ".Quit"); ev.Set(); } catch { }
            Shutdown();
            return;
        }
        _single = new Mutex(true, AppPaths.InstanceId + ".Single", out bool first);
        if (!first && args.Contains(AppPaths.ArgRestart))
        {
            try { first = _single.WaitOne(10000); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            try { using var ev = EventWaitHandle.OpenExisting(AppPaths.InstanceId + ".Open"); ev.Set(); } catch { }
            Shutdown();
            return;
        }
        var evOpen = new EventWaitHandle(false, EventResetMode.AutoReset, AppPaths.InstanceId + ".Open");
        var evQuit = new EventWaitHandle(false, EventResetMode.AutoReset, AppPaths.InstanceId + ".Quit");
        new Thread(() =>
        {
            var hs = new WaitHandle[] { evOpen, evQuit };
            while (true)
            {
                int i = WaitHandle.WaitAny(hs);
                Dispatcher.BeginInvoke(() => { if (i == 1) Quit(); else ShowDockFromOutside(); });
            }
        }) { IsBackground = true }.Start();

        // started with Windows (--tray): nothing on screen, only the tray icon and Alt+Q; opened by hand: the dock shows once
        StartCore(showDock: !args.Contains(AppPaths.ArgTray));
        if (S.IsFirstRun) { S.Save(); }
    }

    /// <summary>Everything the running app needs (also used by the test modes).</summary>
    public void StartCore(bool showDock, bool system = true)
    {
        Store = new ClipboardStore(S);
        Snippets = new SnippetStore();
        Store.ImageAdded += OnImageAdded;
        if (system)
        {
            Tray = new TrayIcon(AppPaths.Name);
            Tray.HotkeyPressed += OnHotkey;
            Tray.Click += () => { if (Dock.IsVisible) HideAll(); else ShowDockFromOutside(); };
            Tray.MenuRequested += ShowTrayMenu;
            Tray.ClipboardChanged += Store.OnClipboardChanged;
            Tray.WatchClipboard();
            HotkeyOk = Tray.RegisterHotkey(S.HotkeyMods, S.HotkeyKey);
            if (S.StartWithWindows) Settings.ApplyStartup(true);
            Updates.Setup(S);
            _watch = new DragWatcher();
            _watch.NearEdge += OnDragNearEdge;
            _watch.Released += OnDragReleased;
        }
        SetUpDictation(system);
        Dock = new DockWindow(S);
        Dock.ToolClicked += k => OpenTool(k);
        Dock.SettingsClicked += () => OpenTool("settings");
        Dock.FilesDropped += f =>
        {
            AddToShelf(f);
            if (_catcher != null && _catcher.IsVisible) { _dropped = true; _catcher.Disarm(); if (_dockByDrag) PutAwayAfterDrag(1200); }
        };
        Dock.EscapePressed += () => { PutDockAway(); Native.Focus(_prevForeground); };
        Dock.MenuOpening += FillDockMenu;
        Dock.Moved += () => { if (Panel != null) PlacePanel(recenter: true); UpdateDropZone(); };
        // clicks elsewhere never put the dock away: only Alt+Q (or Esc on the dock) does
        Dock.Deactivate += () => Dock.Disarm();
        UpdateShelfBadge();
        UpdateDropZone();
        // opened by hand: show the dock once (Alt+Q puts it away)
        if (showDock) Dock.ShowDock(activate: true);
        SessionEnding += (_, _) => Store.OnExit();
        Exit += (_, _) => { Store?.OnExit(); Tray?.Dispose(); _watch?.Dispose(); };
        ScheduleTrim(3000);
    }

    // ---------- hotkey ----------

    void RememberForeground()
    {
        var fg = Native.Foreground();
        if (fg == IntPtr.Zero) return;
        foreach (Window w in Windows)
            if (new WindowInteropHelper(w).Handle == fg) return;
        _prevForeground = fg;
    }

    /// <summary>
    /// Alt+Q is a plain toggle, independent of which window has the focus:
    /// a tool is open → close it; the dock is out (armed) → put it away; otherwise → bring the dock out and arm it
    /// (1, 2, 3… open a tool, Esc or a click elsewhere puts it away).
    /// </summary>
    void OnHotkey()
    {
        RememberForeground();
        if (Panel != null) { ClosePanel(); PutDockAway(); Native.Focus(_prevForeground); return; }
        if (S.HotkeyOpensLastTool) { OpenTool(ToolList.Last(S)); return; }
        if (Dock.IsVisible) { PutDockAway(); Native.Focus(_prevForeground); return; }
        Dock.ShowDock(activate: true);
    }

    /// <summary>Alt+Q / Esc: puts the dock away.</summary>
    void PutDockAway()
    {
        Dock.Disarm();
        Dock.HideDock();
    }

    public void ShowDockFromOutside()
    {
        Dock.ShowDock(activate: true);
    }

    void HideAll()
    {
        ClosePanel();
        Dock.HideDock();
    }

    public bool ApplyHotkey(uint mods, uint vk)
    {
        if (Tray == null) return true;
        HotkeyOk = Tray.RegisterHotkey(mods, vk);
        if (!HotkeyOk) Tray.RegisterHotkey(S.HotkeyMods, S.HotkeyKey); // keep the old one
        else { S.HotkeyMods = mods; S.HotkeyKey = vk; S.Save(); }
        return HotkeyOk;
    }

    public void PauseHotkey() => Tray?.PauseHotkey();
    public void ResumeHotkey() { if (Tray != null) HotkeyOk = Tray.RegisterHotkey(S.HotkeyMods, S.HotkeyKey); }

    // ---------- tool windows ----------

    public ToolView CreateView(string key) => key switch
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
        if (key == "memory") { CleanMemory(); return; }
        if (Panel != null && Panel.View.Key == key) { ClosePanel(); return; }
        if (Panel == null) RememberForeground();
        ClosePanel(trim: false);
        if (!Dock.IsVisible) Dock.ShowDock(false);
        var view = CreateView(key);
        if (view is ScanView sv && S.ScanOnOpen)
        {
            try { sv.PreCapture = ScreenPick.CaptureMonitorAtCursor(); } catch (Exception ex) { LogError(ex); }
        }
        var p = new PanelWindow(view);
        Panel = p;
        p.CloseRequested += () => { ClosePanel(); Native.Focus(_prevForeground); };
        if (!view.StaysOpen) p.Deactivated += (_, _) => CloseWhenClickedAway(p);
        p.WindowStartupLocation = WindowStartupLocation.Manual;
        p.Left = -32000; p.Top = -32000;
        // it fits its content: when the content grows or shrinks, the top edge stays where it is
        p.SizeChanged += (_, e) => { if (e.HeightChanged && Panel == p) PlacePanel(); };
        var work = Native.MonitorOf(new WindowInteropHelper(Dock).Handle);
        p.MaxHeight = Math.Min(PanelWindow.H, work.Work.Height / work.Scale - 40) + PanelWindow.Pad * 2;
        // measure the content before showing, so the window opens at its final place and size in one frame
        if (p.Content is FrameworkElement fe)
        {
            fe.Measure(new Size(p.Width, p.MaxHeight));
            p.HeightHint = Math.Clamp(fe.DesiredSize.Height, p.MinHeight, p.MaxHeight);
        }
        p.SourceInitialized += (_, _) => PlacePanel(recenter: true);
        p.Show(); // no entrance animation: building takes 20-70 ms, the window simply appears
        p.Activate();
        Native.ForceForeground(p);
        Dock.SetActive(key);
        if (key != "settings") { S.LastTool = key; }
    }

    void PlacePanel(bool recenter = false)
    {
        if (Panel == null) return;
        var mon = Native.MonitorOf(new WindowInteropHelper(Dock).Handle);
        Panel.PlaceBeside(Dock.RailRect(), S.Edge, mon, recenter);
    }

    /// <summary>
    /// A tool (except the shelf) closes when you click elsewhere, but not while something is being dragged in:
    /// wait until the mouse button is released, and keep the window if the pointer ended on it (a drop) or on the dock.
    /// </summary>
    async void CloseWhenClickedAway(PanelWindow p)
    {
        await Task.Delay(30);
        if (Panel != p || p.KeepOpen > 0 || p.IsActive || Native.IsForeground(Dock)) return;
        for (int i = 0; i < 300 && (Native.KeyDown(0x01) || Native.KeyDown(0x02)); i++) await Task.Delay(50);
        await Task.Delay(60);
        if (Panel != p || p.IsActive || p.KeepOpen > 0) return;
        var (cx, cy) = Native.CursorPos();
        if (Native.Contains(Native.WindowRect(p), cx, cy) || Native.Contains(Dock.RailRect(), cx, cy))
        {
            p.Activate();
            return;
        }
        ClosePanel();
    }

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

    /// <summary>Gives memory back to Windows a moment after a tool closes.</summary>
    public void ScheduleTrim(int ms)
    {
        _trim ??= new DispatcherTimer();
        _trim.Stop();
        _trim.Interval = TimeSpan.FromMilliseconds(ms);
        _trim.Tick -= TrimTick;
        _trim.Tick += TrimTick;
        _trim.Start();
    }

    void TrimTick(object sender, EventArgs e)
    {
        _trim.Stop();
        if (Panel != null) return;
        Native.TrimMemory();
    }

    // ---------- clipboard: choose an item ----------

    public async void UseClipItem(ClipItem it, bool paste)
    {
        if (!Store.CopyToClipboard(it)) { Panel?.Toast(Loc.T("clip.copyFailed")); return; }
        await PasteBack(paste);
    }

    /// <summary>A ready text: pasted where the user was (or only copied). It doesn't go into the clipboard history.</summary>
    public async void UseText(string text, bool paste = true)
    {
        if (!Store.SetTextQuiet(text.ReplaceLineEndings())) { Panel?.Toast(Loc.T("clip.copyFailed")); return; }
        await PasteBack(paste);
    }

    /// <summary>Pastes what was just put on the clipboard into the window the user came from, when that is wanted.</summary>
    async Task PasteBack(bool paste)
    {
        if (!paste || !S.PasteDirectly || _prevForeground == IntPtr.Zero) { Panel?.Toast(Loc.T("common.copied")); return; }
        ClosePanel();
        // wait until the hotkey's modifiers are released, otherwise Ctrl+V arrives as Alt+Ctrl+V
        for (int i = 0; i < 40 && (Native.KeyDown(0x12) || Native.KeyDown(0x10) || Native.KeyDown(0x5B)); i++) await Task.Delay(25);
        Native.Focus(_prevForeground);
        await Task.Delay(90);
        Native.SendPaste();
    }

    public void CopyText(string text) => Panel?.Toast(Loc.T(Store.SetTextQuiet(text) ? "common.copied" : "clip.copyFailed"));

    // ---------- automatic QR check on copied images ----------

    async void OnImageAdded(ClipItem it)
    {
        if (!S.AutoQr) return;
        var bmp = ClipboardStore.LoadFull(it);
        if (bmp == null) return;
        List<QrService.Result> found;
        try { found = await Task.Run(() => QrService.Decode(bmp)); }
        catch (Exception ex) { LogError(ex); return; }
        bmp = null;
        if (found.Count == 0) { ScheduleTrim(1500); return; }
        var r = found[0];
        Notice.Show(r);
        ScheduleTrim(10000);
    }

    // ---------- shelf ----------

    // dragging something toward the dock edge: a large "drop on the shelf" target appears there
    DragWatcher _watch;
    DropCatcher _catcher;
    bool _dockByDrag, _dropped;
    /// <summary>True while files are being dragged out of the shelf (the catcher stays off).</summary>
    public bool ShelfDragging;

    /// <summary>The strip along the dock edge (physical pixels) where a drag wakes the shelf target.</summary>
    Int32Rect DropStrip(out Native.Monitor mon)
    {
        mon = Dock.IsVisible ? Native.MonitorOf(new WindowInteropHelper(Dock).Handle) : Dock.CurrentMonitor();
        return Placement.DropStrip(S.Edge, mon.Work, mon.Scale);
    }

    void UpdateDropZone() { if (_watch != null) _watch.Zone = DropStrip(out _); }

    void OnDragNearEdge(int downX, int downY)
    {
        if (ShelfDragging || !ToolList.IsShown(S, "shelf")) return;
        // a press that started on our own windows (moving the dock, a click in a tool) is not a drop
        if (Dock.IsVisible && Native.Contains(Native.WindowRect(Dock), downX, downY)) return;
        if (Panel != null && Native.Contains(Native.WindowRect(Panel), downX, downY)) return;
        if (_catcher == null)
        {
            _catcher = new DropCatcher();
            _catcher.Entered += OnCatcherEntered;
            _catcher.Exited += OnCatcherExited;
            _catcher.FilesDropped += OnCatcherDrop;
        }
        _dropped = false;
        _catcher.Arm(DropStrip(out _), S.Edge);
    }

    void OnCatcherEntered()
    {
        _leaveCount++;
        if (_catcher.ZoneShown) { Native.RaiseTopmost(Dock); return; }
        if (!Dock.IsVisible) { _dockByDrag = true; Dock.ShowDock(false); }
        Native.RaiseTopmost(Dock); // the dock always in front: the tab slides out from under it
        Dispatcher.BeginInvoke(() =>
        {
            if (_catcher == null || !_catcher.IsVisible) return;
            var strip = DropStrip(out var mon);
            Native.RaiseTopmost(Dock);
            _catcher.ShowZone(strip, Dock.RailRect(), Dock.ButtonRect("shelf"), S.Edge, mon.Scale);
        }, DispatcherPriority.Loaded);
    }

    int _leaveCount;

    /// <summary>The drag left the band and the tab: unless it went onto the dock, put things back shortly.</summary>
    async void OnCatcherExited()
    {
        int mine = ++_leaveCount;
        await Task.Delay(250);
        if (mine != _leaveCount || _catcher == null || !_catcher.IsVisible) return; // came back in meanwhile
        var (cx, cy) = Native.CursorPos();
        if (Dock.IsVisible && Native.Contains(Dock.RailRect(), cx, cy)) return;
        _catcher.HideZone();
        if (_dockByDrag && !_dropped) PutAwayAfterDrag(0);
    }

    void OnCatcherDrop(string[] files)
    {
        _dropped = true;
        _catcher.Disarm();
        AddToShelf(files);
        if (_dockByDrag) PutAwayAfterDrag(1200);
    }

    void OnDragReleased()
    {
        // the drop arrives around the button release: give it a moment before tidying up
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(400);
            if (_catcher != null && _catcher.IsVisible) _catcher.Disarm();
            if (_dockByDrag && !_dropped) PutAwayAfterDrag(0);
        });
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
        foreach (var p in paths)
            if (!S.Shelf.Contains(p, StringComparer.OrdinalIgnoreCase)) { S.Shelf.Add(p); added++; }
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
        UpdateShelfBadge();
        if (S.ShelfKeep) S.Save();
        ShelfChanged?.Invoke();
    }

    void UpdateShelfBadge()
    {
        if (!S.ShelfKeep && Dock == null) S.Shelf.Clear();
        Dock?.SetBadge("shelf", S.Shelf.Count);
    }

    // ---------- menus ----------

    void FillDockMenu(ContextMenu m)
    {
        AddEdge(m, DockEdge.Right, "dock.edge.right");
        AddEdge(m, DockEdge.Left, "dock.edge.left");
        AddEdge(m, DockEdge.Bottom, "dock.edge.bottom");
        m.Items.Add(new Separator());
        AddPauseItems(m);
        m.Items.Add(new Separator());
        Item(m, Loc.T("dock.settings"), () => OpenTool("settings"));
        Item(m, Loc.T("tray.quit"), Quit);
    }

    void AddEdge(ContextMenu m, DockEdge e, string key)
    {
        var mi = new MenuItem { Header = Loc.T(key), IsChecked = S.Edge == e };
        mi.Click += (_, _) => { ClosePanel(); Dock.SetEdge(e); };
        m.Items.Add(mi);
    }

    void AddPauseItems(ContextMenu m)
    {
        if (Store.IsPaused) Item(m, Loc.T("clip.resume"), () => Store.Pause(TimeSpan.Zero));
        else Item(m, Loc.T("clip.pause10"), () => Store.Pause(TimeSpan.FromMinutes(10)));
    }

    static void Item(ContextMenu m, string text, Action a)
    {
        var mi = new MenuItem { Header = text };
        mi.Click += (_, _) => a();
        m.Items.Add(mi);
    }

    void ShowTrayMenu()
    {
        var m = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        Item(m, Loc.T("tray.show"), ShowDockFromOutside);
        foreach (var t in ToolList.Shown(S)) { var k = t.Key; Item(m, Loc.T(t.Name), () => OpenTool(k)); }
        m.Items.Add(new Separator());
        AddPauseItems(m);
        Item(m, Loc.T("dock.settings"), () => OpenTool("settings"));
        m.Items.Add(new Separator());
        Item(m, Creaps.Updates.CreapsLinks.HubInstalled ? "Creaps Hub" : Loc.T("creaps.hub.install"), OpenOrInstallHub);
        Item(m, Loc.T("tray.quit"), Quit);
        m.IsOpen = true;
        if (PresentationSource.FromVisual(m) is HwndSource hs) SetForegroundWindow(hs.Handle);
    }

    /// <summary>Tray "Creaps Hub": opens it; if it isn't installed, installs it with the progress shown in Settings.</summary>
    void OpenOrInstallHub()
    {
        if (Creaps.Updates.CreapsLinks.OpenHub()) return;
        if (Panel?.View.Key == "settings") ClosePanel(trim: false); // reopen on General, where the Hub button is
        SettingsView.NextTab = 0;
        OpenTool("settings");
        CreapsHub.Install();
    }

    public void Quit()
    {
        ClosePanel(trim: false);
        Dictation?.Cancel();
        S.Save();
        Shutdown();
    }

    public static void Restart()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, AppPaths.ArgRestart) { UseShellExecute = false }); }
        catch { }
        Current.Quit();
    }

    internal static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
}
