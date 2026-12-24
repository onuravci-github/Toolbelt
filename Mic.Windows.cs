using System.Runtime.InteropServices;

namespace Toolbelt;

/// <summary>The default microphone through Windows' own wave input, which also converts to 16 kHz mono.</summary>
public sealed unsafe class WindowsMicrophone : IMicrophone
{
    const int Rate = 16000, Block = Rate / 20, Blocks = 10; // 50 ms each, half a second in reserve

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Format { public short Tag, Channels; public int PerSecond, BytesPerSecond; public short Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

    IntPtr _in, _memory;
    Thread _reader;
    volatile bool _stop;
    double _level;
    readonly List<short> _sound = new(Rate * 30);

    public double Level => Volatile.Read(ref _level);

    public Task Start()
    {
        if (waveInGetNumDevs() == 0) throw new MicrophoneException("dictate.noMic");
        var f = new Format { Tag = 1, Channels = 1, PerSecond = Rate, BytesPerSecond = Rate * 2, Align = 2, Bits = 16 };
        int e = waveInOpen(out _in, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (e != 0) { _in = IntPtr.Zero; App.LogError(new Exception("waveInOpen " + e)); throw new MicrophoneException(e is 2 or 6 ? "dictate.noMic" : "dictate.micBlocked"); }
        int head = sizeof(Header);
        _memory = Marshal.AllocHGlobal(Blocks * (head + Block * 2));
        for (int i = 0; i < Blocks; i++)
        {
            var h = At(i);
            *h = new Header { Data = _memory + Blocks * head + i * Block * 2, Length = Block * 2 };
            if (waveInPrepareHeader(_in, h, head) != 0 || waveInAddBuffer(_in, h, head) != 0) { Close(); throw new MicrophoneException("dictate.micBlocked"); }
        }
        if (waveInStart(_in) != 0) { Close(); throw new MicrophoneException("dictate.micBlocked"); }
        _reader = new Thread(Read) { IsBackground = true, Name = "microphone", Priority = ThreadPriority.AboveNormal };
        _reader.Start();
        return Task.CompletedTask;
    }

    Header* At(int i) => (Header*)_memory + i;

    void Read()
    {
        int next = 0;
        while (!_stop)
        {
            if ((At(next)->Flags & 1) == 0) { Thread.Sleep(10); continue; } // WHDR_DONE
            Take(next);
            if (waveInAddBuffer(_in, At(next), sizeof(Header)) != 0) return; // unplugged: what was said so far is kept
            next = (next + 1) % Blocks;
        }
        // the rest: stopping hands every buffer back, the one being filled too
        waveInReset(_in);
        for (int i = 0; i < Blocks; i++, next = (next + 1) % Blocks) if ((At(next)->Flags & 1) != 0 && At(next)->Recorded > 0) Take(next);
    }

    void Take(int i)
    {
        var s = new ReadOnlySpan<short>((void*)At(i)->Data, At(i)->Recorded / 2);
        double sum = 0;
        foreach (var v in s) sum += (double)v * v;
        // speech lies between about -50 and -15 dB
        double db = 20 * Math.Log10(Math.Max(1, Math.Sqrt(sum / Math.Max(1, s.Length))) / 32768);
        Volatile.Write(ref _level, Math.Clamp((db + 52) / 38, 0, 1));
        lock (_sound) _sound.AddRange(s);
    }

    public float[] Stop()
    {
        Close();
        lock (_sound) return _sound.Select(v => v / 32768f).ToArray();
    }

    void Close()
    {
        _stop = true;
        _reader?.Join(2000);
        _reader = null;
        if (_in == IntPtr.Zero) return;
        waveInReset(_in);
        for (int i = 0; i < Blocks; i++) waveInUnprepareHeader(_in, At(i), sizeof(Header));
        waveInClose(_in);
        _in = IntPtr.Zero;
        Marshal.FreeHGlobal(_memory);
        _memory = IntPtr.Zero;
    }

    public void Dispose() => Close();

    [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref Format f, IntPtr callback, IntPtr data, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, Header* p, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, Header* p, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, Header* p, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
}
