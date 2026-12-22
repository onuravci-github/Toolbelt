using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Toolbelt;

/// <summary>An image as plain 32-bit BGRA pixels (sRGB, not premultiplied): what the QR reader, the palette and the history work with.</summary>
public sealed unsafe class Pix
{
    public readonly byte[] Bgra;
    public readonly int Width, Height;
    public Pix(byte[] bgra, int width, int height) { Bgra = bgra; Width = width; Height = height; }

    /// <summary>File types that can be opened as an image.</summary>
    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".jfif", ".tif", ".tiff", ".ico", ".heic", ".heif" };
    public static bool IsImage(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    static SKImageInfo Info(int w, int h) => new(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());

    /// <summary>Null when the file isn't an image or can't be read.</summary>
    public static Pix Load(string path, int maxSide = 0)
    {
        try { return Decode(File.ReadAllBytes(path), maxSide); } catch { return null; }
    }

    /// <summary>PNG, JPEG, GIF, WebP… directly; TIFF and HEIC through macOS. <paramref name="maxSide"/> above zero makes it smaller.</summary>
    public static Pix Decode(byte[] data, int maxSide = 0)
    {
        if (data == null || data.Length == 0) return null;
        Pix p = null;
        try
        {
            using var d = SKData.CreateCopy(data);
            using var codec = SKCodec.Create(d);
            if (codec != null && (long)codec.Info.Width * codec.Info.Height <= 400_000_000)
            {
                var i = Info(codec.Info.Width, codec.Info.Height);
                var px = new byte[i.BytesSize];
                fixed (byte* b = px)
                    if (codec.GetPixels(i, (IntPtr)b) is SKCodecResult.Success or SKCodecResult.IncompleteInput) p = new Pix(px, i.Width, i.Height).Upright((int)codec.EncodedOrigin);
            }
        }
        catch (Exception e) { App.LogError(e); }
        p ??= MacImage.Decode(data);
        return p == null || maxSide <= 0 || Math.Max(p.Width, p.Height) <= maxSide ? p : p.Resize(maxSide / (double)Math.Max(p.Width, p.Height));
    }

    T With<T>(Func<SKPixmap, T> f) { fixed (byte* b = Bgra) { using var m = new SKPixmap(Info(Width, Height), (IntPtr)b); return f(m); } }

    /// <summary>Fast PNG: a full screen is written in a moment, at a slightly larger size.</summary>
    public byte[] Png() => With(m => { using var d = m.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 3)); return d.ToArray(); });

    public byte[] Jpeg(int quality) => With(m => { using var d = m.Encode(new SKJpegEncoderOptions(quality)); return d.ToArray(); });

    public Pix Resize(double k)
    {
        int w = Math.Max(1, (int)Math.Round(Width * k)), h = Math.Max(1, (int)Math.Round(Height * k));
        var o = new byte[w * h * 4];
        fixed (byte* b = o)
        {
            using var to = new SKPixmap(Info(w, h), (IntPtr)b);
            With(m => m.ScalePixels(to, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)));
        }
        return new Pix(o, w, h);
    }

    /// <summary>Turns a photo the way the camera was held (EXIF orientation 1-8).</summary>
    internal Pix Upright(int exif)
    {
        if (exif is < 2 or > 8) return this;
        int w = exif >= 5 ? Height : Width, h = exif >= 5 ? Width : Height, W = Width - 1, H = Height - 1;
        var o = new byte[Bgra.Length];
        var from = MemoryMarshal.Cast<byte, uint>(Bgra); var to = MemoryMarshal.Cast<byte, uint>(o.AsSpan());
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (sx, sy) = exif switch { 2 => (W - x, y), 3 => (W - x, H - y), 4 => (x, H - y), 5 => (y, x), 6 => (y, H - x), 7 => (W - y, H - x), _ => (W - y, x) };
                to[y * w + x] = from[sy * Width + sx];
            }
        return new Pix(o, w, h);
    }

    public Pix Crop(int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, Width - 1); y = Math.Clamp(y, 0, Height - 1);
        w = Math.Clamp(w, 1, Width - x); h = Math.Clamp(h, 1, Height - y);
        var o = new byte[w * h * 4];
        for (int r = 0; r < h; r++) Buffer.BlockCopy(Bgra, ((y + r) * Width + x) * 4, o, r * w * 4, w * 4);
        return new Pix(o, w, h);
    }

    /// <summary>Transparent parts get this colour (for JPEG).</summary>
    public Pix Flatten(byte r, byte g, byte b)
    {
        var o = (byte[])Bgra.Clone();
        for (int i = 0; i < o.Length; i += 4)
        {
            int a = o[i + 3];
            if (a == 255) continue;
            o[i] = (byte)((o[i] * a + b * (255 - a)) / 255); o[i + 1] = (byte)((o[i + 1] * a + g * (255 - a)) / 255); o[i + 2] = (byte)((o[i + 2] * a + r * (255 - a)) / 255); o[i + 3] = 255;
        }
        return new Pix(o, Width, Height);
    }

    public Bitmap ToBitmap()
    {
        fixed (byte* b = Bgra) return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, (IntPtr)b, new PixelSize(Width, Height), new Vector(96, 96), Width * 4);
    }
}

