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

    /// <summary>For themes that write a name next to my messages. Kept on this machine only.</summary>
    public string MyName
    {
        get => Settings.MyName ?? "";
        set => Update(s => s with { MyName = value });
    }

    public string MyInitials => Labels.Initials(MyName);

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
