using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

/// <summary>Win32 helpers: monitors, screen capture, window styles and placement.</summary>
public static class Native
{
    public readonly record struct Monitor(IntPtr Handle, Int32Rect Bounds, Int32Rect Work, double Scale);

    /// <summary>All monitors, in physical pixels, with their DPI scale.</summary>
    public static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) =>
        {
            list.Add(Describe(h));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static Monitor Describe(IntPtr h)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(h, ref mi);
        double scale = 1;
        try { if (GetDpiForMonitor(h, 0, out uint dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
        return new Monitor(h, mi.rcMonitor.ToRect(), mi.rcWork.ToRect(), scale);
    }

    /// <summary>The monitor under the mouse cursor.</summary>
    public static Monitor MonitorAtCursor()
    {
        GetCursorPos(out var p);
        return Describe(MonitorFromPoint(p, 2));
    }

    public static Monitor MonitorOf(IntPtr hwnd) => Describe(MonitorFromWindow(hwnd, 2));

    public static Monitor MonitorAt(int x, int y) => Describe(MonitorFromPoint(new POINT { X = x, Y = y }, 1));

    public static Int32Rect WindowRect(Window w)
    {
        GetWindowRect(new WindowInteropHelper(w).Handle, out var r);
        return r.ToRect();
    }

    public static void MovePhysical(Window w, int x, int y)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
    }

    public static Int32Rect WindowRect(IntPtr h) => GetWindowRect(h, out var r) ? r.ToRect() : Int32Rect.Empty;

    /// <summary>Moves another program's window; that program may be busy, so nothing waits for it.</summary>
    public static void MoveOther(IntPtr h, int x, int y) => SetWindowPos(h, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010 | 0x4000); // NOSIZE | NOACTIVATE | ASYNCWINDOWPOS

    /// <summary>The window that has the keyboard focus right now (to paste into it later).</summary>
    public static IntPtr Foreground() => GetForegroundWindow();
    public static void Focus(IntPtr h) { if (h != IntPtr.Zero && IsWindow(h)) SetForegroundWindow(h); }

    /// <summary>Sends Ctrl+V to the focused window.</summary>
    public static void SendPaste()
    {
        var inputs = new INPUT[]
        {
            Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true),
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    static INPUT Key(ushort vk, bool up) => new() { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } };

    /// <summary>Is a key physically held down (to wait for the hotkey's modifiers to be released)?</summary>
    public static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Gives unused memory back to Windows (called after a tool window closes).</summary>
    public static void TrimMemory()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); EmptyWorkingSet(p.Handle); } catch { }
    }

    public static Monitor PrimaryMonitor() => Describe(MonitorFromPoint(new POINT { X = 0, Y = 0 }, 1));

    public static bool Contains(Int32Rect r, int x, int y) => Placement.Contains(r, x, y);

    public static (int X, int Y) CursorPos() { GetCursorPos(out var p); return (p.X, p.Y); }

    /// <summary>Copies a part of the screen (physical pixels) into a frozen Bgra32 bitmap.</summary>
    public static BitmapSource CaptureScreen(Int32Rect r)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, r.Width, r.Height);
            old = SelectObject(mem, bmp);
            BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT
            SelectObject(mem, old); old = IntPtr.Zero;
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            // Bgr32 is what the screen gives: every consumer reads 4 bytes per pixel and ignores (or converts) alpha
            BitmapSource outBmp = src.Format == PixelFormats.Bgr32 || src.Format == PixelFormats.Bgra32 || src.Format == PixelFormats.Pbgra32
                ? src : new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
            outBmp.Freeze();
            return outBmp;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Hides the window from Alt+Tab and the taskbar.</summary>
    public static void MakeToolWindow(Window w, bool noActivate = false)
    {
        var h = new WindowInteropHelper(w).Handle;
        long ex = GetWindowLongPtr(h, -20).ToInt64();
        ex |= 0x00000080; // WS_EX_TOOLWINDOW
        ex &= ~0x00040000L; // WS_EX_APPWINDOW
        if (noActivate) ex |= 0x08000000; // WS_EX_NOACTIVATE
        SetWindowLongPtr(h, -20, new IntPtr(ex));
    }

    /// <summary>
    /// Windows keeps every top-level window at least ~130 px wide (the minimum tracking size), even borderless ones.
    /// The dock is much narrower than that, so it answers WM_GETMINMAXINFO with a 1 px minimum.
    /// </summary>
    public static void AllowTinyWindow(Window w)
    {
        var src = HwndSource.FromHwnd(new WindowInteropHelper(w).Handle);
        src?.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == 0x0024) // WM_GETMINMAXINFO
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lp);
                mmi.ptMinTrackSize.X = 1;
                mmi.ptMinTrackSize.Y = 1;
                Marshal.StructureToPtr(mmi, lp, false);
            }
            return IntPtr.Zero;
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

    /// <summary>Mouse clicks and drops go through the window (WS_EX_TRANSPARENT | WS_EX_LAYERED).</summary>
    public static void MakeClickThrough(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        long ex = GetWindowLongPtr(h, -20).ToInt64() | 0x00000020 | 0x00080000;
        SetWindowLongPtr(h, -20, new IntPtr(ex));
    }

    /// <summary>Turns WS_EX_NOACTIVATE on or off (a click on such a window never steals the focus).</summary>
    public static void SetNoActivate(Window w, bool on)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        long ex = GetWindowLongPtr(h, -20).ToInt64();
        ex = on ? ex | 0x08000000 : ex & ~0x08000000L;
        SetWindowLongPtr(h, -20, new IntPtr(ex));
    }

    /// <summary>Puts a topmost window above the other topmost windows without moving or activating it.</summary>
    public static void RaiseTopmost(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    /// <summary>Places the window at an exact physical-pixel rectangle.</summary>
    public static void PlacePhysical(Window w, Int32Rect r, bool topmost = true)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowPos(h, topmost ? new IntPtr(-1) : IntPtr.Zero, r.X, r.Y, r.Width, r.Height, (uint)(0x0010 | (topmost ? 0 : 0x0004))); // SWP_NOACTIVATE
    }

    public static void ForceForeground(Window w)
    {
        // the hotkey and tray clicks give this process the right to take the foreground
        SetForegroundWindow(new WindowInteropHelper(w).Handle);
    }

    public static bool IsForeground(Window w) => GetForegroundWindow() == new WindowInteropHelper(w).Handle;

    // ---------- P/Invoke ----------

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public Int32Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    delegate bool MonitorEnumProc(IntPtr h, IntPtr dc, ref RECT r, IntPtr data);

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
}
