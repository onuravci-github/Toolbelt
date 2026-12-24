using System.Runtime.InteropServices;

namespace Toolbelt;

/// <summary>The Mac's microphone (AVAudioRecorder) into a small sound file that is read and deleted again.</summary>
public sealed class MacMicrophone : IMicrophone
{
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern float SendFloat(IntPtr o, IntPtr sel, nint channel);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr SendNumber(IntPtr o, IntPtr sel, double v);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr SendInt(IntPtr o, IntPtr sel, int v);

    IntPtr _rec;
    readonly string _file = Path.Combine(Path.GetTempPath(), "toolbelt-" + Guid.NewGuid().ToString("N") + ".wav");

    /// <summary>0 = not asked yet, 1 or 2 = not allowed, 3 = allowed.</summary>
    static int Access()
    {
        using var pool = ObjC.Pool.Open();
        ObjC.Load("AVFoundation");
        return (int)ObjC.Call("AVCaptureDevice", "authorizationStatusForMediaType:", ObjC.Str("soun"));
    }

    public async Task Start()
    {
        if (!MacNative.Mac) throw new MicrophoneException("dictate.noMic");
        if (Access() == 0)
        {
            using (ObjC.Pool.Open()) ObjC.IgnoreAnswer(b => ObjC.SendVoid(ObjC.Class("AVCaptureDevice"), ObjC.Sel("requestAccessForMediaType:completionHandler:"), ObjC.Str("soun"), b));
            for (int i = 0; i < 300 && Access() == 0; i++) await Task.Delay(200); // macOS is asking
        }
        if (Access() != 3) throw new MicrophoneException("dictate.micBlocked");
        using var pool = ObjC.Pool.Open();
        if (ObjC.Call("AVCaptureDevice", "defaultDeviceWithMediaType:", ObjC.Str("soun")) == IntPtr.Zero) throw new MicrophoneException("dictate.noMic");
        var set = ObjC.Call("NSMutableDictionary", "dictionary");
        void Put(string key, IntPtr number) => ObjC.SendVoid(set, ObjC.Sel("setObject:forKey:"), number, ObjC.Str(key));
        IntPtr I(int v) => SendInt(ObjC.Class("NSNumber"), ObjC.Sel("numberWithInt:"), v);
        Put("AVFormatIDKey", I(0x6C70636D)); // 'lpcm'
        Put("AVSampleRateKey", SendNumber(ObjC.Class("NSNumber"), ObjC.Sel("numberWithDouble:"), 16000));
        Put("AVNumberOfChannelsKey", I(1));
        Put("AVLinearPCMBitDepthKey", I(16));
        Put("AVLinearPCMIsFloatKey", I(0));
        Put("AVLinearPCMIsBigEndianKey", I(0));
        _rec = ObjC.Send(ObjC.Call("AVAudioRecorder", "alloc"), ObjC.Sel("initWithURL:settings:error:"), ObjC.FileUrl(_file), set, IntPtr.Zero);
        if (_rec == IntPtr.Zero) throw new MicrophoneException("dictate.micBlocked");
        ObjC.SetBool(_rec, ObjC.Sel("setMeteringEnabled:"), true);
        if (!ObjC.Bool(_rec, ObjC.Sel("record"))) throw new MicrophoneException("dictate.micBlocked");
    }

    public double Level
    {
        get
        {
            if (_rec == IntPtr.Zero) return 0;
            ObjC.SendVoid(_rec, ObjC.Sel("updateMeters"));
            return Math.Clamp((SendFloat(_rec, ObjC.Sel("averagePowerForChannel:"), 0) + 52) / 38, 0, 1);
        }
    }

    public float[] Stop()
    {
        if (_rec == IntPtr.Zero) return Array.Empty<float>();
        ObjC.SendVoid(_rec, ObjC.Sel("stop"));
        try { return Samples(File.ReadAllBytes(_file)); }
        catch (Exception ex) { App.LogError(ex); return Array.Empty<float>(); }
        finally { Dispose(); }
    }

    /// <summary>The 16-bit samples of a WAV file.</summary>
    internal static float[] Samples(byte[] wav)
    {
        for (int i = 12; i + 8 <= wav.Length;)
        {
            int size = BitConverter.ToInt32(wav, i + 4);
            if (wav.AsSpan(i, 4).SequenceEqual("data"u8))
            {
                int n = Math.Min(size < 0 ? int.MaxValue : size, wav.Length - i - 8) / 2;
                var o = new float[n];
                for (int k = 0; k < n; k++) o[k] = BitConverter.ToInt16(wav, i + 8 + k * 2) / 32768f;
                return o;
            }
            if (size < 0) break;
            i += 8 + size + (size & 1);
        }
        return Array.Empty<float>();
    }

    public void Dispose()
    {
        if (_rec != IntPtr.Zero) { ObjC.SendVoid(_rec, ObjC.Sel("stop")); ObjC.Release(_rec); _rec = IntPtr.Zero; }
        try { File.Delete(_file); } catch { }
    }
}
