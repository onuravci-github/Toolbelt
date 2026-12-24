using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Whisper.net;

namespace Toolbelt;

/// <summary>The microphone, recorded as 16 kHz mono samples (Windows: Mic.Windows.cs, Mac: Mac\MacMic.cs).</summary>
public interface IMicrophone : IDisposable
{
    /// <summary>Starts recording; throws <see cref="MicrophoneException"/> when there is none or it isn't allowed.</summary>
    Task Start();
    /// <summary>How loud it is right now, 0..1.</summary>
    double Level { get; }
    /// <summary>Stops and returns everything that was recorded.</summary>
    float[] Stop();
}

/// <summary>The message is the key of a text for the user.</summary>
public sealed class MicrophoneException(string key) : Exception(key);

/// <summary>
/// The speech models (OpenAI Whisper in the ggml form of whisper.cpp, MIT licence). One is downloaded when the user asks for it;
/// after that everything works without the internet. The file is checked against its known checksum before it is used.
/// </summary>
public sealed record SpeechModel(string Key, string File, long Bytes, string Sha256)
{
    public static readonly SpeechModel[] All =
    {
        new("small", "ggml-small-q5_1.bin", 190085487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb"),
        new("turbo", "ggml-large-v3-turbo-q5_0.bin", 574041195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2"),
    };

    const string Source = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    /// <summary>Not a cache folder: macOS empties those by itself.</summary>
    static string Dir =>
#if MAC
        Path.Combine(AppPaths.Data, "speech");
#else
        Path.Combine(AppPaths.Cache, "speech");
#endif
    public string FilePath => Path.Combine(Dir, File);
    public bool Ready => new FileInfo(FilePath) is { Exists: true } f && f.Length == Bytes;
    public static SpeechModel Of(string key) => All.FirstOrDefault(m => m.Key == key) ?? All[0];
    /// <summary>The wanted model, or the other one if only that is there; null = none yet.</summary>
    public static SpeechModel Usable(string key) => Of(key) is { Ready: true } m ? m : All.FirstOrDefault(x => x.Ready);

    public void Delete() { try { System.IO.File.Delete(FilePath); } catch (Exception ex) { App.LogError(ex); } }

    /// <summary>Downloads the model; goes on where an earlier try stopped. Progress is 0..1.</summary>
    public async Task Download(Action<double> progress, CancellationToken stop, string source = null)
    {
        Directory.CreateDirectory(Dir);
        var part = FilePath + ".part";
        long have = System.IO.File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > Bytes) { System.IO.File.Delete(part); have = 0; }
        if (have < Bytes)
        {
            using var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var ask = new HttpRequestMessage(HttpMethod.Get, (source ?? Source) + File);
            ask.Headers.UserAgent.ParseAdd("Toolbelt");
            if (have > 0) ask.Headers.Range = new RangeHeaderValue(have, null);
            using var first = CancellationTokenSource.CreateLinkedTokenSource(stop);
            first.CancelAfter(30000);
            using var r = await web.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, first.Token);
            r.EnsureSuccessStatusCode();
            if (r.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0; // the server starts from the beginning
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(part))!).AvailableFreeSpace < Bytes - have + (100L << 20)) throw new IOException("disk full");
            await using var from = await r.Content.ReadAsStreamAsync(stop);
            await using var to = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, true);
            var buf = new byte[1 << 17];
            long told = 0;
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
            while (true)
            {
                idle.CancelAfter(45000);
                int n = await from.ReadAsync(buf, idle.Token);
                if (n == 0) break;
                await to.WriteAsync(buf.AsMemory(0, n), stop);
                have += n;
                if (have > Bytes) break;
                if (Environment.TickCount64 - told > 200) { told = Environment.TickCount64; progress(have / (double)Bytes); }
            }
        }
        string sum;
        await using (var f = System.IO.File.OpenRead(part)) sum = f.Length == Bytes ? Convert.ToHexString(await SHA256.HashDataAsync(f, stop)).ToLowerInvariant() : f.Length < Bytes ? null : "";
        if (sum == null) throw new IOException("The download stopped early."); // kept, the next try goes on from here
        if (sum != Sha256) { System.IO.File.Delete(part); throw new IOException("The downloaded file is damaged."); }
        System.IO.File.Move(part, FilePath, true);
        progress(1);
    }
}

/// <summary>
/// Speaking instead of typing: records, turns the recording into text on this computer (Whisper) and hands the text over.
/// The model is in memory only around a dictation. Shared by the Windows and the Mac app; call it from the UI thread.
/// </summary>
public sealed class Dictation : IDisposable
{
    public enum Step { Idle, Starting, Recording, Writing }

    /// <summary>Longest recording; then it is finished by itself.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    readonly Settings _s;
    readonly Func<IMicrophone> _newMicrophone;
    readonly SemaphoreSlim _engine = new(1);
    IMicrophone _mic;
    WhisperFactory _factory;
    string _loaded;
    CancellationTokenSource _writing;
    int _round;

    public Step Now { get; private set; }
    public DateTime Since { get; private set; }
    public double Level => _mic?.Level ?? 0;
    public event Action Changed;

    /// <summary>Tests: used instead of the real engine.</summary>
    internal Func<float[], string, Task<string>> TestEngine;

