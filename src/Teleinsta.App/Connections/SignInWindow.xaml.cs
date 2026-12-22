using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Teleinsta.Providers.Link;

namespace Teleinsta.App.Connections;

/// <summary>
/// The user signs in on the real site. This window never reads or fills in the page: it only waits for the address
/// that means "signed in" and then takes the session cookies the connector asked for.
/// </summary>
#pragma warning disable CA1001 // Windows are not disposed; ShowUntilClosedAsync cleans up.
public partial class SignInWindow : Window
#pragma warning restore CA1001
{
    private readonly LinkProvider _link;
    private readonly LinkNetwork _network;
    private readonly string _browserData;
    private readonly CancellationTokenSource _closing = new();
    private readonly List<Window> _popups = [];
    private CoreWebView2Environment? _environment;
    private bool _done;

    public SignInWindow(LinkProvider link, LinkNetwork network)
    {
        _link = link;
        _network = network;
        _browserData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Teleinsta", "signin", Guid.NewGuid().ToString("N"));
        InitializeComponent();
        Address.Text = network.Name;
        Loaded += async (_, _) => await RunAsync();
    }

    /// <summary>Shows the window and returns once it is closed and its browser data is gone.</summary>
    public async Task ShowUntilClosedAsync()
    {
        ShowDialog();
        await _closing.CancelAsync();
        ClosePopups();
        if (!_done)
        {
            try
            {
                await _link.CancelSignInAsync(_network.Id, CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                // The connector restarted, which cancels the sign-in too.
            }
        }

        await DeleteBrowserDataAsync();
        _closing.Dispose();
    }

    private async Task RunAsync()
    {
        try
        {
            Say("Đang mở trang đăng nhập…");
            var step = await _link.StartSignInAsync(_network.Id, _closing.Token);
            while (step.Type != "done")
            {
                var values = step.Type == "browser" ? await BrowseAsync(step) : await AskAsync(step);
                ClosePopups();
                Browser.Visibility = Visibility.Collapsed;
                Say("Đang kết nối, có thể mất một phút…");
                step = await _link.ContinueSignInAsync(_network.Id, step, values, _closing.Token);
            }

            _done = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            // The user closed the window.
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Say("Máy này thiếu WebView2 của Microsoft nên không mở được trang đăng nhập. Hãy cài WebView2 rồi thử lại.");
        }
        catch (Exception e) when (e is IOException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            if (_closing.IsCancellationRequested)
            {
                return;
            }

            Browser.Visibility = Visibility.Collapsed;
            Say($"Chưa kết nối được. Nếu trang yêu cầu xác minh, hãy làm xong trong trình duyệt hoặc điện thoại rồi thử lại.\n\nMã lỗi: {(e is LinkException ? e.Message : e.GetType().Name)}");
            AddButton("Thử lại", () => _ = RunAsync());
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> BrowseAsync(LinkStep step)
    {
        await PrepareBrowserAsync();
        Message.Visibility = Visibility.Collapsed;
        Browser.Visibility = Visibility.Visible;
        Browser.CoreWebView2.Navigate(step.Url);

        var cookies = step.Cookies!;
        while (true)
        {
            await Task.Delay(700, _closing.Token);
            if (!SignInAddress.IsDone(step.DoneUrl!, Browser.CoreWebView2.Source))
            {
                continue;
            }

            var values = new Dictionary<string, string>();
            foreach (var domain in cookies.Select(c => c.Domain.TrimStart('.')).Distinct())
            {
                foreach (var cookie in await Browser.CoreWebView2.CookieManager.GetCookiesAsync($"https://www.{domain}/"))
                {
                    if (cookie.Value.Length > 0 && cookies.Any(c => c.Name == cookie.Name))
                    {
                        values[cookie.Name] = cookie.Value;
                    }
                }
            }

            if (cookies.Where(c => c.Required).All(c => values.ContainsKey(c.Name)))
            {
                return values;
            }
        }
    }

    private async Task PrepareBrowserAsync()
    {
        if (_environment is not null)
        {
            return;
        }

        _environment = await CoreWebView2Environment.CreateAsync(null, _browserData);
        var web = await StartAsync(Browser, _environment);
        web.SourceChanged += (_, _) => Address.Text = Site(web.Source);
    }

    private async Task<CoreWebView2> StartAsync(WebView2 browser, CoreWebView2Environment environment)
    {
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await browser.EnsureCoreWebView2Async(environment, options);
        var web = browser.CoreWebView2;
        web.Settings.AreDevToolsEnabled = false;
        web.Settings.IsStatusBarEnabled = false;
        web.Settings.IsPasswordAutosaveEnabled = false;
        web.Settings.IsGeneralAutofillEnabled = false;
        web.Settings.AreHostObjectsAllowed = false;
        web.Settings.IsWebMessageEnabled = false;
        web.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank";
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.NewWindowRequested += async (_, e) => await OpenPopupAsync(e, environment);
        return web;
    }

    /// <summary>
    /// Signing in through another site can happen in a second window that reports back to the first,
    /// so it has to be a real one. It gets the same protection.
    /// </summary>
    private async Task OpenPopupAsync(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Environment environment)
    {
        e.Handled = true;
        using var deferral = e.GetDeferral();
        var browser = new WebView2();
        var popup = new Window
        {
            Title = Title,
            Content = browser,
            Owner = this,
            Width = 620,
            Height = 720,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        popup.Closed += (_, _) =>
        {
            _popups.Remove(popup);
            browser.Dispose();
        };
        _popups.Add(popup);
        popup.Show();
        try
        {
            var web = await StartAsync(browser, environment);
            web.SourceChanged += (_, _) => popup.Title = Site(web.Source);
            web.WindowCloseRequested += (_, _) => popup.Close();
            e.NewWindow = web;
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or InvalidOperationException or ObjectDisposedException)
        {
            // Closed before it was ready.
            popup.Close();
        }
    }

    private void ClosePopups()
    {
        foreach (var popup in _popups.ToList())
        {
            popup.Close();
        }
    }

    private string Site(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? $"{uri.Scheme}://{uri.Host}" : _network.Name;

    private async Task<IReadOnlyDictionary<string, string>> AskAsync(LinkStep step)
    {
        var field = step.Fields![0];
        Say(SignInTexts.Question(field.Id));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = _closing.Token.Register(() => answer.TrySetCanceled());
        if (field.Options is { Count: > 0 } choices)
        {
            foreach (var choice in choices)
            {
                AddButton(SignInTexts.Choice(choice), () => answer.TrySetResult(choice));
            }
        }
        else
        {
            var input = new PasswordBox { FontSize = 18, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 10) };
            Answers.Children.Add(input);
            input.Focus();
            AddButton("Tiếp tục", () =>
            {
                if (input.Password.Length > 0)
                {
                    answer.TrySetResult(input.Password.Trim());
                }
            }, isDefault: true);
            if (field.Optional)
            {
                AddButton("Bỏ qua", () => answer.TrySetResult(""));
            }
        }

        return new Dictionary<string, string> { [field.Id] = await answer.Task };
    }

    private void Say(string text)
    {
        Message.Visibility = Visibility.Visible;
        MessageText.Text = text;
        Answers.Children.Clear();
    }

    private void AddButton(string text, Action action, bool isDefault = false)
    {
        var button = new Button { Content = text, IsDefault = isDefault, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8) };
        button.Click += (_, _) => action();
        Answers.Children.Add(button);
    }

    private async Task DeleteBrowserDataAsync()
    {
        if (_environment is { } environment)
        {
            var exited = new TaskCompletionSource();
            environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
            Browser.Dispose();
            await Task.WhenAny(exited.Task, Task.Delay(5000));
        }

        var root = Path.GetDirectoryName(_browserData)!;
        for (var attempt = 0; attempt < 10 && Directory.Exists(root); attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true); // Also anything a crash left behind.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(300);
            }
        }
    }
}
