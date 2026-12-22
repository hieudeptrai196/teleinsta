using System.Collections;
using System.IO;
using System.Windows;
using Teleinsta.App.Themes;

namespace Teleinsta.Tests.App;

// The emoji library keeps shared lists, so only one test at a time may draw.
[Collection("Drawing")]
public sealed class ThemeTests : IDisposable
{
    private static readonly string _builtIn = Path.Combine(AppContext.BaseDirectory, "themes");
    private readonly string _temp = Directory.CreateTempSubdirectory("teleinsta-").FullName;

    public void Dispose() => Directory.Delete(_temp, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_BuiltInThemes_AllWork(bool dark) => OnUiThread(() =>
    {
        var catalog = ThemeCatalog.Scan(_builtIn);
        Assert.Empty(catalog.Problems);
        Assert.Equal(["lark", "slack", "teams", "telegram", "whatsapp", "zalo"], catalog.Packages.Select(p => p.Id).Order());
        foreach (var package in catalog.Packages)
        {
            ThemeLoader.Load(package, dark);
        }
    });

    [Fact]
    public void Load_BuiltInThemes_LightAndDarkDefineTheSameColors() => OnUiThread(() =>
    {
        foreach (var package in ThemeCatalog.Scan(_builtIn).Packages)
        {
            string[] Keys(bool dark) => [.. ThemeLoader.Load(package, dark).MergedDictionaries[1].Keys.Cast<string>().Order()];
            Assert.Equal(Keys(false), Keys(true));
        }
    });

    [Fact]
    public void Scan_CopiedFolder_AppearsWithoutRebuilding() => OnUiThread(() =>
    {
        var package = Copy("viber");
        var catalog = ThemeCatalog.Scan(_builtIn, _temp);
        Assert.Contains(catalog.Packages, p => p.Id == "viber");
        ThemeLoader.Load(catalog.Packages.Single(p => p.Directory == package), false);
    });

    [Fact]
    public void Scan_BrokenPackages_AreReportedAndSkipped()
    {
        Edit(Copy("old"), "theme.json", "\"contractVersion\": 1", "\"contractVersion\": 99");
        Edit(Copy("renamed"), "theme.json", "\"id\": \"renamed\"", "\"id\": \"other\"");
        Edit(Copy("incomplete"), "theme.json", "\"icon\"", "\"nothing\"");
        File.Delete(Path.Combine(Copy("missing"), "Layout.xaml"));
        Edit(Copy("language"), "theme.json", "\"contractVersion\": 1", "\"contractVersion\": 1, \"language\": \"xx\"");
        Copy("good");
        var catalog = ThemeCatalog.Scan(_temp);
        Assert.Equal(["good"], catalog.Packages.Select(p => p.Id));
        Assert.Equal(["incomplete", "language", "missing", "old", "renamed"], catalog.Problems.Select(p => p.Package));
    }

    [Fact]
    public void Load_InvalidXaml_ThrowsReadableError() => OnUiThread(() =>
    {
        Edit(Copy("bad"), "Layout.xaml", "<DataTemplate", "<NoSuchControl");
        var package = Assert.Single(ThemeCatalog.Scan(_temp).Packages);
        Assert.Contains("Layout.xaml", Assert.Throws<ThemeLoadException>(() => ThemeLoader.Load(package, false)).Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Load_ErrorInsideMessageTemplate_IsFoundBeforeTheThemeIsShown() => OnUiThread(() =>
    {
        Edit(Copy("bad"), "Layout.xaml", "ItemTemplate=\"{StaticResource Attachment}\"", "ItemTemplate=\"{StaticResource Missing}\"");
        var package = Assert.Single(ThemeCatalog.Scan(_temp).Packages);
        Assert.Contains("MessageRow", Assert.Throws<ThemeLoadException>(() => ThemeLoader.Load(package, false)).Message, StringComparison.Ordinal);
    });

    private static void Edit(string directory, string file, string from, string to)
    {
        var path = Path.Combine(directory, file);
        var text = File.ReadAllText(path);
        Assert.Contains(from, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(from, to, StringComparison.Ordinal));
    }

    private string Copy(string id)
    {
        var target = Path.Combine(_temp, id);
        var source = Path.Combine(_builtIn, "telegram");
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        Edit(target, "theme.json", "\"id\": \"telegram\"", $"\"id\": \"{id}\"");
        return target;
    }

    private static void OnUiThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(action));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException(error.Message, error);
        }
    }
}
