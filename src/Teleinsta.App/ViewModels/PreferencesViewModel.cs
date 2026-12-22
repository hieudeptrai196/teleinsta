namespace Teleinsta.App.ViewModels;

/// <summary>The saved settings. Everything that changes one goes through here, so nothing is overwritten.</summary>
public sealed class PreferencesViewModel(AppSettings settings, Action<AppSettings> save) : ObservableObject
{
    private string _hotKeyText = "";

    public AppSettings Settings { get; private set; } = settings;

    public bool ShowNotifications
    {
        get => Settings.ShowNotifications;
        set => Update(s => s with { ShowNotifications = value });
    }

    public bool HideNotificationText
    {
        get => Settings.HideNotificationText;
        set => Update(s => s with { HideNotificationText = value });
    }

    /// <summary>Set by the app, because another program may already use the keys.</summary>
    public string HotKeyText
    {
        get => _hotKeyText;
        set => Set(ref _hotKeyText, value);
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        Settings = change(Settings);
        save(Settings);
        Raise("");
    }
}
