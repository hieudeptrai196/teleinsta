using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Xaml;

namespace Teleinsta.App.Themes;

/// <summary>Turns a package into resources. XAML can run code, so only packages the user trusts belong on disk.</summary>
public static class ThemeLoader
{
    /// <summary>Resources the app itself uses, so every package must define them.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys =
        ["ShellTemplate", "ToastTemplate", "CaptionHeight", "AccentBrush", "PanelBrush", "TextBrush", "MutedTextBrush", "DividerBrush", "HoverBrush"];

    public static ResourceDictionary Load(ThemePackage package, bool dark)
    {
        var colors = Parse(package, "Colors.xaml");
        var variant = dark ? "Dark" : "Light";
        var theme = new ResourceDictionary();
        theme.MergedDictionaries.Add(Parse(package, "Strings.xaml"));
        theme.MergedDictionaries.Add(colors[variant] as ResourceDictionary
            ?? throw new ThemeLoadException($"Colors.xaml thiếu bộ màu {variant}."));
        theme.MergedDictionaries.Add(Parse(package, "Layout.xaml"));

        if (RequiredKeys.FirstOrDefault(k => !theme.Contains(k)) is { } missing)
        {
            throw new ThemeLoadException($"Giao diện thiếu tài nguyên {missing}.");
        }

        CheckTemplates(theme);
        return theme;
    }

    /// <summary>Templates are parsed lazily; building them here turns a later crash into a load error.</summary>
    private static void CheckTemplates(ResourceDictionary theme)
    {
        var layout = theme.MergedDictionaries[2];
        foreach (var key in layout.Keys)
        {
            try
            {
                (layout[key] as DataTemplate)?.LoadContent();
            }
            catch (System.Windows.Markup.XamlParseException e)
            {
                throw new ThemeLoadException($"Layout.xaml bị lỗi ở {key}: {e.Message}", e);
            }
        }
    }

    private static ResourceDictionary Parse(ThemePackage package, string file)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(package.Directory, file));
            var context = new ParserContext { BaseUri = new Uri(package.Directory + Path.DirectorySeparatorChar) };
            return System.Windows.Markup.XamlReader.Load(stream, context) as ResourceDictionary
                ?? throw new ThemeLoadException($"{file} phải là ResourceDictionary.");
        }
        catch (Exception e) when (e is System.Windows.Markup.XamlParseException or XamlException or IOException or System.Xml.XmlException)
        {
            throw new ThemeLoadException($"{file} bị lỗi: {e.Message}", e);
        }
    }
}
