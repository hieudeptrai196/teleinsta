using System.IO;
using Forms = System.Windows.Forms;

namespace Teleinsta.App.Desktop;

/// <summary>The icon near the clock. It looks like the current theme and carries no other name.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private readonly Forms.ContextMenuStrip _menu = new();

    public TrayIcon(Action open, Action exit)
    {
        _menu.Items.Add("Mở", null, (_, _) => open());
        _menu.Items.Add("Thoát", null, (_, _) => exit());
        _icon.ContextMenuStrip = _menu;
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                open();
            }
        };
    }

    /// <exception cref="IOException">The icon cannot be read.</exception>
    public void Show(string iconFile, string title)
    {
        var previous = _icon.Icon;
        try
        {
            _icon.Icon = new System.Drawing.Icon(iconFile, Forms.SystemInformation.SmallIconSize);
        }
        catch (ArgumentException e)
        {
            throw new IOException("Not an icon file.", e);
        }

        _icon.Text = title.Length > 60 ? title[..60] : title;
        _icon.Visible = true;
        previous?.Dispose();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _menu.Dispose();
    }
}
