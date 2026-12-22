using Teleinsta.App.Themes;

namespace Teleinsta.App.ViewModels;

/// <summary>Chooses and applies themes. If a theme cannot load, the current one stays.</summary>
public sealed class AppearanceViewModel : ObservableObject
{
    private readonly Func<ThemeCatalog> _scan;
    private readonly Action<ThemePackage, bool> _apply;
    private readonly Action<AppSettings> _save;
    private AppSettings _settings;
    private ThemeCatalog _catalog;
    private ThemePackage? _current;

    public AppearanceViewModel(Func<ThemeCatalog> scan, Action<ThemePackage, bool> apply, AppSettings settings, Action<AppSettings> save)
    {
        _scan = scan;
        _apply = apply;
        _save = save;
        _settings = settings;
        _catalog = scan();
        SelectCommand = new RelayCommand<ThemePackage>(p => Apply(p, IsDark));
        ReloadCommand = new RelayCommand(Reload);
    }

    public RelayCommand<ThemePackage> SelectCommand { get; }
    public RelayCommand ReloadCommand { get; }
    public IReadOnlyList<ThemePackage> Themes => _catalog.Packages;
    public IReadOnlyList<ThemeProblem> Problems => _catalog.Problems;
    public ThemePackage? Current => _current;

    public bool IsDark
    {
        get => _settings.IsDark;
        set
        {
            if (value != IsDark && _current is { } current)
            {
                Apply(current, value);
            }
        }
    }

    /// <summary>Applies the saved theme, or the first one that works.</summary>
    public bool Start()
    {
        foreach (var package in Themes.OrderByDescending(t => t.Id == _settings.ThemeId))
        {
            if (Apply(package, IsDark))
            {
                return true;
            }
        }

        return false;
    }

    private void Reload()
    {
        _catalog = _scan();
        Raise(nameof(Themes));
        Raise(nameof(Problems));
        if (Themes.FirstOrDefault(t => t.Id == _current?.Id) is { } updated)
        {
            Apply(updated, IsDark);
        }
    }

    private bool Apply(ThemePackage package, bool dark)
    {
        try
        {
            _apply(package, dark);
        }
        catch (ThemeLoadException e)
        {
            _catalog = _catalog with
            {
                Problems = [.. Problems.Where(p => p.Package != package.Id), new ThemeProblem(package.Id, e.Message)],
            };
            Raise(nameof(Problems));
            Raise(nameof(IsDark));
            return false;
        }

        _current = package;
        _settings = _settings with { ThemeId = package.Id, IsDark = dark };
        _save(_settings);
        Raise(nameof(Current));
        Raise(nameof(IsDark));
        return true;
    }
}