/// <summary>macOS's own image reading, and its CGImage as pixels.</summary>
public static unsafe class MacImage
{
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", IO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateWithURL(IntPtr url, IntPtr options);
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateImageAtIndex(IntPtr source, nuint index, IntPtr options);
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, nuint index, IntPtr options);
    [DllImport(CG)] static extern nuint CGImageGetWidth(IntPtr image);
    [DllImport(CG)] static extern nuint CGImageGetHeight(IntPtr image);
    [DllImport(CG)] static extern IntPtr CGColorSpaceCreateWithName(IntPtr name);
    [DllImport(CG)] static extern IntPtr CGBitmapContextCreate(void* data, nuint width, nuint height, nuint bits, nuint stride, IntPtr space, uint info);
    [DllImport(CG)] static extern void CGContextDrawImage(IntPtr ctx, CGRect r, IntPtr image);

    public static Pix Decode(byte[] data)
    {
        if (!MacNative.Mac) return null;
        using var pool = ObjC.Pool.Open();
        IntPtr src = IntPtr.Zero, img = IntPtr.Zero, turned = IntPtr.Zero;
        try
        {
            if (data.Length > 0) src = CGImageSourceCreateWithData(ObjC.Data(data), IntPtr.Zero);
            if (src != IntPtr.Zero) img = CGImageSourceCreateImageAtIndex(src, 0, IntPtr.Zero);
            if (img == IntPtr.Zero) return null;
            // the same picture turned the way the camera was held (iPhone photos)
            turned = CGImageSourceCreateThumbnailAtIndex(src, 0, Turned(Math.Max((long)CGImageGetWidth(img), (long)CGImageGetHeight(img))));
            return FromCGImage(turned != IntPtr.Zero ? turned : img);
        }
        finally { ObjC.Release(turned); ObjC.Release(img); ObjC.Release(src); }
    }

    /// <summary>Options for a picture whose longer side has at most this many pixels, turned the way the camera was held.</summary>
    static IntPtr Turned(long px)
    {
        var o = ObjC.Call("NSMutableDictionary", "dictionary");
        void Set(string key, IntPtr number) { var k = ObjC.Constant("ImageIO", key); if (k != IntPtr.Zero && number != IntPtr.Zero) ObjC.SendVoid(o, ObjC.Sel("setObject:forKey:"), number, k); }
        Set("kCGImageSourceCreateThumbnailFromImageAlways", ObjC.Call("NSNumber", "numberWithBool:", 1));
        Set("kCGImageSourceCreateThumbnailWithTransform", ObjC.Call("NSNumber", "numberWithBool:", 1));
        Set("kCGImageSourceThumbnailMaxPixelSize", ObjC.Call("NSNumber", "numberWithLongLong:", (IntPtr)px));
        return o;
    }

    /// <summary>
    /// A picture file (JPEG, PNG, HEIC, TIFF, camera files, Photoshop…) made small while it is read. macOS does it inside this process,
    /// without another program that could fail to answer. Null if it can't. For a background thread.
    /// </summary>
    public static Pix DecodeFile(string path, int px)
    {
        if (!MacNative.Mac) return null;
        using var pool = ObjC.Pool.Open();
        IntPtr src = IntPtr.Zero, img = IntPtr.Zero;
        try
        {
            var url = ObjC.FileUrl(path);
            if (url != IntPtr.Zero) src = CGImageSourceCreateWithURL(url, IntPtr.Zero);
            if (src != IntPtr.Zero) img = CGImageSourceCreateThumbnailAtIndex(src, 0, Turned(px));
            return FromCGImage(img);
        }
        finally { ObjC.Release(img); ObjC.Release(src); }
    }

    /// <summary>Draws the image into sRGB pixels, so colours are the same numbers on every display profile.</summary>
    public static Pix FromCGImage(IntPtr img)
    {
        if (img == IntPtr.Zero) return null;
        int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img);
        if (w < 1 || h < 1 || (long)w * h > 400_000_000) return null;
        var px = new byte[w * h * 4];
        var name = ObjC.Constant("CoreGraphics", "kCGColorSpaceSRGB");
        var space = name == IntPtr.Zero ? IntPtr.Zero : CGColorSpaceCreateWithName(name);
        if (space == IntPtr.Zero) return null;
        try
        {
            fixed (byte* b = px)
            {
                var ctx = CGBitmapContextCreate(b, (nuint)w, (nuint)h, 8, (nuint)w * 4, space, 2 | 8192); // BGRA, premultiplied
                if (ctx == IntPtr.Zero) return null;
                CGContextDrawImage(ctx, new CGRect { W = w, H = h }, img);
                ObjC.Release(ctx);
            }
        }
        finally { ObjC.Release(space); }
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a is 0 or 255) continue;
            px[i] = (byte)Math.Min(255, px[i] * 255 / a); px[i + 1] = (byte)Math.Min(255, px[i + 1] * 255 / a); px[i + 2] = (byte)Math.Min(255, px[i + 2] * 255 / a);
        }
        return new Pix(px, w, h);
    }
}
