using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;

namespace Teleinsta.App.Desktop;

/// <summary>Shows and hides the app: the close button only hides it, and Ctrl+Alt+H hides everything at once.</summary>
internal sealed class WindowPresence : IDisposable
{
    private const int HotKeyId = 1;
    private const uint KeyH = 0x48;

    private readonly Window _main;
    private readonly HwndSource _source;
    private readonly List<nint> _hidden = [];
    private bool _isExiting;

    public WindowPresence(Window main)
    {
        _main = main;
        var handle = new WindowInteropHelper(main).EnsureHandle();
        _source = HwndSource.FromHwnd(handle);
        _source.AddHook(OnMessage);
        HasHotKey = NativeMethods.RegisterHotKey(handle, HotKeyId, NativeMethods.ControlAltNoRepeat, KeyH);
        main.Closing += OnClosing;
    }

    /// <summary>False if another program already uses the same keys.</summary>
    public bool HasHotKey { get; }

    /// <summary>Hidden with the hotkey, so nothing may appear until the user comes back.</summary>
    public bool IsQuickHidden { get; private set; }

    public event Action? ClosedToTray;
    public event Action? QuickHidden;

    public void Show()
    {
        IsQuickHidden = false;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(_main);
        }

        foreach (var window in _hidden)
        {
            NativeMethods.ShowWindow(window, NativeMethods.ShowWithoutActivating);
        }

        _hidden.Clear();
        _main.Activate();
    }

    /// <summary>From now on closing the window really closes it.</summary>
    public void AllowExit() => _isExiting = true;

    public void Dispose()
    {
        NativeMethods.UnregisterHotKey(_source.Handle, HotKeyId);
        _source.RemoveHook(OnMessage);
    }

    private void Toggle()
    {
        if (!_main.IsVisible || _main.WindowState == WindowState.Minimized)
        {
            Show();
            return;
        }

        IsQuickHidden = true;
        QuickHidden?.Invoke();
        // Hide() would end a dialog such as the sign-in window, so those are hidden without telling WPF.
        foreach (var window in Application.Current.Windows.OfType<Window>().Where(w => w != _main && w.IsVisible))
        {
            var handle = new WindowInteropHelper(window).Handle;
            NativeMethods.ShowWindow(handle, NativeMethods.Hide);
            _hidden.Add(handle);
        }

        _main.Hide();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            _main.Hide();
            ClosedToTray?.Invoke();
        }
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.HotKeyMessage && wParam == HotKeyId)
        {
            handled = true;
            Toggle();
        }

        return 0;
    }
}
