namespace Teleinsta.App.Desktop;

/// <summary>
/// Two copies would fight over the same session, so a second one only asks the first to show itself.
/// The installer uses the quit signal to close the app before replacing its files.
/// </summary>
public sealed class RunningApp : IDisposable
{
    private readonly EventWaitHandle _show;
    private readonly EventWaitHandle _quit;
    private readonly List<RegisteredWaitHandle> _waits = [];

    /// <param name="name">Also used by scripts/installer/Setup.cs.</param>
    public RunningApp(string name = @"Local\Teleinsta")
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show", out var isFirst);
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Quit");
        IsFirst = isFirst;
        if (!isFirst)
        {
            _show.Set();
        }
    }

    public bool IsFirst { get; }

    /// <summary>The actions run on a background thread.</summary>
    public void Listen(Action show, Action quit)
    {
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, -1, false));
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => quit(), null, -1, false));
    }

    public void Dispose()
    {
        foreach (var wait in _waits)
        {
            wait.Unregister(null);
        }

        _show.Dispose();
        _quit.Dispose();
    }
}
