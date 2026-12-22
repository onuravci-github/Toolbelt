using System.Runtime.InteropServices;
using Avalonia.Input;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>Mac key codes: from a pressed key, to a name on the user's keyboard layout, and back.</summary>
public static unsafe class Keys
{
    public const uint Option = 1, Control = 2, Shift = 4, Command = 8; // the same bits the Windows settings use for Alt, Ctrl, Shift, Win

    static readonly Dictionary<PhysicalKey, ushort> Codes = new()
    {
        [PhysicalKey.A] = 0, [PhysicalKey.S] = 1, [PhysicalKey.D] = 2, [PhysicalKey.F] = 3, [PhysicalKey.H] = 4, [PhysicalKey.G] = 5, [PhysicalKey.Z] = 6, [PhysicalKey.X] = 7,
        [PhysicalKey.C] = 8, [PhysicalKey.V] = 9, [PhysicalKey.IntlBackslash] = 10, [PhysicalKey.B] = 11, [PhysicalKey.Q] = 12, [PhysicalKey.W] = 13, [PhysicalKey.E] = 14, [PhysicalKey.R] = 15,
        [PhysicalKey.Y] = 16, [PhysicalKey.T] = 17, [PhysicalKey.Digit1] = 18, [PhysicalKey.Digit2] = 19, [PhysicalKey.Digit3] = 20, [PhysicalKey.Digit4] = 21, [PhysicalKey.Digit6] = 22, [PhysicalKey.Digit5] = 23,
        [PhysicalKey.Equal] = 24, [PhysicalKey.Digit9] = 25, [PhysicalKey.Digit7] = 26, [PhysicalKey.Minus] = 27, [PhysicalKey.Digit8] = 28, [PhysicalKey.Digit0] = 29, [PhysicalKey.BracketRight] = 30, [PhysicalKey.O] = 31,
        [PhysicalKey.U] = 32, [PhysicalKey.BracketLeft] = 33, [PhysicalKey.I] = 34, [PhysicalKey.P] = 35, [PhysicalKey.Enter] = 36, [PhysicalKey.L] = 37, [PhysicalKey.J] = 38, [PhysicalKey.Quote] = 39,
        [PhysicalKey.K] = 40, [PhysicalKey.Semicolon] = 41, [PhysicalKey.Backslash] = 42, [PhysicalKey.Comma] = 43, [PhysicalKey.Slash] = 44, [PhysicalKey.N] = 45, [PhysicalKey.M] = 46, [PhysicalKey.Period] = 47,
        [PhysicalKey.Tab] = 48, [PhysicalKey.Space] = 49, [PhysicalKey.Backquote] = 50, [PhysicalKey.Backspace] = 51,
        [PhysicalKey.F1] = 122, [PhysicalKey.F2] = 120, [PhysicalKey.F3] = 99, [PhysicalKey.F4] = 118, [PhysicalKey.F5] = 96, [PhysicalKey.F6] = 97, [PhysicalKey.F7] = 98, [PhysicalKey.F8] = 100,
        [PhysicalKey.F9] = 101, [PhysicalKey.F10] = 109, [PhysicalKey.F11] = 103, [PhysicalKey.F12] = 111, [PhysicalKey.F13] = 105, [PhysicalKey.F14] = 107, [PhysicalKey.F15] = 113, [PhysicalKey.F16] = 106,
        [PhysicalKey.F17] = 64, [PhysicalKey.F18] = 79, [PhysicalKey.F19] = 80,
        [PhysicalKey.Home] = 115, [PhysicalKey.PageUp] = 116, [PhysicalKey.Delete] = 117, [PhysicalKey.End] = 119, [PhysicalKey.PageDown] = 121,
        [PhysicalKey.ArrowLeft] = 123, [PhysicalKey.ArrowRight] = 124, [PhysicalKey.ArrowDown] = 125, [PhysicalKey.ArrowUp] = 126,
    };

    static readonly Dictionary<ushort, string> Special = new()
    {
        [36] = "↩", [48] = "⇥", [49] = "Space", [51] = "⌫", [115] = "↖", [116] = "⇞", [117] = "⌦", [119] = "↘", [121] = "⇟", [123] = "←", [124] = "→", [125] = "↓", [126] = "↑",
    };

    public static ushort? Code(PhysicalKey k) => Codes.TryGetValue(k, out var c) ? c : null;
    public static bool IsFunctionKey(ushort code) => Codes.Any(c => c.Value == code && c.Key.ToString() is ['F', >= '0' and <= '9', ..]);

    public static uint Mods(KeyModifiers m) => (m.HasFlag(KeyModifiers.Alt) ? Option : 0) | (m.HasFlag(KeyModifiers.Control) ? Control : 0) | (m.HasFlag(KeyModifiers.Shift) ? Shift : 0) | (m.HasFlag(KeyModifiers.Meta) ? Command : 0);

