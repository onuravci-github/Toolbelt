using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

/// <summary>The computer as the phone uses it: pictures of a screen, the mouse and the keyboard. Tests put a pretend one here.</summary>
internal interface IRemoteDesk : IDisposable
{
    IReadOnlyList<Int32Rect> Screens { get; }
    /// <summary>A picture of the screen, at most <paramref name="longest"/> pixels wide or high, as Bgr32. null = it can't be seen now (locked, administrator question).</summary>
    byte[] Picture(Int32Rect screen, int longest, out int w, out int h);
    (int X, int Y)? Cursor { get; }
    void Move(int x, int y);
    void Button(int which, bool down);
    void Wheel(int dx, int dy);
    void Key(ushort vk, bool down);
    void Type(string text);
    /// <summary>The screen must not switch itself off while someone is watching it from the phone.</summary>
    void StayAwake();
}

/// <summary>The real screen, mouse and keyboard. Windows itself keeps the lock screen, administrator questions and programs running as administrator out of reach.</summary>
internal sealed unsafe class WindowsDesk : IRemoteDesk
{
    /// <summary>Marks what comes from here (tests catch it before it reaches anything).</summary>
    internal static readonly IntPtr Mark = 0x54424C54;

    IntPtr _dc, _bmp, _old, _bits;
    int _w, _h;

    public IReadOnlyList<Int32Rect> Screens => Native.Monitors().Select(m => m.Bounds).OrderBy(b => (b.X != 0 || b.Y != 0, b.X, b.Y)).ToList();

    public byte[] Picture(Int32Rect screen, int longest, out int w, out int h)
    {
        double k = Math.Min(1, longest / (double)Math.Max(screen.Width, screen.Height));
        (w, h) = (Math.Max(1, (int)(screen.Width * k)), Math.Max(1, (int)(screen.Height * k)));
        // another desktop has the screen: the lock screen or an administrator question
        var desk = OpenInputDesktop(0, false, 1);
        if (desk == IntPtr.Zero) return null;
        CloseDesktop(desk);
        var from = GetDC(IntPtr.Zero);
        if (from == IntPtr.Zero) return null;
        try
        {
            if (!Room(from, w, h)) return null;
            bool ok;
            if (k == 1) ok = BitBlt(_dc, 0, 0, w, h, from, screen.X, screen.Y, 0x00CC0020);
            else
            {
                SetStretchBltMode(_dc, 4); // HALFTONE: small text stays readable
                SetBrushOrgEx(_dc, 0, 0, IntPtr.Zero);
                ok = StretchBlt(_dc, 0, 0, w, h, from, screen.X, screen.Y, screen.Width, screen.Height, 0x00CC0020);
            }
            if (!ok) return null;
            GdiFlush();
            var o = new byte[w * h * 4];
            Marshal.Copy(_bits, o, 0, o.Length);
            return o;
        }
        finally { ReleaseDC(IntPtr.Zero, from); }
    }

    bool Room(IntPtr like, int w, int h)
    {
        if (_bmp != IntPtr.Zero && _w == w && _h == h) return true;
        Free();
        _dc = CreateCompatibleDC(like);
        var bi = new BITMAPINFOHEADER { biSize = sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        _bmp = CreateDIBSection(like, ref bi, 0, out _bits, IntPtr.Zero, 0);
        if (_dc == IntPtr.Zero || _bmp == IntPtr.Zero) { Free(); return false; }
        _old = SelectObject(_dc, _bmp);
        (_w, _h) = (w, h);
        return true;
    }

    void Free()
    {
        if (_old != IntPtr.Zero) SelectObject(_dc, _old);
        if (_bmp != IntPtr.Zero) DeleteObject(_bmp);
        if (_dc != IntPtr.Zero) DeleteDC(_dc);
        _dc = _bmp = _old = _bits = IntPtr.Zero;
    }

    public void Dispose() => Free();

    public (int X, int Y)? Cursor => GetCursorPos(out var p) ? (p.X, p.Y) : null;

    public void Move(int x, int y)
    {
        var v = new Int32Rect(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
        var (ax, ay) = Absolute(x, y, v);
        Mouse(ax, ay, 0, 0x0001 | 0x8000 | 0x4000); // MOVE | ABSOLUTE | VIRTUALDESK
    }

    /// <summary>A pixel of the whole desktop (all monitors) on Windows' 0…65535 scale, so that it lands on exactly that pixel.</summary>
    internal static (int X, int Y) Absolute(int x, int y, Int32Rect all)
    {
        static int One(int p, int from, int size) => (int)((((long)Math.Clamp(p - from, 0, size - 1) * 2 + 1) * 65536 / size + 1) / 2);
        return (One(x, all.X, all.Width), One(y, all.Y, all.Height));
    }

    public void Button(int which, bool down) => Mouse(0, 0, 0, which == 1 ? (down ? 0x0008u : 0x0010u) : which == 2 ? (down ? 0x0020u : 0x0040u) : down ? 0x0002u : 0x0004u);

    public void Wheel(int dx, int dy)
    {
        if (dy != 0) Mouse(0, 0, dy, 0x0800);
        if (dx != 0) Mouse(0, 0, dx, 0x1000);
    }

    static void Mouse(int x, int y, int data, uint flags)
    {
        var i = new INPUT { type = 0, mi = new MOUSEINPUT { dx = x, dy = y, mouseData = data, dwFlags = flags, dwExtraInfo = Mark } };
        SendInput(1, &i, sizeof(INPUT));
    }

    public void Key(ushort vk, bool down)
    {
        // arrows, Delete, Home… and the Windows key are "extended": without it Shift with an arrow means the number pad
        bool ext = vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or 0x5C;
        var i = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = (ext ? 1u : 0) | (down ? 0 : 2u), dwExtraInfo = Mark } };
        SendInput(1, &i, sizeof(INPUT));
    }

