using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using Microsoft.Win32;
using Teleinsta.App.ViewModels;

namespace Teleinsta.App.Desktop;

/// <summary>Opens, saves and plays received files. Only pictures and videos open directly: anything else could be a program.</summary>
internal sealed class WindowsFiles : IFileActions
{
    private static readonly HashSet<string> _viewable =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".mp4", ".webm", ".mov" };

    private readonly MediaPlayer _player = new();
    private Action<bool>? _ended;

    public WindowsFiles()
    {
        _player.MediaEnded += (_, _) => End(true);
        _player.MediaFailed += (_, _) => End(false);
    }

    public string? Pick()
    {
        var dialog = new OpenFileDialog();
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void Open(string path, string name)
    {
        if (_viewable.Contains(Path.GetExtension(path)))
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        else
        {
            Save(path, name);
        }
    }

    public void Save(string path, string name)
    {
        var dialog = new SaveFileDialog { FileName = SavedFiles.Name(name, path), Filter = "Mọi loại tệp|*.*", OverwritePrompt = true };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.Copy(path, dialog.FileName, overwrite: true);
        try
        {
            // The same mark browsers leave, so Windows warns before running something that came from someone else.
            File.WriteAllText(dialog.FileName + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // Not every disk can keep the mark.
        }
    }

    public void Play(string path, Action<bool> ended)
    {
        StopPlaying();
        _ended = ended;
        _player.Open(new Uri(path));
        _player.Play();
    }

    public void StopPlaying()
    {
        _ended = null;
        _player.Close();
    }

    private void End(bool played)
    {
        var ended = _ended;
        StopPlaying();
        ended?.Invoke(played);
    }
}
