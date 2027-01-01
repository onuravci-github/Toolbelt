using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Toolbelt;

[Flags]
public enum MemoryParts { None = 0, Programs = 1, Writes = 2, Cache = 4, All = 7 }

/// <summary>Memory in bytes. <paramref name="Free"/> is empty, <paramref name="Cache"/> is Windows' file cache: it counts as available too.</summary>
public readonly record struct MemoryState(long Total, long Free, long Cache)
{
    public long Used => Math.Max(0, Total - Free - Cache);
}

public sealed record MemoryResult(MemoryState Before, MemoryState After)
{
    /// <summary>What was emptied: the cache too when that was cleared, otherwise what the programs gave back.</summary>
    public long Freed => Math.Max(0, Math.Max(After.Free - Before.Free, Before.Used - After.Used));
}

/// <summary>
/// Frees memory the way Sysinternals' RAMMap does, through the same Windows call. Windows only lets an administrator do
/// that, so a second Toolbelt without any window is started with permission. It stays (asleep) until Toolbelt closes, so the
/// permission is asked once and not at every click. It can do nothing but clean.
/// </summary>
public static class MemoryCleaner
{
    public const string ArgHelper = "--memory-helper";
    static readonly SemaphoreSlim Gate = new(1, 1);
    static NamedPipeServerStream _pipe;

    public static bool HelperRunning => _pipe?.IsConnected == true;

    /// <summary>Throws OperationCanceledException when the permission was refused, Win32Exception when Windows said no.</summary>
    public static async Task<MemoryResult> Clean(MemoryParts parts, bool elevate = true)
    {
        await Gate.WaitAsync();
        try
        {
            if (!HelperRunning) await Start(elevate);
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2)); // writing to a slow disk takes a while
            await _pipe.WriteAsync(new[] { (byte)parts }, limit.Token);
            var b = new byte[7 * 8];
            await _pipe.ReadExactlyAsync(b, limit.Token);
            long At(int i) => BitConverter.ToInt64(b, i * 8);
            if (At(0) != 0) throw new Win32Exception((int)At(0));
            return new MemoryResult(new(At(1), At(2), At(3)), new(At(4), At(5), At(6)));
        }
        catch (Exception ex)
        {
            if (ex is not Win32Exception) Stop(); // no answer: the next click starts a new one
            if (ex is OperationCanceledException && ex is not PermissionRefused) throw new TimeoutException("The memory helper didn't answer.", ex);
            throw;
        }
        finally { Gate.Release(); }
    }

    public sealed class PermissionRefused : OperationCanceledException { }

    public static void Stop() { _pipe?.Dispose(); _pipe = null; }

    static async Task Start(bool elevate)
    {
        Stop();
        var name = AppPaths.Id + ".Memory." + Guid.NewGuid().ToString("N");
        _pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        try
        {
            // returns once the question of Windows has been answered
            using var p = await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{ArgHelper} {name}")
            {
                UseShellExecute = true, Verb = elevate ? "runas" : "", WindowStyle = ProcessWindowStyle.Hidden,
            }));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new PermissionRefused(); } // ERROR_CANCELLED
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await _pipe.WaitForConnectionAsync(limit.Token);
    }

    // ---------- the helper (runs as administrator) ----------

    /// <summary>Waits for one byte (what to clean), answers with seven numbers, until Toolbelt closes the connection.</summary>
    public static int RunHelper(string pipeName)
    {
        try
        {
            // Identification: whoever is on the other side can't borrow this process' administrator rights
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(10000);
            EnablePrivilege("SeProfileSingleProcessPrivilege");
            Rest();
            for (int b; (b = pipe.ReadByte()) >= 0;)
            {
                var answer = new long[7];
                try
                {
                    var r = CleanHere((MemoryParts)b & MemoryParts.All);
                    answer = new[] { 0, r.Before.Total, r.Before.Free, r.Before.Cache, r.After.Total, r.After.Free, r.After.Cache };
                }
                catch (Win32Exception ex) { answer[0] = ex.NativeErrorCode == 0 ? -1 : ex.NativeErrorCode; }
                pipe.Write(MemoryMarshal.AsBytes(answer.AsSpan()));
                Rest();
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { return 1; }
    }

    /// <summary>The helper itself should take next to nothing while it waits.</summary>
    static void Rest() { using var p = Process.GetCurrentProcess(); EmptyWorkingSet(p.Handle); }

    const int SystemMemoryListInformation = 80;
    const int EmptyWorkingSets = 2, FlushModifiedList = 3, PurgeStandbyList = 4;

    static MemoryResult CleanHere(MemoryParts parts)
    {
        var before = Now();
        // in this order: what programs give back goes to the "to be written" and the cache lists, which are emptied after that
        if (parts.HasFlag(MemoryParts.Programs)) Command(EmptyWorkingSets);
        if (parts.HasFlag(MemoryParts.Writes)) Command(FlushModifiedList);
        if (parts.HasFlag(MemoryParts.Cache)) Command(PurgeStandbyList);
        return new MemoryResult(before, Now());
    }

    static void Command(int command) => Check(NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int)));

    static MemoryState Now()
    {
        // SYSTEM_MEMORY_LIST_INFORMATION, in pages: zeroed, free, modified, modified-no-write, bad, standby by priority [8], repurposed [8], modified for the page file
        var n = new nuint[22];
        Check(NtQuerySystemInformation(SystemMemoryListInformation, n, n.Length * IntPtr.Size, out _));
        long cache = 0;
        for (int i = 5; i < 13; i++) cache += (long)n[i];
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception();
        long page = Environment.SystemPageSize;
        return new MemoryState((long)m.ullTotalPhys, (long)(n[0] + n[1]) * page, cache * page);
    }

    static void Check(int status) { if (status < 0) throw new Win32Exception(RtlNtStatusToDosError(status)); }

    static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8, out var token)) return; // ADJUST_PRIVILEGES | QUERY
        try
        {
            var p = new TOKEN_PRIVILEGES { Count = 1, Attributes = 2 }; // SE_PRIVILEGE_ENABLED
            if (LookupPrivilegeValue(null, name, out p.Luid)) AdjustTokenPrivileges(token, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TOKEN_PRIVILEGES { public int Count; public long Luid; public int Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ref int info, int length);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, [Out] nuint[] info, int length, out int returned);
    [DllImport("ntdll.dll")] static extern int RtlNtStatusToDosError(int status);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValue(string system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES p, int length, IntPtr prev, IntPtr returned);
}