    public Dictation(Settings s, Func<IMicrophone> newMicrophone) { _s = s; _newMicrophone = newMicrophone; }

    void Go(Step s) { Now = s; Changed?.Invoke(); }

    /// <summary>The language to write in: "tr", "en" or "auto".</summary>
    public static string Language(Settings s) => s.DictateLanguage is "tr" or "en" or "auto" ? s.DictateLanguage : Loc.Lang;

    /// <summary>Starts recording. False (and an exception with a text key) when it can't.</summary>
    public async Task Start()
    {
        if (Now != Step.Idle) return;
        int round = ++_round;
        Go(Step.Starting);
        var mic = _newMicrophone();
        try { await mic.Start(); }
        catch { mic.Dispose(); if (round == _round) Go(Step.Idle); throw; }
        if (round != _round) { mic.Dispose(); return; } // cancelled while macOS was asking
        _mic = mic;
        Since = DateTime.Now;
        Go(Step.Recording);
        // the model is loaded while the user speaks, so the text comes sooner
        if (TestEngine == null && SpeechModel.Usable(_s.DictateModel) is { } m) _ = Task.Run(async () => { await _engine.WaitAsync(); try { Load(m); } catch (Exception ex) { App.LogError(ex); } finally { _engine.Release(); } });
    }

    /// <summary>Ends the recording and returns the text; "" when nothing was said.</summary>
    public async Task<string> Finish()
    {
        if (Now != Step.Recording) return null;
        int round = _round;
        var sound = _mic.Stop();
        _mic.Dispose();
        _mic = null;
        Go(Step.Writing);
        var stop = _writing = new CancellationTokenSource();
        try
        {
            if (!HasVoice(sound)) return "";
            var lang = Language(_s);
            var text = TestEngine != null ? await TestEngine(sound, lang) : await Task.Run(() => Write(sound, lang, stop.Token));
            return round == _round ? text : null;
        }
        catch (OperationCanceledException) { return null; }
        finally
        {
            stop.Dispose();
            if (round == _round) { _writing = null; Go(Step.Idle); }
            _ = Unload(round);
        }
    }

    /// <summary>Throws the recording away.</summary>
    public void Cancel()
    {
        if (Now == Step.Idle) return;
        _round++;
        try { _writing?.Cancel(); } catch (ObjectDisposedException) { }
        _writing = null;
        _mic?.Dispose();
        _mic = null;
        Go(Step.Idle);
        _ = Unload(_round);
    }

    void Load(SpeechModel m)
    {
        if (_loaded == m.Key) return;
        _factory?.Dispose();
        _factory = null; _loaded = null;
        _factory = WhisperFactory.FromPath(m.FilePath);
        _loaded = m.Key;
    }

    async Task<string> Write(float[] sound, string lang, CancellationToken stop)
    {
        var m = SpeechModel.Usable(_s.DictateModel) ?? throw new MicrophoneException("dictate.noModel");
        await _engine.WaitAsync(stop);
        try
        {
            Load(m);
            var b = _factory.CreateBuilder().WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8)).WithNoContext();
            b = lang == "auto" ? b.WithLanguageDetection() : b.WithLanguage(lang);
            await using var p = b.Build();
            var parts = new List<string>();
            await foreach (var s in p.ProcessAsync(sound, stop)) parts.Add(s.Text);
            return Clean(parts);
        }
        finally { _engine.Release(); }
    }

    /// <summary>A minute after the last dictation the model leaves the memory (it takes 200 to 600 MB).</summary>
    async Task Unload(int round)
    {
        await Task.Delay(60000);
        if (round != _round || Now != Step.Idle) return;
        await _engine.WaitAsync();
        try { _factory?.Dispose(); _factory = null; _loaded = null; }
        finally { _engine.Release(); }
        App.Current?.ScheduleTrim(500);
    }

    /// <summary>Was anything said? Whisper makes up sentences when it is given silence.</summary>
    internal static bool HasVoice(float[] sound)
    {
        const int frame = 480; // 30 ms
        if (sound.Length < 16000 * 3 / 10) return false;
        var loud = new List<double>(sound.Length / frame + 1);
        for (int i = 0; i + frame <= sound.Length; i += frame)
        {
            double sum = 0;
            for (int k = 0; k < frame; k++) sum += sound[i + k] * sound[i + k];
            loud.Add(Math.Sqrt(sum / frame));
        }
        loud.Sort();
        // a fifth of a second clearly above the room's own noise
        double noise = loud[loud.Count / 10], top = loud[Math.Max(0, loud.Count - 8)];
        return top > 0.004 && (top > noise * 2.2 || top > 0.05);
    }

    /// <summary>The pieces as one text, without sound descriptions such as "[MÜZİK]" or "(gülüyor)".</summary>
    internal static string Clean(IEnumerable<string> parts)
    {
        // a piece brings its own space when it starts a new word; it can also begin in the middle of one
        var t = string.Concat(parts.Where(p => !Regex.IsMatch(p.Trim(), @"^[\[(*♪].*[\])*♪]\.?$")));
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    public void Dispose() { Cancel(); if (_engine.Wait(0)) { _factory?.Dispose(); _factory = null; _loaded = null; _engine.Release(); } }
}
