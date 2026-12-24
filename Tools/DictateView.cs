using WKey = System.Windows.Input.Key;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Toolbelt;

/// <summary>Dictate: gets the speech model once, starts a dictation, and holds its few settings.</summary>
public sealed class DictateView : ToolView
{
    public override string Key => "dictate";
    public override string Title => Loc.T("tool.dictate");
    public override string IconData => Icons.Mic;
    public override bool TakesKeys => _recording;

    Settings S => AppRef.S;
    StackPanel _sp;
    TextBlock _hotkeyText, _hotkeyNote;
    Border _hotkeyBox;
    bool _recording;

    // a download goes on when the window is closed
    static CancellationTokenSource _download;
    static SpeechModel _coming;
    static double _part;
    static string _problem;
    static event Action DownloadMoved;

    public override UIElement Body()
    {
        _sp = new StackPanel { Margin = new Thickness(16, 14, 14, 14) };
        DownloadMoved += OnMoved;
        Build();
        return new ScrollViewer { Content = _sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0), Focusable = false };
    }

    public override void Closed() { DownloadMoved -= OnMoved; if (_recording) StopRecording(); }

    void OnMoved() { if (_coming != null && _barFill != null) { _barFill.RenderTransform = new ScaleTransform(_part, 1); _barText.Text = $"{(int)(_part * 100)}%"; } else Build(); }

    static TextBlock Small(string t, string brush = "TextDim") => new() { Text = t, FontFamily = Ui.Font, FontSize = 12, Foreground = Ui.B(brush), TextWrapping = TextWrapping.Wrap };

    Border _barFill;
    TextBlock _barText;

    void Build()
    {
        if (_recording) StopRecording();
        _sp.Children.Clear();
        _barFill = null;
        var have = SpeechModel.Usable(S.DictateModel);
        if (have == null)
        {
            _sp.Children.Add(Small(Loc.T("dictate.about"), "Text"));
            var need = Small(Loc.T("dictate.need"));
            need.Margin = new Thickness(0, 6, 0, 10);
            _sp.Children.Add(need);
            foreach (var m in SpeechModel.All) _sp.Children.Add(ModelRow(m));
            return;
        }
        var start = Ui.Button(Loc.T("dictate.start"), AppRef.ToggleDictation, accent: true, height: 38);
        ((StackPanel)start.Child).Children.Insert(0, new Border { Child = Ui.Icon(Icons.Mic, 16, Brushes.White, 2), Margin = new Thickness(0, 0, 8, 0) });
        _sp.Children.Add(start);
        var how = Small(Loc.F("dictate.how", AppRef.DictateHotkeyName));
        how.Margin = new Thickness(0, 9, 0, 6);
        _sp.Children.Add(how);
        Row(Loc.T("dictate.shortcut"), HotkeyControl());
        _hotkeyNote = Small(AppRef.DictateHotkeyOk ? "" : Loc.T("settings.hotkey.inUse"), "Danger");
        _hotkeyNote.Visibility = _hotkeyNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _sp.Children.Add(_hotkeyNote);
        var langs = new[] { "tr", "en", "auto" };
        Row(Loc.T("dictate.language"), Ui.Dropdown(new[] { "T\u00fcrk\u00e7e", "English", Loc.T("dictate.language.auto") }, Array.IndexOf(langs, Dictation.Language(S)), i => { S.DictateLanguage = langs[i]; S.Save(); }, 140));
        var head = Ui.Text(Loc.T("dictate.model"), 12, Ui.B("Lavender"), FontWeights.SemiBold);
        head.Margin = new Thickness(0, 12, 0, 7);
        _sp.Children.Add(head);
        foreach (var m in SpeechModel.All) _sp.Children.Add(ModelRow(m));
    }

    void Row(string title, UIElement control)
    {
        var g = new Grid { MinHeight = 38 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.Text(title, 12.5));
        ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        _sp.Children.Add(g);
    }

    /// <summary>A model: chosen, there, on its way, or to be downloaded.</summary>
    Border ModelRow(SpeechModel m)
    {
        bool used = SpeechModel.Usable(S.DictateModel) == m, coming = _coming == m;
        var g = new Grid { MinHeight = 48 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var note = Small(_problem != null && _problem.StartsWith(m.Key + "|") ? _problem[(m.Key.Length + 1)..] : Loc.T("dictate.model." + m.Key + ".desc"), _problem?.StartsWith(m.Key + "|") == true ? "Danger" : "TextDim");
        note.FontSize = 11.5;
        g.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 7, 10, 8), Children = { Ui.Text(Loc.T("dictate.model." + m.Key) + "  ·  " + PhoneServer.Size(m.Bytes), 12.5, Ui.B("Text"), FontWeights.SemiBold), note } });
        UIElement right;
        if (coming)
        {
            _barText = Ui.Text($"{(int)(_part * 100)}%", 12, Ui.B("TextDim"));
            var x = Ui.IconButton(Ui.GClose, Loc.T("dictate.stop"), () => _download?.Cancel(), 26, 9);
            right = new StackPanel { Orientation = Orientation.Horizontal, Children = { _barText, x } };
        }
        else if (used) right = Ui.Glyph(Ui.GCheck, 13, Ui.B("Ok"));
        else if (m.Ready) right = Ui.Button(Loc.T("dictate.use"), () => Use(m), height: 26);
        else right = Ui.Button(Loc.T("dictate.get"), () => Get(m), Ui.GSave, accent: SpeechModel.Usable(S.DictateModel) == null && m.Key == "small" && _coming == null, height: 28);
        if (right is FrameworkElement fe) { fe.Margin = new Thickness(0, 0, used ? 14 : 8, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        if (coming)
        {
            _barFill = new Border { Height = 2, Background = Ui.B("Accent"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 0), RenderTransform = new ScaleTransform(_part, 1) };
            Grid.SetColumnSpan(_barFill, 2);
            g.Children.Add(_barFill);
        }
        var row = new Border { Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 5), BorderThickness = new Thickness(1), BorderBrush = used ? Ui.B("Accent") : Brushes.Transparent };
        if (m.Ready && !coming)
        {
            var menu = new ContextMenu();
            var del = new MenuItem { Header = Loc.T("dictate.delete") };
            del.Click += (_, _) => { if (AppRef.Dictation.Now != Dictation.Step.Idle) return; AppRef.Dictation.Dispose(); m.Delete(); AppRef.RegisterDictateHotkey(); Build(); };
            menu.Items.Add(del);
            row.ContextMenu = menu;
        }
        return row;
    }

    void Use(SpeechModel m) { S.DictateModel = m.Key; S.Save(); Build(); }

    static async void Get(SpeechModel m)
    {
        if (_coming != null) return;
        var stop = _download = new CancellationTokenSource();
        (_coming, _part, _problem) = (m, 0, null);
        var app = App.Current;
        DownloadMoved?.Invoke();
        Rebuild();
        try
        {
            await Task.Run(() => m.Download(p => app.Dispatcher.BeginInvoke(() => { if (_coming != m) return; _part = p; DownloadMoved?.Invoke(); }), stop.Token));
            app.S.DictateModel = m.Key;
            app.S.Save();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { App.LogError(ex); _problem = m.Key + "|" + Loc.T(ex is IOException { Message: "disk full" } ? "dictate.diskFull" : "dictate.downloadFailed"); }
        _coming = null;
        _download = null;
        app.RegisterDictateHotkey();
        DownloadMoved?.Invoke();
        static void Rebuild() { if (App.Current.Panel?.View is DictateView v) v.Build(); }
    }

    // ---------- the shortcut ----------

    Border HotkeyControl()
    {
        _hotkeyText = Ui.Text(AppRef.DictateHotkeyName, 12, Ui.B("Text"), FontWeights.SemiBold);
        _hotkeyText.HorizontalAlignment = HorizontalAlignment.Center;
        _hotkeyBox = new Border
        {
            Child = _hotkeyText, MinWidth = 104, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 0, 10, 0), Cursor = Cursors.Hand, ToolTip = Loc.T("settings.hotkey.tip"),
        };
        _hotkeyBox.MouseLeftButtonUp += (_, _) =>
        {
            if (_recording) return;
            _recording = true;
            AppRef.PauseHotkey();
            AppRef.PauseDictateHotkey();
            _hotkeyBox.BorderBrush = Ui.B("Accent");
            _hotkeyText.Text = Loc.T("settings.hotkey.press");
            Panel.PreviewKeyDown += Record;
        };
        return _hotkeyBox;
    }

    void StopRecording()
    {
        _recording = false;
        Panel.PreviewKeyDown -= Record;
        AppRef.ResumeHotkey();
        AppRef.RegisterDictateHotkey();
        _hotkeyBox.BorderBrush = Ui.B("Line");
        _hotkeyText.Text = AppRef.DictateHotkeyName;
    }

    void Record(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == WKey.System ? e.SystemKey : e.Key;
        if (key == WKey.Escape) { StopRecording(); return; }
        if (key is WKey.LeftAlt or WKey.RightAlt or WKey.LeftCtrl or WKey.RightCtrl or WKey.LeftShift or WKey.RightShift or WKey.LWin or WKey.RWin) return;
        var m = Keyboard.Modifiers;
        uint mods = (m.HasFlag(ModifierKeys.Alt) ? TrayIcon.MOD_ALT : 0) | (m.HasFlag(ModifierKeys.Control) ? TrayIcon.MOD_CONTROL : 0) | (m.HasFlag(ModifierKeys.Shift) ? TrayIcon.MOD_SHIFT : 0)
            | (Keyboard.IsKeyDown(WKey.LWin) || Keyboard.IsKeyDown(WKey.RWin) ? TrayIcon.MOD_WIN : 0);
        if (mods == 0 && key is < WKey.F1 or > WKey.F24) { _hotkeyText.Text = Loc.T("settings.hotkey.needMod"); return; }
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        bool ok = AppRef.ApplyDictateHotkey(mods, vk);
        StopRecording();
        if (ok) { Build(); return; }
        _hotkeyNote.Text = Loc.F("settings.hotkey.taken", SettingsView.HotkeyName(mods, vk));
        _hotkeyNote.Visibility = Visibility.Visible;
    }
}
