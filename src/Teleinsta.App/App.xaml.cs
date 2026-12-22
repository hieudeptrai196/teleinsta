using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Teleinsta.App.Connections;
using Teleinsta.App.Desktop;
using Teleinsta.App.Themes;
using Teleinsta.App.ViewModels;
using Teleinsta.Core;
using Teleinsta.Providers;
using Teleinsta.Providers.Link;

namespace Teleinsta.App;

#pragma warning disable CA1001 // WPF never disposes the Application; OnExit disposes the view model.
public partial class App : Application
#pragma warning restore CA1001
{
    private MainViewModel? _main;
    private LinkProvider? _link;
    private RunningApp? _running;
    private TrayIcon? _tray;
    private WindowPresence? _presence;
    private ToastWindow? _toasts;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Teleinsta");
#if DEBUG
        // Development only: try things without touching the real session.
        data = Array.IndexOf(e.Args, "--data") is var i and >= 0 ? Path.GetFullPath(e.Args[i + 1]) : data;
#endif
        var store = new SettingsStore(Path.Combine(data, "settings.json"));
        var settings = store.Load();
        Action<AppSettings> save = store.Save;
#if DEBUG
        var shot = ScreenshotRequest.Parse(e.Args);
        if (shot is not null)
        {
            settings = new AppSettings(shot.Theme, shot.Dark);
            save = _ => { };
        }
#endif
        var useLink = true;
#if DEBUG
        useLink = shot is null; // Screenshots only ever show invented chats.
#endif
        if (useLink)
        {
            _running = new RunningApp();
            if (!_running.IsFirst)
            {
                Shutdown();
                return;
            }

            _tray = new TrayIcon(() => _presence?.Show(), Quit);
        }

        var window = new MainWindow();
        var preferences = new PreferencesViewModel(settings, save);
        var appearance = new AppearanceViewModel(
            () => ThemeCatalog.Scan(Path.Combine(AppContext.BaseDirectory, "themes"), Path.Combine(data, "themes")),
            (package, dark) => ApplyTheme(window, package, dark),
            settings,
            changed => preferences.Update(s => s with { ThemeId = changed.ThemeId, IsDark = changed.IsDark }));
        if (!appearance.Start())
        {
            MessageBox.Show("Không tìm thấy giao diện nào dùng được. Hãy cài lại ứng dụng.");
            Shutdown(1);
            return;
        }

        // Add another connector here to bring in networks the existing one cannot reach.
        var providers = new Dictionary<string, IChatProvider>();
        var fake = new FakeProvider(TimeProvider.System, TimeSpan.FromMilliseconds(500));
        ConnectionsViewModel? connections = null;
        string? problem = null;
        var hasAccount = false;
        if (useLink)
        {
            await SignInWindow.DeleteLeftoversAsync();
            (_link, problem) = await LinkStarter.StartAsync(data);
            if (_link is { } link)
            {
                var networks = await link.GetNetworksAsync(CancellationToken.None);
                hasAccount = networks.Any(n => n.SignedIn);
                providers["link"] = link;
                connections = new ConnectionsViewModel(
                    link, networks,
                    network => new SignInWindow(link, network) { Owner = window }.ShowUntilClosedAsync(),
                    question => MessageBox.Show(window, question, "Kết nối", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
                    settings.Network,
                    id => preferences.Update(s => s with { Network = id }),
                    network => new SignInWindow(link, network, restore: true) { Owner = window }.ShowUntilClosedAsync());
                connections.Connected += fake.Clear;
            }
        }

#if DEBUG
        if (shot is { Accounts: true } or { Notice: true })
        {
            connections = new ConnectionsViewModel(
                new LinkProvider(() => throw new NotSupportedException(), "", "", TimeProvider.System),
                [new LinkNetwork("messenger", "Messenger", true, History: "skipped"), new LinkNetwork("instagram", "Instagram", true)],
                _ => Task.CompletedTask, _ => false);
        }
#endif
        if (!hasAccount)
        {
            providers["fake"] = fake;
        }

        _main = new MainViewModel(new CompositeProvider(providers), TimeProvider.System, appearance, new WindowsFiles(), connections, preferences) { Notice = problem };
        window.DataContext = _main;
#if DEBUG
        if (shot is not null)
        {
            ScreenshotRequest.Hide(window);
        }
#endif
        if (useLink)
        {
            StayAround(window, _main, preferences);
        }

        window.Show();
        await _main.StartAsync();

        var minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        minute.Tick += (_, _) => _main.RefreshTimes();
        minute.Start();
#if DEBUG
        if (shot is not null)
        {
            await shot.CaptureAsync(window, _main);
            Shutdown();
        }
#endif
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _presence?.AllowExit();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _presence?.Dispose();
        _main?.Dispose();
        if (_link is { } link)
        {
            // The app is over, so waiting here is fine. It lets the connector finish writing before a new copy can start.
            Task.Run(() => link.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(8));
        }

        _running?.Dispose();
        base.OnExit(e);
    }

    private void Quit()
    {
        _presence?.AllowExit();
        Shutdown();
    }

    /// <summary>Tray icon, notifications and the hotkey.</summary>
    private void StayAround(MainWindow window, MainViewModel main, PreferencesViewModel preferences)
    {
        var toasts = _toasts = new ToastWindow();
        var presence = _presence = new WindowPresence(window);
        preferences.HotKeyText = presence.HasHotKey
            ? "Ctrl+Alt+H: ẩn hoặc hiện nhanh mọi cửa sổ. Khi đã ẩn bằng phím này thì không hiện thông báo."
            : "Phím ẩn nhanh Ctrl+Alt+H đang bị ứng dụng khác dùng.";
        window.Activated += (_, _) => main.IsWindowActive = true;
        window.Deactivated += (_, _) => main.IsWindowActive = false;
        presence.QuickHidden += toasts.Clear;
        presence.ClosedToTray += () =>
        {
            if (!preferences.Settings.TrayExplained)
            {
                preferences.Update(s => s with { TrayExplained = true });
                toasts.Add(new NotificationViewModel(
                    "", window.Title, "Vẫn chạy ở khay hệ thống để nhận tin. Muốn tắt hẳn: bấm chuột phải vào biểu tượng ở đó, chọn Thoát.",
                    Labels.Initials(window.Title), 0, null, window.Title));
            }
        };
        toasts.Clicked += item =>
        {
            presence.Show();
            main.OpenChat(item.ChatId);
        };
        main.Announced += item =>
        {
            if (!presence.IsQuickHidden)
            {
                toasts.Add(item);
            }
        };
        _running!.Listen(() => Dispatcher.BeginInvoke(presence.Show), () => Dispatcher.BeginInvoke(Quit));
    }

    private void ApplyTheme(Window window, ThemePackage package, bool dark)
    {
        var theme = ThemeLoader.Load(package, dark);
        var iconFile = Path.Combine(package.Directory, package.Manifest.Icon);
        BitmapFrame icon;
        try
        {
            icon = BitmapFrame.Create(new Uri(iconFile), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            _tray?.Show(iconFile, package.Manifest.WindowTitle);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException)
        {
            throw new ThemeLoadException("Không đọc được icon của giao diện.", e);
        }

        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(theme);
        window.Title = package.Manifest.WindowTitle;
        window.Icon = icon;
    }
}
