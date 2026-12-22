using System.Collections.Concurrent;

namespace Toolbelt;

/// <summary>
/// One background thread for one part of the system (the pasteboard, Finder icons). Some macOS calls wait for another app, a
/// question on the screen or a server that is gone, or never come back at all; then only this thread waits, never the screens, and
/// everybody who asked gets a substitute answer in time. A thread that doesn't come back is replaced a few times at most; after
/// that, questions are answered with the substitute at once until one of the lost ones returns.
/// </summary>
public sealed class Worker
{
    sealed class Line { public readonly BlockingCollection<Func<bool>> Jobs = new(); public long Since; public bool Lost; } // Since: when the running job began, 0 = none

    readonly string _name;
    readonly int _patience;
    readonly bool _replaces;
    readonly object _gate = new();
    Line _line;
    int _spares;
    bool _doubt;
    static int _running;
    [ThreadStatic] static Worker _mine; // whose thread this is

    /// <summary>Some call is still running somewhere: the usual way out of the app could wait for it for ever.</summary>
    public static bool AnyRunning => Volatile.Read(ref _running) > 0;

    /// <param name="spares">How many lost threads are replaced. 0 for a part of the system that must never be used by two threads at once.</param>
    public Worker(string name, int patienceMs = 2000, int spares = 3) { _name = name; _patience = patienceMs; _spares = spares; _replaces = spares > 0; _line = Start(); }

    Line Start()
    {
        var line = new Line();
        new Thread(() =>
        {
            _mine = this;
            foreach (var job in line.Jobs.GetConsumingEnumerable())
            {
                lock (_gate) line.Since = Environment.TickCount64;
                Interlocked.Increment(ref _running);
                bool ran = job();
                Interlocked.Decrement(ref _running);
                lock (_gate) { line.Since = 0; if (ran) _doubt = false; if (line.Lost) _spares++; } // it was only slow
            }
        }) { IsBackground = true, Name = _name }.Start();
        return line;
    }

    long Waits => _line.Since == 0 ? 0 : Environment.TickCount64 - _line.Since;

    /// <summary>False since a call took too long, until one comes back.</summary>
    public bool Healthy { get { lock (_gate) return !_doubt && Waits <= _patience; } }

    /// <summary>The running job is given up: a new thread takes over what waits behind it. False if there have been too many.</summary>
    bool Replace()
    {
        if (_spares == 0) return false;
        _spares--;
        var old = _line;
        old.Lost = true;
        _line = Start();
        while (old.Jobs.TryTake(out var job)) _line.Jobs.Add(job);
        old.Jobs.CompleteAdding();
        return true;
    }

    /// <summary>The answer, or <paramref name="otherwise"/> after an error or when it takes longer than <paramref name="ms"/>.</summary>
    public async Task<T> Ask<T>(Func<T> job, T otherwise, int ms = 5000)
    {
        if (_mine == this) return Try(job, otherwise);
        bool late = false;
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Waits > _patience) { _doubt = true; if (!Replace()) return otherwise; }
            // in doubt only one at a time tries; the others don't wait for the same thing
            if (_doubt && (_line.Since != 0 || _line.Jobs.Count > 0)) return otherwise;
            // a job nobody waits for any more is not started (a copy that arrives long after "couldn't copy" would only surprise)
            _line.Jobs.Add(() =>
            {
                if (Volatile.Read(ref late)) return false;
                answer.TrySetResult(Try(job, otherwise));
                return true;
            });
        }
        if (await Task.WhenAny(answer.Task, Task.Delay(ms)).ConfigureAwait(false) == answer.Task) return answer.Task.Result;
        Volatile.Write(ref late, true);
        lock (_gate) if (_replaces && Waits >= Math.Min(ms, _patience) / 2) _doubt = true; // not when it only had to queue
        return otherwise;
    }

    /// <summary>The same for places that need the answer at once: the caller waits, but only for a moment.</summary>
    public T Now<T>(Func<T> job, T otherwise, int ms = 1000) => _mine == this ? Try(job, otherwise) : Task.Run(() => Ask(job, otherwise, ms)).GetAwaiter().GetResult();

    static T Try<T>(Func<T> job, T otherwise)
    {
        try { return job(); } catch (Exception e) { App.LogError(e); return otherwise; }
    }

    /// <summary>Waits for a task, but not longer than this.</summary>
    public static async Task<T> Limit<T>(Task<T> task, int ms, T otherwise, Action<T> late = null)
    {
        if (await Task.WhenAny(task, Task.Delay(ms)) == task) return await task;
        _ = task.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) late?.Invoke(t.Result); else if (t.Exception != null) App.LogError(t.Exception); }, TaskScheduler.Default);
        return otherwise;
    }
}
