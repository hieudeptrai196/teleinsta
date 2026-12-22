using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Teleinsta.App;
using Teleinsta.App.Controls;
using Teleinsta.App.Themes;
using Teleinsta.App.ViewModels;
using Teleinsta.Core;
using Teleinsta.Providers;
using Teleinsta.Providers.Link;

namespace Teleinsta.Tests.App;

/// <summary>Themes with their own chat list, shown in a real window off screen.</summary>
// The emoji library keeps shared lists, so only one test at a time may draw.
[Collection("Drawing")]
public class ShellTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 22, 15, 0, 0, TimeSpan.Zero);

    private static Chat Make(int i, bool isGroup, int minute, bool isPinned = false) =>
        new($"c{i}", $"Chat {i}", new ChatNetwork("n", "N"), isGroup, _now.AddMinutes(minute), IsPinned: isPinned);

    [Theory]
    [InlineData("lark", "c0 c1 c2 c3", "c0 c3 c1 c2", "c2 c0 c3 c1")]
    [InlineData("slack", "c1 c3 c0 c2", "c3 c1 c0 c2", "c3 c1 c2 c0")]
    [InlineData("teams", "c0 c1 c2 c3", "c0 c3 c1 c2", "c2 c0 c3 c1")]
    [InlineData("whatsapp", "c0 c1 c2 c3", "c0 c3 c1 c2", "c2 c0 c3 c1")]
    public Task Sections_WhenChatsMove_KeepNewestFirst(string theme, string atStart, string afterNews, string afterPin) => RunAsync(async () =>
    {
        var provider = new Provider([Make(0, false, -1, true), Make(1, true, -2), Make(2, false, -3), Make(3, true, -4)]);
        using var main = await StartAsync(provider);
        var window = Show(theme, main);
        var list = Find<ListBox>(window).First();
        string Order() => string.Join(' ', list.Items.Cast<ChatViewModel>().Select(c => c.Id));
        Assert.Equal(atStart, Order());
        provider.Publish(new ChatUpserted(Make(3, true, 5)));
        await SettleAsync(window, () => Order() == afterNews);
        Assert.Equal(afterNews, Order());
        provider.Publish(new ChatUpserted(Make(2, false, 6, true)));
        await SettleAsync(window, () => Order() == afterPin);
        Assert.Equal(afterPin, Order());
        window.Close();
    });

    [Theory]
    [InlineData("lark")]
    [InlineData("slack")]
    [InlineData("teams")]
    [InlineData("whatsapp")]
    public Task Sections_WithManyChats_OnlyBuildVisibleRows(string theme) => RunAsync(async () =>
    {
        using var main = await StartAsync(new Provider([.. Enumerable.Range(0, 600).Select(i => Make(i, i % 3 == 0, -i))]));
        var window = Show(theme, main);
        await SettleAsync(window);
        Assert.InRange(Find<ListBoxItem>(window).Count(), 5, 120);
        window.Close();
    });

    [Theory]
    [InlineData("lark")]
    [InlineData("slack")]
    [InlineData("teams")]
    [InlineData("whatsapp")]
    public Task ClickOnRow_OpensThatChat(string theme) => RunAsync(async () =>
    {
        using var main = await StartAsync(new Provider([Make(0, false, -1), Make(1, true, -2)]));
        var window = Show(theme, main);
        var row = Find<ListBoxItem>(window).Single(r => ((ChatViewModel)r.DataContext).Id == "c1");
        var button = Find<Button>(row).First();
        button.Command.Execute(button.CommandParameter);
        Assert.Equal("c1", main.SelectedChat?.Id);
        window.Close();
    });

    [Theory]
    [InlineData("lark")]
    [InlineData("slack")]
    [InlineData("teams")]
    [InlineData("telegram")]
    [InlineData("whatsapp")]
    [InlineData("zalo")]
    public Task NewMessages_AreScrolledTo_UnlessReadingOlderOnes(string theme) => RunAsync(async () =>
    {
        // Its chat has pictures and long texts, so the list has to correct its guesses about heights.
        using var main = await StartAsync(new FakeProvider(TimeProvider.System, TimeSpan.Zero));
        var window = Show(theme, main);
        main.OpenChatCommand.Execute(main.Chats.Single(c => c.Id == "linh"));
        await SettleAsync(window, () => main.SelectedChat!.IsLoaded);
        var viewer = Find<ScrollViewer>(window).Single(v => ChatScroll.GetLoadOlderCommand(v) is not null);
        bool IsAtEnd() => viewer.VerticalOffset >= viewer.ScrollableHeight - 4;
        async Task SendAsync(string text)
        {
            var before = main.SelectedChat!.Messages.Count;
            main.SelectedChat.Draft = text;
            main.SendCommand.Execute(null);
            await SettleAsync(window, () => main.SelectedChat.Messages.Count == before + 2); // Mine and the answer.
        }

        Assert.True(IsAtEnd());
        for (var i = 0; i < 3; i++)
        {
            await SendAsync($"tin {i}");
            Assert.True(IsAtEnd(), $"after {i}: {viewer.VerticalOffset} of {viewer.ScrollableHeight}");
        }

        viewer.ScrollToVerticalOffset(viewer.VerticalOffset - 500);
        await SettleAsync(window);
        await SendAsync("tin cuối");
        Assert.False(IsAtEnd());
        window.Close();
    });

    [Fact]
    public Task SlackTools_ActOnTheirOwnMessage() => RunAsync(async () =>
    {
        var provider = new Provider([Make(0, false, -1)])
        {
            Messages = [new Message("a", "c0", "An", false, _now, "một"), new Message("b", "c0", "An", false, _now.AddMinutes(1), "hai")],
        };
        using var main = await StartAsync(provider);
        var window = Show("slack", main);
        main.OpenChatCommand.Execute(main.Chats[0]);
        await SettleAsync(window);
        var tools = Find<Border>(window).Where(b => b.Name == "Tools").ToList();
        Assert.Equal(2, tools.Count);
        tools[0].Visibility = Visibility.Visible;
        await SettleAsync(window);
        var buttons = Find<Button>(tools[0]).ToList();
        buttons[0].Command.Execute(buttons[0].CommandParameter);
        Assert.Equal(("a", "👍"), provider.Reacted);
        buttons[^1].Command.Execute(buttons[^1].CommandParameter);
        Assert.Equal("a", main.SelectedChat!.ReplyTarget?.Id);
        window.Close();
    });

    [Fact]
    public Task Settings_NameNetworksOnlyWhenAsked_AndWorkWithTheKeyboard() => RunAsync(async () =>
    {
        await using var link = new LinkProvider(() => throw new NotSupportedException(), "", "", TimeProvider.System);
        var connections = new ConnectionsViewModel(
            link, [new LinkNetwork("one", "Mạng Một", true, History: "skipped"), new LinkNetwork("two", "Mạng Hai", false)], _ => Task.CompletedTask, _ => false);
        using var main = await StartAsync(new Provider([]), connections);
        var window = Show("zalo", main, new SettingsPanel { DataContext = main });
        await SettleAsync(window);
        string[] Texts() => [.. Find<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text)];
        string[] Stops() => [.. Find<Control>(window).Where(c => c is { IsVisible: true, Focusable: true, IsTabStop: true }).Select(c => c.GetType().Name)];
        Assert.DoesNotContain(Texts(), t => t.Contains("Mạng", StringComparison.Ordinal));
        Assert.Equal(["Button", "CheckBox", "Button", "TextBox", "CheckBox", "CheckBox", "Button", "Button", "Button"], Stops());
        // The author link must not show where it leads.
        var author = Find<Button>(window).Single(b => b.Content is "Tác giả");
        Assert.Null(author.ToolTip);
        Assert.DoesNotContain(Texts(), t => t.Contains("://", StringComparison.Ordinal));

        connections.ToggleCommand.Execute(null);
        await SettleAsync(window);
        Assert.Contains("Mạng Một", Texts());
        Assert.Contains("Mạng Hai", Texts());
        Assert.Equal(9 + 3, Stops().Length); // Restore and disconnect for the first, connect for the second.
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MainWindow_ShowsEitherSignInOrChats(bool signedIn) => RunAsync(async () =>
    {
        await using var link = new LinkProvider(() => throw new NotSupportedException(), "", "", TimeProvider.System);
        var connections = new ConnectionsViewModel(
            link, [new LinkNetwork("one", "Mạng Một", signedIn), new LinkNetwork("two", "Mạng Hai", false)], _ => Task.CompletedTask, _ => false);
        using var main = await StartAsync(new Provider([Make(0, false, -1)]), connections);
        var package = ThemeCatalog.Scan(Path.Combine(AppContext.BaseDirectory, "themes")).Packages.Single(p => p.Id == "zalo");
        var window = new MainWindow
        {
            Resources = { MergedDictionaries = { ThemeLoader.Load(package, false) } },
            DataContext = main,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        await SettleAsync(window);
        var signIn = Find<Button>(window).Where(b => b.IsVisible && b.Command == connections.ConnectCommand).ToList();
        Assert.Equal(signedIn ? 0 : 2, signIn.Count);
        Assert.Equal(signedIn, Find<ListBoxItem>(window).Any(i => i.IsVisible));
        if (!signedIn)
        {
            Assert.Same(connections.Items[1], signIn[1].CommandParameter);
            Assert.Contains(Find<Button>(window), b => b.IsVisible && b.Command == SystemCommands.CloseWindowCommand);
        }

        window.Close();
    });

    [Fact]
    public Task NetworkLogos_ExistForKnownNetworks_AndOthersFallBackToALetter() => RunAsync(() =>
    {
        object? Logo(string id) => new NetworkLogoConverter().Convert(id, typeof(ImageSource), null, System.Globalization.CultureInfo.InvariantCulture);
        Assert.IsAssignableFrom<ImageSource>(Logo("messenger"));
        Assert.IsAssignableFrom<ImageSource>(Logo("instagram"));
        Assert.Null(Logo("one"));
        return Task.CompletedTask;
    });

    /// <summary>Windows need a thread with a dispatcher.</summary>
    private static Task RunAsync(Func<Task> test)
    {
        var result = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            _ = dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await test();
                    result.SetResult();
                }
                catch (Exception e)
                {
                    result.SetException(e);
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static async Task<MainViewModel> StartAsync(IChatProvider provider, ConnectionsViewModel? connections = null)
    {
        var appearance = new AppearanceViewModel(() => new ThemeCatalog([], []), (_, _) => { }, new AppSettings(), _ => { });
        var main = new MainViewModel(provider, TimeProvider.System, appearance, new NoFiles(), connections);
        await main.StartAsync();
        return main;
    }

    private static Window Show(string theme, MainViewModel main, object? content = null)
    {
        var package = ThemeCatalog.Scan(Path.Combine(AppContext.BaseDirectory, "themes")).Packages.Single(p => p.Id == theme);
        var window = new Window
        {
            Resources = ThemeLoader.Load(package, false),
            DataContext = main,
            Content = content ?? new ContentControl { Content = main },
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1100,
            Height = 720,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        if (content is null)
        {
            ((ContentControl)window.Content).SetResourceReference(ContentControl.ContentTemplateProperty, "ShellTemplate");
        }

        window.Show();
        window.UpdateLayout();
        return window;
    }

    /// <summary>Lets the view model and the list catch up. Published events arrive from another thread, so give those a condition to wait for.</summary>
    private static async Task SettleAsync(Window window, Func<bool>? arrived = null)
    {
        for (var i = 0; i < 250 && arrived?.Invoke() == false; i++)
        {
            await Task.Delay(20);
        }

        for (var i = 0; i < 3; i++)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
        }
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }

    private sealed class Provider(IReadOnlyList<Chat> chats) : IChatProvider
    {
        private readonly Channel<ChatEvent> _events = Channel.CreateUnbounded<ChatEvent>();

        public IReadOnlyList<Message> Messages { get; init; } = [];
        public (string Message, string? Emoji) Reacted { get; private set; }

        public void Publish(ChatEvent change) => _events.Writer.TryWrite(change);

        public Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken) => Task.FromResult(chats);

        public Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(beforeId is null ? Messages : []);

        public Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken)
        {
            Reacted = (messageId, emoji);
            return Task.CompletedTask;
        }

        public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkReadAsync(string chatId, CancellationToken cancellationToken) => Task.CompletedTask;

        public async IAsyncEnumerable<ChatEvent> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var change in _events.Reader.ReadAllAsync(cancellationToken))
            {
                yield return change;
            }
        }
    }
}
