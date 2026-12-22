namespace Teleinsta.App.Themes;

public sealed record ThemeManifest(
    string Id,
    string Name,
    int ContractVersion,
    string WindowTitle,
    string Icon,
    string NotificationStyle);

public sealed record ThemePackage(ThemeManifest Manifest, string Directory)
{
    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
}

public sealed record ThemeProblem(string Package, string Reason);

public sealed class ThemeLoadException(string message, Exception? inner = null) : Exception(message, inner);
