using System.Collections.Concurrent;

namespace Toolbelt;

/// <summary>
/// One background thread for one part of the system (the pasteboard, Finder icons). Some macOS calls wait for another app, a
/// question on the screen or a server that is gone; then only this thread waits, never the screens, and everybody who asked gets
/// a substitute answer in time.
/// </summary>
public sealed class Worker
{
    readonly BlockingCollection<Action> _jobs = new();
    readonly Thread _thread;
    readonly int _patience;
    long _since; // when the running job began, 0 = none

    public Worker(string name, int patienceMs = 2000)
    {
        _patience = patienceMs;
        _thread = new Thread(() =>
        {
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                Interlocked.Exchange(ref _since, Environment.TickCount64);
                try { job(); } finally { Interlocked.Exchange(ref _since, 0); }
            }
        }) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>A job doesn't come to an end: new ones are answered at once with the substitute instead of queueing up.</summary>
    public bool Stuck => Interlocked.Read(ref _since) is var t && t != 0 && Environment.TickCount64 - t > _patience;

    /// <summary>The answer, or <paramref name="otherwise"/> after an error or when it takes longer than <paramref name="ms"/>.</summary>
    public async Task<T> Ask<T>(Func<T> job, T otherwise, int ms = 5000)
    {
        if (Thread.CurrentThread == _thread) return Try(job, otherwise);
        if (Stuck) return otherwise;
        bool late = false;
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        // a job nobody waits for any more is not started (a copy that arrives long after "couldn't copy" would only surprise)
        _jobs.Add(() => answer.TrySetResult(Volatile.Read(ref late) ? otherwise : Try(job, otherwise)));
        if (await Task.WhenAny(answer.Task, Task.Delay(ms)).ConfigureAwait(false) == answer.Task) return answer.Task.Result;
        Volatile.Write(ref late, true);
        return otherwise;
    }

    /// <summary>The same for places that need the answer at once: the caller waits, but only for a moment.</summary>
    public T Now<T>(Func<T> job, T otherwise, int ms = 1000) => Thread.CurrentThread == _thread ? Try(job, otherwise) : Task.Run(() => Ask(job, otherwise, ms)).GetAwaiter().GetResult();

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
