using System.IO;

namespace Teleinsta.App.Themes;

/// <param name="Language">Of the words the app itself writes, such as "Today": vi or en.</param>
public sealed record ThemeManifest(
    string Id,
    string Name,
    int ContractVersion,
    string WindowTitle,
    string Icon,
    string NotificationStyle,
    string Language = "vi");

public sealed record ThemePackage(ThemeManifest Manifest, string Directory)
{
    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
    public string IconPath => Path.Combine(Directory, Manifest.Icon);
}

public sealed record ThemeProblem(string Package, string Reason);

public sealed class ThemeLoadException(string message, Exception? inner = null) : Exception(message, inner);
