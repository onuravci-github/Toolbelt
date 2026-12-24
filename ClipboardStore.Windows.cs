using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

/// <summary>The Windows side of the clipboard history: reading and writing the system clipboard, and the image files (WPF).</summary>
public sealed partial class ClipboardStore
{
    DateTime _ignoreUntil;

    void Capture()
    {
        if (!_s.SaveHistory || IsPaused || DateTime.Now < _ignoreUntil) return;
        IDataObject data = null;
        for (int i = 0; i < 4 && data == null; i++)
        {
            try { data = Clipboard.GetDataObject(); }
            catch { Thread.Sleep(40); }
        }
        if (data == null) return;
        try
        {
            // apps mark secrets (password managers) so clipboard managers skip them
            var fmts = data.GetFormats(false);
            if (fmts.Contains("ExcludeClipboardContentFromMonitorProcessing") || fmts.Contains("Clipboard Viewer Ignore")) return;
            if (fmts.Contains("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms
                && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;

            string source = OwnerProcess();
            if (source != null && _s.ExcludedApps.Any(a => string.Equals(TrimExe(a), source, StringComparison.OrdinalIgnoreCase))) return;

            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                AddText(ClipKind.Files, string.Join("\n", files), files.ToList(), source);
                return;
            }
            if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                var t = data.GetData(DataFormats.UnicodeText) as string;
                if (!string.IsNullOrWhiteSpace(t)) AddText(IsLink(t) ? ClipKind.Link : ClipKind.Text, t, null, source);
                return;
            }
            if (_s.KeepImages)
            {
                var img = ReadImage(data);
                if (img != null) AddImage(img, source);
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    static string OwnerProcess()
    {
        try
        {
            var h = GetClipboardOwner();
            if (h == IntPtr.Zero) return null;
            GetWindowThreadProcessId(h, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return null; }
    }

    static BitmapSource ReadImage(IDataObject data)
    {
        // "PNG" keeps transparency; the DIB path (GetImage) is the fallback
        try
        {
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
            {
                var dec = BitmapDecoder.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var f = dec.Frames[0]; f.Freeze(); return f;
            }
        }
        catch { }
        try { var b = Clipboard.GetImage(); b?.Freeze(); return b; } catch { return null; }
    }

    internal void AddImage(BitmapSource img, string source)
    {
        var conv = img.Format == PixelFormats.Bgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int stride = conv.PixelWidth * 4;
        var px = new byte[stride * conv.PixelHeight];
        conv.CopyPixels(px, stride, 0);
        AddImage(px, conv.PixelWidth, conv.PixelHeight, source);
    }

    static void SaveImageFiles(byte[] px, int width, int height, ClipItem item)
    {
        var full = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, px, width * 4);
        full.Freeze();
        SavePng(full, item.ImagePath);
        SaveThumb(full, item.ThumbPath);
    }

    static void SavePng(BitmapSource b, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    static void SaveThumb(BitmapSource b, string path)
    {
        double s = Math.Min(1.0, 400.0 / Math.Max(b.PixelWidth, b.PixelHeight * 1.6));
        BitmapSource t = s < 1 ? new TransformedBitmap(b, new ScaleTransform(s, s)) : b;
        // flatten transparency onto the card colour so the JPEG looks right
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1C, 0x33)), null, new Rect(0, 0, t.PixelWidth, t.PixelHeight));
            dc.DrawImage(t, new Rect(0, 0, t.PixelWidth, t.PixelHeight));
        }
        var rt = new RenderTargetBitmap(Math.Max(1, t.PixelWidth), Math.Max(1, t.PixelHeight), 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        var enc = new JpegBitmapEncoder { QualityLevel = 86 };
        enc.Frames.Add(BitmapFrame.Create(rt));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    bool WriteToClipboard(ClipItem it)
    {
        _ignoreUntil = DateTime.Now.AddMilliseconds(400);
        switch (it.Kind)
        {
            case ClipKind.Image:
                var bmp = LoadFull(it);
                if (bmp == null) return false;
                var dobj = new DataObject();
                dobj.SetImage(bmp);
                using (var ms = new MemoryStream())
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    enc.Save(ms);
                    dobj.SetData("PNG", new MemoryStream(ms.ToArray()));
                }
                Clipboard.SetDataObject(dobj, true);
                break;
            case ClipKind.Files:
                var col = new System.Collections.Specialized.StringCollection();
                col.AddRange(it.Files.Where(File.Exists).Concat(it.Files.Where(Directory.Exists)).Distinct().ToArray());
                if (col.Count == 0) { Clipboard.SetText(it.Text); break; }
                Clipboard.SetFileDropList(col);
                break;
            default:
                Clipboard.SetText(it.Text);
                break;
        }
        return true;
    }

    /// <summary>Puts text on the clipboard without adding it to history twice.</summary>
    public bool SetTextQuiet(string text)
    {
        _ignoreUntil = DateTime.Now.AddMilliseconds(400);
        try { Clipboard.SetText(text); return true; } catch (Exception ex) { App.LogError(ex); return false; }
    }

    /// <summary>Puts an image on the clipboard without adding it to history or triggering the QR check.</summary>
    public void SetImageQuiet(BitmapSource b)
    {
        _ignoreUntil = DateTime.Now.AddMilliseconds(600);
        try { Clipboard.SetImage(b); } catch (Exception ex) { App.LogError(ex); }
    }

    public static BitmapSource LoadFull(ClipItem it)
    {
        try
        {
            using var fs = File.OpenRead(it.ImagePath);
            var d = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var f = d.Frames[0]; f.Freeze(); return f;
        }
        catch { return null; }
    }

    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
