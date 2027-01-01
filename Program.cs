namespace Toolbelt;

static class Program
{
    /// <summary>The memory helper runs without WPF, so that it stays small; everything else is the app.</summary>
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == MemoryCleaner.ArgHelper) return MemoryCleaner.RunHelper(args[1]);
        App.Main();
        return Environment.ExitCode;
    }
}
