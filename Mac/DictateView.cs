using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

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

    public override Control Body()
    {
        _sp = new StackPanel { Margin = new Thickness(16, 14, 18, 14) };
        DownloadMoved += OnMoved;
        Build();
        return Ui.Scroll(_sp);
    }

    public override void Closed() { DownloadMoved -= OnMoved; if (_recording) StopRecording(); }

    void OnMoved() { if (_coming != null && _barFill != null) { _barFill.RenderTransform = new ScaleTransform(_part, 1); _barText.Text = $"{(int)(_part * 100)}%"; } else Build(); }

    static TextBlock Small(string t, string brush = "TextDim") => Ui.Wrapped(t, 12, Ui.B(brush));

    Border _barFill;
    TextBlock _barText;

    internal void Build()
    {
        if (_recording) StopRecording();
        _sp.Children.Clear();
        _barFill = null;
        if (!AppRef.CanDictate)
        {
            _sp.Children.Add(Ui.Wrapped(Loc.T("dictate.about"), 13, Ui.B("Text")));
            var need = Small(Loc.T("dictate.need"));
            need.Margin = new Thickness(0, 6, 0, 10);
            _sp.Children.Add(need);
            foreach (var m in SpeechModel.All) _sp.Children.Add(ModelRow(m));
            return;
        }
        _sp.Children.Add(Ui.Button(Loc.T("dictate.start"), AppRef.ToggleDictation, accent: true, height: 40, icon: Icons.Mic));
        var how = Small(Loc.F("dictate.how", AppRef.DictateHotkeyName));
        how.Margin = new Thickness(0, 9, 0, 6);
        _sp.Children.Add(how);
        if (AppRef.S.PasteDirectly && !MacNative.CanPaste) _sp.Children.Add(Permission.Paste(AppRef, Build));
        Row(Loc.T("dictate.shortcut"), HotkeyControl());
        _hotkeyNote = Small(AppRef.DictateHotkeyOk ? "" : Loc.T("settings.hotkey.inUse"), "Danger");
        _hotkeyNote.IsVisible = _hotkeyNote.Text.Length > 0;
        _sp.Children.Add(_hotkeyNote);
        var langs = new[] { "tr", "en", "auto" };
        Row(Loc.T("dictate.language"), Ui.Dropdown(new[] { "Türkçe", "English", Loc.T("dictate.language.auto") }, Array.IndexOf(langs, Dictation.Language(S)), i => { S.DictateLanguage = langs[i]; S.Save(); }, 150));
        var head = Ui.Text(Loc.T("dictate.model"), 13, Ui.B("Lavender"), FontWeight.SemiBold);
        head.Margin = new Thickness(0, 12, 0, 7);
        _sp.Children.Add(head);
        foreach (var m in SpeechModel.All) _sp.Children.Add(ModelRow(m));
    }

    void Row(string title, Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        var g = Ui.Cols("*,Auto", Ui.Text(title), control);
        g.MinHeight = 42;
        _sp.Children.Add(g);
    }

    /// <summary>A model: chosen, there, on its way, or to be downloaded.</summary>
    Border ModelRow(SpeechModel m)
    {
        bool used = SpeechModel.Usable(S.DictateModel) == m, coming = _coming == m, bad = _problem?.StartsWith(m.Key + "|") == true;
        var left = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 7, 10, 8),
            Children = { Ui.Text(Loc.T("dictate.model." + m.Key) + "  ·  " + PhoneServer.Size(m.Bytes), 13, Ui.B("Text"), FontWeight.SemiBold), Small(bad ? _problem[(m.Key.Length + 1)..] : Loc.T("dictate.model." + m.Key + ".desc"), bad ? "Danger" : "TextDim") },
        };
        Control right;
        if (coming)
        {
            _barText = Ui.Text($"{(int)(_part * 100)}%", 12, Ui.B("TextDim"));
            right = Ui.Row(2, _barText, Ui.IconButton(Ui.GClose, Loc.T("dictate.stop"), () => _download?.Cancel(), 30, 12));
        }
        else if (used) right = Ui.Glyph(Ui.GCheck, 16, Ui.B("Ok"));
        else if (m.Ready) right = Ui.Button(Loc.T("dictate.use"), () => { S.DictateModel = m.Key; S.Save(); Build(); }, height: 30);
        else right = Ui.Button(Loc.T("dictate.get"), () => Get(m), Ui.GDownload, accent: !AppRef.CanDictate && m.Key == "small" && _coming == null);
        right.Margin = new Thickness(0, 0, used ? 14 : 8, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        var g = Ui.Cols("*,Auto", left, right);
        g.MinHeight = 50;
        if (coming)
        {
            _barFill = new Border { Height = 2, Background = Ui.B("Accent"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0), RenderTransform = new ScaleTransform(_part, 1), RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative) };
            Grid.SetColumnSpan(_barFill, 2);
            g.Children.Add(_barFill);
        }
        var row = new Border { Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 5), BorderThickness = new Thickness(1), BorderBrush = used ? Ui.B("Accent") : Brushes.Transparent };
        if (m.Ready && !coming)
            row.ContextMenu = Ui.Menu().Add(Loc.T("dictate.delete"), () => { if (AppRef.Dictation.Now != Dictation.Step.Idle) return; AppRef.Dictation.Dispose(); m.Delete(); AppRef.RegisterDictateHotkey(); Build(); });
        return row;
    }

    static async void Get(SpeechModel m)
    {
        if (_coming != null) return;
        var stop = _download = new CancellationTokenSource();
        (_coming, _part, _problem) = (m, 0, null);
        var app = App.Current;
        (app.Panel?.View as DictateView)?.Build();
        try
        {
            await Task.Run(() => m.Download(p => Dispatcher.UIThread.Post(() => { if (_coming != m) return; _part = p; DownloadMoved?.Invoke(); }), stop.Token));
            app.S.DictateModel = m.Key;
            app.S.Save();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { App.LogError(ex); _problem = m.Key + "|" + Loc.T(ex is IOException { Message: "disk full" } ? "dictate.diskFull" : "dictate.downloadFailed"); }
        _coming = null;
        _download = null;
        app.RegisterDictateHotkey();
        DownloadMoved?.Invoke();
    }

    // ---------- the shortcut ----------

    Border HotkeyControl()
    {
        _hotkeyText = Ui.Text(AppRef.DictateHotkeyName, 13, Ui.B("Text"), FontWeight.SemiBold);
        _hotkeyText.HorizontalAlignment = HorizontalAlignment.Center;
        _hotkeyBox = Ui.Tip(new Border
        {
            Child = _hotkeyText, MinWidth = 110, Height = 32, CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0),
        }, Loc.T("settings.hotkey.tip"));
        Ui.OnClick(_hotkeyBox, _ =>
        {
            if (_recording) return;
            _recording = true;
            AppRef.PauseHotkey();
            Hotkey.Clear(Hotkey.Dictate);
            _hotkeyBox.BorderBrush = Ui.B("Accent");
            _hotkeyText.Text = Loc.T("settings.hotkey.press");
        });
        return _hotkeyBox;
    }

    void StopRecording()
    {
        _recording = false;
        AppRef.ResumeHotkey();
        AppRef.RegisterDictateHotkey();
        _hotkeyBox.BorderBrush = Ui.B("Line");
        _hotkeyText.Text = AppRef.DictateHotkeyName;
    }

    public override bool HandleEscape()
    {
        if (!_recording) return false;
        StopRecording();
        return true;
    }

    public override void KeyDown(KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        if (Keys.Code(e.PhysicalKey) is not { } code) return; // only modifiers so far
        uint mods = Keys.Mods(e.KeyModifiers);
        if ((mods & ~Keys.Shift) == 0 && !Keys.IsFunctionKey(code)) { _hotkeyText.Text = Loc.T("settings.hotkey.needMod"); return; }
        bool ok = AppRef.ApplyDictateHotkey(mods, code);
        StopRecording();
        if (ok) { Build(); return; }
        _hotkeyNote.Text = Loc.F("settings.hotkey.taken", Keys.Name(mods, code, Keys.Letter(code)));
        _hotkeyNote.IsVisible = true;
    }
}
