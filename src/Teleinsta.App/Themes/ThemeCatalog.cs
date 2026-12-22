using System.IO;
using System.Text.Json;
using Teleinsta.App.ViewModels;

namespace Teleinsta.App.Themes;

/// <summary>Finds theme packages on disk. A broken package is reported and skipped.</summary>
public sealed record ThemeCatalog(IReadOnlyList<ThemePackage> Packages, IReadOnlyList<ThemeProblem> Problems)
{
    /// <summary>Raise when a public ViewModel member used by themes is renamed or removed.</summary>
    public const int ContractVersion = 1;

    private static readonly string[] _requiredFiles = ["theme.json", "Layout.xaml", "Colors.xaml", "Strings.xaml"];

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public static ThemeCatalog Scan(params IEnumerable<string> roots)
    {
        var packages = new Dictionary<string, ThemePackage>();
        var problems = new List<ThemeProblem>();
        foreach (var directory in roots.Where(Directory.Exists).SelectMany(Directory.GetDirectories).Order())
        {
            var name = Path.GetFileName(directory);
            try
            {
                var package = Read(directory);
                if (!packages.TryAdd(package.Id, package))
                {
                    problems.Add(new ThemeProblem(name, "Trùng với một giao diện đã có."));
                }
            }
            catch (Exception e) when (e is ThemeLoadException or IOException or UnauthorizedAccessException)
            {
                problems.Add(new ThemeProblem(name, e.Message));
            }
        }

        return new ThemeCatalog([.. packages.Values.OrderBy(p => p.Name)], problems);
    }

    private static ThemePackage Read(string directory)
    {
        if (_requiredFiles.FirstOrDefault(f => !File.Exists(Path.Combine(directory, f))) is { } missing)
        {
            throw new ThemeLoadException($"Thiếu file {missing}.");
        }

        ThemeManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ThemeManifest>(File.ReadAllText(Path.Combine(directory, "theme.json")), _json)
                ?? throw new ThemeLoadException("theme.json trống.");
        }
        catch (JsonException e)
        {
            throw new ThemeLoadException("theme.json không hợp lệ hoặc thiếu mục bắt buộc.", e);
        }

        if (manifest.Id != Path.GetFileName(directory))
        {
            throw new ThemeLoadException("Mục id phải trùng tên thư mục.");
        }

        if (manifest.ContractVersion != ContractVersion)
        {
            throw new ThemeLoadException($"Giao diện dành cho phiên bản {manifest.ContractVersion}, app đang dùng phiên bản {ContractVersion}.");
        }

        if (!LabelWords.IsKnown(manifest.Language))
        {
            throw new ThemeLoadException($"App chưa có ngôn ngữ {manifest.Language}.");
        }

        return new ThemePackage(manifest, directory);
    }
}