    /// <summary>Types the letters themselves, whatever keyboard layout is set (ğ, ş, ı, emoji…).</summary>
    public void Type(string text)
    {
        var two = stackalloc INPUT[2];
        foreach (var c in text)
        {
            if (c == '\n') { Key(0x0D, true); Key(0x0D, false); continue; }
            if (c == '\t') { Key(0x09, true); Key(0x09, false); continue; }
            if (char.IsControl(c)) continue;
            two[0] = new INPUT { type = 1, ki = new KEYBDINPUT { wScan = c, dwFlags = 4, dwExtraInfo = Mark } };
            two[1] = new INPUT { type = 1, ki = new KEYBDINPUT { wScan = c, dwFlags = 4 | 2, dwExtraInfo = Mark } };
            SendInput(2, two, sizeof(INPUT));
        }
    }

    public void StayAwake() => SetThreadExecutionState(0x1 | 0x2);

    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant, colors; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public MOUSEINPUT mi; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT* inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint use, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}

/// <summary>What changed between two pictures, and a part of a picture as JPEG.</summary>
internal static class RemotePicture
{
    /// <summary>The smallest rectangle around everything that changed, on a 16-pixel grid (JPEG works in such blocks); empty = nothing did.</summary>
    public static Int32Rect Changed(byte[] was, byte[] now, int w, int h)
    {
        if (was == null || was.Length != now.Length) return new Int32Rect(0, 0, w, h);
        int line = w * 4, top = 0, bottom = h;
        bool Same(int y) => now.AsSpan(y * line, line).SequenceEqual(was.AsSpan(y * line, line));
        while (top < h && Same(top)) top++;
        if (top == h) return Int32Rect.Empty;
        while (Same(bottom - 1)) bottom--;
        int left = line, right = 0;
        for (int y = top; y < bottom; y++)
        {
            var a = now.AsSpan(y * line, line);
            var b = was.AsSpan(y * line, line);
            int l = a[..left].CommonPrefixLength(b[..left]);
            left = Math.Min(left, l);
            if (a[right..].SequenceEqual(b[right..])) continue;
            int r = line;
            while (r - 64 > right && a.Slice(r - 64, 64).SequenceEqual(b.Slice(r - 64, 64))) r -= 64;
            right = Math.Max(right, r);
        }
        left = left / 4 & ~15; top &= ~15;
        right = Math.Min(w, (right + 3) / 4 + 15 & ~15); bottom = Math.Min(h, bottom + 15 & ~15);
        return new Int32Rect(left, top, right - left, bottom - top);
    }

    public static Int32Rect Both(Int32Rect a, Int32Rect b)
    {
        if (a.IsEmpty || !a.HasArea) return b;
        if (b.IsEmpty || !b.HasArea) return a;
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new Int32Rect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }

    public static byte[] Jpeg(byte[] bgr, int w, Int32Rect part, int quality)
    {
        var src = BitmapSource.Create(part.Width, part.Height, 96, 96, PixelFormats.Bgr32, null, Cut(bgr, w, part), part.Width * 4);
        var e = new JpegBitmapEncoder { QualityLevel = quality };
        e.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        e.Save(ms);
        return ms.ToArray();
    }

    static byte[] Cut(byte[] p, int w, Int32Rect r)
    {
        if (r.X == 0 && r.Width == w) return r.Y == 0 && r.Height * w * 4 == p.Length ? p : p[(r.Y * w * 4)..((r.Y + r.Height) * w * 4)];
        var o = new byte[r.Width * r.Height * 4];
        for (int y = 0; y < r.Height; y++) Buffer.BlockCopy(p, ((r.Y + y) * w + r.X) * 4, o, y * r.Width * 4, r.Width * 4);
        return o;
    }
}
