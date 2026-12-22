using System.Runtime.InteropServices;

namespace Teleinsta.App.Desktop;

internal static class NativeMethods
{
    public const int HotKeyMessage = 0x0312;
    public const uint ControlAltNoRepeat = 0x0002 | 0x0001 | 0x4000;
    public const int Hide = 0;
    public const int ShowWithoutActivating = 8;

    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(nint window, int command);

    /// <summary>Keeps a window out of Alt+Tab and lets the user go on typing elsewhere.</summary>
    public static void MakeUnobtrusive(nint window) =>
        _ = SetWindowLong(window, ExtendedStyle, GetWindowLong(window, ExtendedStyle) | ToolWindow | NoActivate);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}
