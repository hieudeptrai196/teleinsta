using System.IO;
using System.Text.Json;

namespace Teleinsta.App;

public sealed record AppSettings(
    string ThemeId = "telegram",
    bool IsDark = false,
    bool ShowNotifications = true,
    bool HideNotificationText = false,
    bool TrayExplained = false,
    string? Network = null,
    string? MyName = null);

public sealed class SettingsStore(string path)
{
    public AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // First run or a damaged file: preferences are safe to reset.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
    }
}
