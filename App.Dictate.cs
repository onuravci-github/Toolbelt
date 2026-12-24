using System.Windows.Interop;

namespace Toolbelt;

/// <summary>Dictation in the running app: its shortcut, the bar at the bottom, and putting the text where the user was.</summary>
public partial class App
{
    public Dictation Dictation { get; private set; }
    DictatePill _pill;
    public bool DictateHotkeyOk { get; private set; } = true;
    public string DictateHotkeyName => SettingsView.HotkeyName(S.DictateMods, S.DictateKey);

    void SetUpDictation(bool system)
    {
        Dictation = new Dictation(S, () => new WindowsMicrophone());
        Dictation.Changed += () => { if (Dictation.Now is Dictation.Step.Recording or Dictation.Step.Writing) _pill?.Paint(); };
        if (!system) return;
        Tray.DictatePressed += ToggleDictation;
        RegisterDictateHotkey();
    }

    /// <summary>The shortcut belongs to Toolbelt only when dictation can be used: a model is there and the tool is on the dock.</summary>
    public void RegisterDictateHotkey()
    {
        if (Tray == null) return;
        bool wanted = ToolList.IsShown(S, "dictate") && SpeechModel.Usable(S.DictateModel) != null;
        DictateHotkeyOk = Tray.RegisterDictate(wanted ? S.DictateMods : 0, wanted ? S.DictateKey : 0);
    }

    public bool ApplyDictateHotkey(uint mods, uint vk)
    {
        if (mods == S.HotkeyMods && vk == S.HotkeyKey) return false;
        if (Tray != null && !Tray.RegisterDictate(mods, vk)) { RegisterDictateHotkey(); return false; }
        S.DictateMods = mods; S.DictateKey = vk;
        S.Save();
        RegisterDictateHotkey();
        return true;
    }

    public void PauseDictateHotkey() => Tray?.RegisterDictate(0, 0);

    /// <summary>The shortcut or the button: starts, and the next time ends the recording.</summary>
    public async void ToggleDictation()
    {
        if (Dictation.Now == Dictation.Step.Recording) { await FinishDictation(); return; }
        if (Dictation.Now != Dictation.Step.Idle) return;
        if (SpeechModel.Usable(S.DictateModel) == null) { if (Panel?.View.Key != "dictate") OpenTool("dictate"); return; }
        if (Panel != null) { ClosePanel(trim: false); Native.Focus(_prevForeground); }
        _pill?.Close();
        var pill = _pill = new DictatePill(Dictation);
        pill.Done += async () => await FinishDictation();
        pill.Cancelled += () => { Dictation.Cancel(); pill.Close(); };
        pill.Closed += (_, _) => { if (_pill == pill) _pill = null; };
        pill.Show();
        try { await Dictation.Start(); }
        catch (Exception ex)
        {
            if (ex is not MicrophoneException) LogError(ex);
            pill.Last(Loc.T(ex is MicrophoneException ? ex.Message : "dictate.failed"), button: ex.Message == "dictate.micBlocked");
        }
    }

    async Task FinishDictation()
    {
        if (Dictation.Now != Dictation.Step.Recording) return;
        RememberForeground();
        var target = Native.Foreground();
        var pill = _pill;
        string text;
        try { text = await Dictation.Finish(); }
        catch (Exception ex) { LogError(ex); pill?.Last(Loc.T(ex is MicrophoneException ? ex.Message : "dictate.failed")); return; }
        if (text == null) return; // cancelled
        if (text.Length == 0) { pill?.Last(Loc.T("dictate.nothing")); return; }
        Store.AddExternal(text); // also in the history, in case the place it went to was the wrong one
        if (!Store.SetTextQuiet(text)) { pill?.Last(Loc.T("clip.copyFailed")); return; }
        // the user went on to another window meanwhile, or doesn't want pasting: the text waits on the clipboard
        if (!S.PasteDirectly || target == IntPtr.Zero || Native.Foreground() != target || Panel != null && new WindowInteropHelper(Panel).Handle == target) { pill?.Last(Loc.T("dictate.copied")); return; }
        pill?.Close();
        for (int i = 0; i < 40 && (Native.KeyDown(0x12) || Native.KeyDown(0x10) || Native.KeyDown(0x5B)); i++) await Task.Delay(25);
        Native.SendPaste();
    }
}
