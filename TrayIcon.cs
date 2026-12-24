using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Toolbelt;

/// <summary>
/// One hidden window for everything system-wide: the tray icon (Shell_NotifyIcon), the global hotkey
/// (RegisterHotKey) and clipboard change notifications (AddClipboardFormatListener). No WinForms.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    const int WM_TRAY = 0x8000 + 57;
    const int WM_HOTKEY = 0x0312, WM_CLIPBOARDUPDATE = 0x031D;
    const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    const int HOTKEY_ID = 0x5442, DICTATE_ID = 0x5443;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    readonly HwndSource _src;
    readonly uint _taskbarCreated;
    IntPtr _hIcon;
    readonly string _tip;
    bool _added, _hotkey, _clip;

    public event Action Click;
    public event Action MenuRequested;
    public event Action HotkeyPressed;
    public event Action DictatePressed;
    public event Action ClipboardChanged;

    public TrayIcon(string tip)
    {
        _tip = tip;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        var p = new HwndSourceParameters(AppPaths.Id + ".Tray") { Width = 0, Height = 0, WindowStyle = 0 };
        _src = new HwndSource(p);
        _src.AddHook(WndProc);
        _hIcon = LoadAppIcon();
        Add();
    }

    public IntPtr Handle => _src.Handle;

    void Add()
    {
        var d = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
    }

    NOTIFYICONDATA NewData(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _src.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_TRAY,
        hIcon = _hIcon,
        szTip = _tip.Length > 127 ? _tip[..127] : _tip,
        szInfo = "", szInfoTitle = "",
    };

    /// <summary>Registers the global hotkey. Returns false if another app is using it.</summary>
    public bool RegisterHotkey(uint mods, uint vk)
    {
        if (_hotkey) { UnregisterHotKey(_src.Handle, HOTKEY_ID); _hotkey = false; }
        if (vk == 0) return true;
        _hotkey = RegisterHotKey(_src.Handle, HOTKEY_ID, mods | MOD_NOREPEAT, vk);
        return _hotkey;
    }

    /// <summary>The dictation's own hotkey; key 0 gives it back. Returns false if another app is using it.</summary>
    public bool RegisterDictate(uint mods, uint vk)
    {
        UnregisterHotKey(_src.Handle, DICTATE_ID);
        return vk == 0 || RegisterHotKey(_src.Handle, DICTATE_ID, mods | MOD_NOREPEAT, vk);
    }

    public void PauseHotkey() { if (_hotkey) { UnregisterHotKey(_src.Handle, HOTKEY_ID); _hotkey = false; } }

    /// <summary>Starts listening for clipboard changes.</summary>
    public void WatchClipboard()
    {
        if (!_clip) _clip = AddClipboardFormatListener(_src.Handle);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAY)
        {
            int ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONUP) Click?.Invoke();
            else if (ev == WM_RBUTTONUP) MenuRequested?.Invoke();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == DICTATE_ID)
        {
            DictatePressed?.Invoke();
            handled = true;
        }
        else if (msg == WM_CLIPBOARDUPDATE)
        {
            ClipboardChanged?.Invoke();
            handled = true;
        }
        else if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            Add(); // Explorer restarted
        }
        return IntPtr.Zero;
    }

    /// <summary>Loads the app icon (from the app.ico resource) at tray size; falls back to the stock app icon.</summary>
    static IntPtr LoadAppIcon()
    {
        try
        {
            int want = GetSystemMetrics(49); // SM_CXSMICON (DPI-aware)
            if (want <= 0) want = 16;
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            if (res != null)
            {
                byte[] ico;
                using (var ms = new MemoryStream()) { res.Stream.CopyTo(ms); ico = ms.ToArray(); }
                int count = BitConverter.ToUInt16(ico, 4);
                int best = -1, bestW = 0;
                for (int i = 0; i < count; i++)
                {
                    int e = 6 + i * 16;
                    int w = ico[e] == 0 ? 256 : ico[e];
                    bool better = best < 0
                        || (w >= want && (bestW < want || w < bestW))
                        || (w < want && bestW < want && w > bestW);
                    if (better) { best = i; bestW = w; }
                }
                if (best >= 0)
                {
                    int be = 6 + best * 16;
                    int size = BitConverter.ToInt32(ico, be + 8), off = BitConverter.ToInt32(ico, be + 12);
                    var img = new byte[size];
                    Array.Copy(ico, off, img, 0, size);
                    var h = CreateIconFromResourceEx(img, (uint)size, true, 0x00030000, want, want, 0);
                    if (h != IntPtr.Zero) return h;
                }
            }
        }
        catch { }
        return LoadIcon(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION
    }

    public void Dispose()
    {
        if (_hotkey) { UnregisterHotKey(_src.Handle, HOTKEY_ID); _hotkey = false; }
        if (_clip) { RemoveClipboardFormatListener(_src.Handle); _clip = false; }
        if (_added) { var d = NewData(0); Shell_NotifyIcon(NIM_DELETE, ref d); _added = false; }
        _src.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] bits, uint size, bool icon, uint ver, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr LoadIcon(IntPtr hInst, IntPtr name);
}