    /// <summary>The letter or digit on this key ("" for others, such as F5 or an arrow).</summary>
    public static string Letter(ushort code) => Special.ContainsKey(code) || IsFunctionKey(code) ? "" : Translate(code, false) is { Length: 1 } t && char.IsLetterOrDigit(t[0]) ? t : "";

    /// <summary>The key to register: where the letter is on the current layout, else the usual key.</summary>
    public static uint Find(string letter, uint usual) => letter is { Length: 1 } ? CodeOf(letter[0], false) ?? usual : usual;

    /// <summary>"⌃⌥Q": the modifiers in the order Apple writes them, then the key as it is printed on this keyboard.</summary>
    public static string Name(uint mods, uint code, string letter = null)
    {
        var s = ((mods & Control) != 0 ? "⌃" : "") + ((mods & Option) != 0 ? "⌥" : "") + ((mods & Shift) != 0 ? "⇧" : "") + ((mods & Command) != 0 ? "⌘" : "");
        return s + (string.IsNullOrEmpty(letter) ? KeyName((ushort)code) : letter.ToUpper(Loc.Culture));
    }

    /// <summary>The same for a menu, where macOS writes the shortcut in its own column; null for a key menus can't show.</summary>
    public static KeyGesture Gesture(uint mods, uint code, string letter)
    {
        var name = string.IsNullOrEmpty(letter) ? code == 49 ? "Space" : IsFunctionKey((ushort)code) ? KeyName((ushort)code) : null : char.IsAsciiDigit(letter[0]) ? "D" + letter : letter.ToUpperInvariant();
        if (name == null || !name.All(char.IsAsciiLetterOrDigit) || !Enum.TryParse<Key>(name, out var k)) return null;
        return new KeyGesture(k, ((mods & Option) != 0 ? KeyModifiers.Alt : 0) | ((mods & Control) != 0 ? KeyModifiers.Control : 0) | ((mods & Shift) != 0 ? KeyModifiers.Shift : 0) | ((mods & Command) != 0 ? KeyModifiers.Meta : 0));
    }

    static string KeyName(ushort code)
    {
        if (Special.TryGetValue(code, out var n)) return n;
        if (IsFunctionKey(code)) return Codes.First(c => c.Value == code).Key.ToString();
        var t = Translate(code, false);
        if (!string.IsNullOrWhiteSpace(t)) return t.ToUpper(Loc.Culture);
        var k = Codes.FirstOrDefault(c => c.Value == code).Key.ToString();
        return k.StartsWith("Digit") ? k[5..] : k;
    }

    /// <summary>The key that types this character on the current layout (⌘V is not the same key on every keyboard).</summary>
    public static ushort? CodeOf(char c, bool command)
    {
        // a layout without this letter (Russian…): the user's last Latin layout decides
        foreach (bool latin in new[] { false, true })
            for (ushort i = 0; i <= 50; i++) if (Translate(i, command, latin) == c.ToString()) return i;
        return null;
    }

    // ---------- the current keyboard layout (Carbon) ----------

    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(Carbon)] static extern IntPtr TISCopyCurrentKeyboardLayoutInputSource();
    [DllImport(Carbon)] static extern IntPtr TISCopyCurrentASCIICapableKeyboardLayoutInputSource();
    [DllImport(Carbon)] static extern IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr key);
    [DllImport(Carbon)] static extern byte LMGetKbdType();
    [DllImport(Carbon)] static extern int UCKeyTranslate(IntPtr layout, ushort code, ushort action, uint modifiers, uint keyboard, uint options, uint* dead, nuint max, nuint* length, char* text);
    [DllImport(CF)] static extern IntPtr CFDataGetBytePtr(IntPtr data);

    /// <summary>On the main thread only: macOS ends the process when these are called from another one.</summary>
    static string Translate(ushort code, bool command, bool latin = false)
    {
        if (!MacNative.Mac || !Dispatcher.UIThread.CheckAccess()) return null;
        try
        {
            var src = latin ? TISCopyCurrentASCIICapableKeyboardLayoutInputSource() : TISCopyCurrentKeyboardLayoutInputSource();
            if (src == IntPtr.Zero) return null;
            try
            {
                var key = ObjC.Constant("Carbon", "kTISPropertyUnicodeKeyLayoutData");
                if (key == IntPtr.Zero) return null;
                var data = TISGetInputSourceProperty(src, key);
                if (data == IntPtr.Zero) return null;
                uint dead = 0; nuint len = 0; var buf = stackalloc char[8];
                int err = UCKeyTranslate(CFDataGetBytePtr(data), code, 3 /* display */, command ? 1u : 0u, LMGetKbdType(), 1 /* no dead keys */, &dead, 8, &len, buf);
                return err == 0 && len > 0 ? new string(buf, 0, (int)len) : null;
            }
            finally { ObjC.Release(src); }
        }
        catch (Exception e) { App.LogError(e); return null; }
    }
}
