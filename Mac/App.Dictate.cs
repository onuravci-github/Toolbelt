namespace Toolbelt;

/// <summary>Dictation in the running app: its shortcut, the bar at the bottom, and putting the text where the user was.</summary>
public partial class App
{
    public Dictation Dictation { get; private set; }
    DictatePill _pill;
    internal DictatePill DictatePill => _pill;
    /// <summary>Tests: a pretend microphone.</summary>
    internal static Func<IMicrophone> TestMicrophone;
    internal static bool? TestModel;
    /// <summary>A model is there.</summary>
    public bool CanDictate => TestModel ?? SpeechModel.Usable(S.DictateModel) != null;
    public bool DictateHotkeyOk { get; private set; } = true;
    public string DictateHotkeyName => Keys.Name(S.DictateMods, S.DictateKey, S.DictateLetter);

    void SetUpDictation()
    {
        Dictation = new Dictation(S, () => TestMicrophone?.Invoke() ?? new MacMicrophone());
        Dictation.Changed += () => { if (Dictation.Now is Dictation.Step.Recording or Dictation.Step.Writing) _pill?.Paint(); };
        RegisterDictateHotkey();
    }

    /// <summary>The shortcut belongs to Toolbelt only when dictation can be used: a model is there and the tool is on the dock.</summary>
    public void RegisterDictateHotkey()
    {
        if (!_system) return;
        if (ToolList.IsShown(S, "dictate") && CanDictate) DictateHotkeyOk = Hotkey.Register(S.DictateMods, Keys.Find(S.DictateLetter, S.DictateKey), ToggleDictation, Hotkey.Dictate);
        else { Hotkey.Clear(Hotkey.Dictate); DictateHotkeyOk = true; }
    }

    public bool ApplyDictateHotkey(uint mods, uint code)
    {
        if (mods == S.HotkeyMods && code == S.HotkeyKey) return false;
        if (_system && !Hotkey.Register(mods, code, ToggleDictation, Hotkey.Dictate)) return false;
        S.DictateMods = mods; S.DictateKey = code; S.DictateLetter = Keys.Letter((ushort)code);
        S.Save();
        return true;
    }

    /// <summary>The shortcut or the button: starts, and the next time ends the recording.</summary>
    public async void ToggleDictation()
    {
        if (Dictation.Now == Dictation.Step.Recording) { await FinishDictation(); return; }
        if (Dictation.Now != Dictation.Step.Idle) return;
        if (!CanDictate) { if (Panel?.View.Key != "dictate") OpenTool("dictate"); return; }
        if (Panel != null) { ClosePanel(trim: false); MacNative.ActivateNow(_previous); }
        _pill?.Close();
        var pill = _pill = new DictatePill(Dictation);
        pill.Done += async () => await FinishDictation();
        pill.Cancelled += () => { Dictation.Cancel(); pill.Close(); };
        pill.Closed += (_, _) => { if (_pill == pill) _pill = null; };
        pill.Appear();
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
        RememberApp();
        var target = MacNative.FrontApp();
        var pill = _pill;
        string text;
        try { text = await Dictation.Finish(); }
        catch (Exception ex) { LogError(ex); pill?.Last(Loc.T(ex is MicrophoneException ? ex.Message : "dictate.failed")); return; }
        if (text == null) return; // cancelled
        if (text.Length == 0) { pill?.Last(Loc.T("dictate.nothing")); return; }
        Store.AddExternal(text); // also in the history, in case the place it went to was the wrong one
        if (!Store.SetTextQuiet(text)) { pill?.Last(Loc.T("clip.copyFailed")); return; }
        // the user went on to another app meanwhile, or pasting isn't wanted or allowed: the text waits on the clipboard
        if (!S.PasteDirectly || !MacNative.CanPaste || target == null || !Equals(MacNative.FrontApp(), target)) { pill?.Last(Loc.T("dictate.copied")); return; }
        pill?.Close();
        for (int i = 0; i < 40 && MacNative.ModifiersDown; i++) await Task.Delay(25);
        MacNative.SendPaste();
    }
}
