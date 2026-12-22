using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>A shortcut that works in every app (Carbon hot keys: no special permission needed).</summary>
public static unsafe class Hotkey
{
    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    [StructLayout(LayoutKind.Sequential)] struct EventType { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] struct KeyId { public uint Signature, Id; }
    [DllImport(Carbon)] static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(IntPtr target, delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> handler, nuint count, EventType* types, IntPtr data, IntPtr* handlerRef);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint code, uint mods, KeyId id, IntPtr target, uint options, IntPtr* hotKey);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(IntPtr hotKey);

    [DllImport(Carbon)] static extern int CopySymbolicHotKeys(IntPtr* list);

    static IntPtr _key; static Action _act; static bool _installed;

    [UnmanagedCallersOnly] static int OnKey(IntPtr next, IntPtr ev, IntPtr data) { Dispatcher.UIThread.Post(() => _act?.Invoke()); return 0; }

    /// <summary>Settings bits (⌥=1, ⌃=2, ⇧=4, ⌘=8) to Carbon's.</summary>
    static uint CarbonMods(uint m) => ((m & Keys.Option) != 0 ? 0x800u : 0) | ((m & Keys.Control) != 0 ? 0x1000u : 0) | ((m & Keys.Shift) != 0 ? 0x200u : 0) | ((m & Keys.Command) != 0 ? 0x100u : 0);

    /// <summary>macOS's own shortcuts (⌘Space, ⌘Tab, screenshots…): registering one of them "works" but it never arrives.</summary>
    static bool UsedByMac(uint mods, uint code)
    {
        IntPtr list = IntPtr.Zero;
        if (CopySymbolicHotKeys(&list) != 0 || list == IntPtr.Zero) return false;
        using var pool = ObjC.Pool.Open();
        try
        {
            foreach (var k in ObjC.Items(list))
            {
                long Value(string key) => ObjC.Call(k, "objectForKey:", ObjC.Str(key)) is var v && v != IntPtr.Zero ? (long)ObjC.Call(v, "longLongValue") : -1;
                if (ObjC.Call(k, "objectForKey:", ObjC.Str("kHISymbolicHotKeyEnabled")) is var on && on != IntPtr.Zero && ObjC.Bool(on, ObjC.Sel("boolValue"))
                    && Value("kHISymbolicHotKeyCode") == code && (Value("kHISymbolicHotKeyModifiers") & 0x1B00) == mods) return true;
            }
            return false;
        }
        finally { ObjC.Release(list); }
    }

    /// <summary>Replaces the current shortcut. False if macOS or another app has it.</summary>
    public static bool Register(uint mods, uint code, Action act)
    {
        if (!MacNative.Mac) return true;
        try
        {
            Clear();
            _act = act;
            if (UsedByMac(CarbonMods(mods), code)) return false;
            if (!_installed)
            {
                var t = new EventType { Class = 0x6B657962 /* 'keyb' */, Kind = 5 /* pressed */ };
                if (InstallEventHandler(GetApplicationEventTarget(), &OnKey, 1, &t, IntPtr.Zero, null) != 0) return false;
                _installed = true;
            }
            IntPtr k;
            if (RegisterEventHotKey(code, CarbonMods(mods), new KeyId { Signature = 0x54426C74 /* 'TBlt' */, Id = 1 }, GetApplicationEventTarget(), 0, &k) != 0) return false;
            _key = k;
            return true;
        }
        catch (Exception e) { App.LogError(e); return false; }
    }

    public static void Clear() { if (_key != IntPtr.Zero) { UnregisterEventHotKey(_key); _key = IntPtr.Zero; } }
}
