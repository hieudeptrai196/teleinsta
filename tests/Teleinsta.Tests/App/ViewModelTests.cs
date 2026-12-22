using Teleinsta.App;
using Teleinsta.App.Themes;
using Teleinsta.App.ViewModels;
using Teleinsta.Core;
using Teleinsta.Providers;

namespace Teleinsta.Tests.App;

public class ViewModelTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 22, 15, 0, 0, TimeSpan.Zero);

    private static ThemePackage Theme(string id) => new(new ThemeManifest(id, id, 1, id, "", ""), "");

    private static AppearanceViewModel Appearance(string broken = "") => new(
        () => new ThemeCatalog([Theme("a"), Theme("b")], []),
        (theme, _) =>
        {
            if (theme.Id == broken)
            {
                throw new ThemeLoadException("hỏng");
            }
        },
        new AppSettings("a"),
        _ => { });

    [Fact]
    public void SelectTheme_WhenItCannotLoad_KeepsCurrentAndReportsWhy()
    {
        var appearance = Appearance(broken: "b");
        appearance.Start();
        appearance.SelectCommand.Execute(appearance.Themes[1]);
        Assert.Equal("a", appearance.Current?.Id);
        Assert.Equal(new ThemeProblem("b", "hỏng"), Assert.Single(appearance.Problems));
    }

    [Fact]
    public void Start_WhenSavedThemeIsBroken_UsesAnotherOne()
    {
        var appearance = Appearance(broken: "a");
        Assert.True(appearance.Start());
        Assert.Equal("b", appearance.Current?.Id);
    }

    [Fact]
    public Task SwitchingChatAndTheme_KeepsDraftAndOpenChat() => OneThread.RunAsync(async () =>
    {
        var appearance = Appearance();
        appearance.Start();
        using var main = new MainViewModel(new FakeProvider(TimeProvider.System, TimeSpan.Zero), TimeProvider.System, appearance, new NoFiles());
        await main.StartAsync();
        var (first, second) = (main.Chats[0], main.Chats[1]);
        main.OpenChatCommand.Execute(first);
        first.Draft = "đang gõ dở";
        main.OpenChatCommand.Execute(second);
        appearance.SelectCommand.Execute(appearance.Themes[1]);
        Assert.Equal(second, main.SelectedChat);
        main.OpenChatCommand.Execute(first);
        Assert.Equal("đang gõ dở", main.SelectedChat!.Draft);
    });

    [Fact]
    public Task ReorderingAndFiltering_NeverChangeTheOpenChat() => OneThread.RunAsync(async () =>
    {
        var appearance = Appearance();
        appearance.Start();
        var provider = new FakeProvider(TimeProvider.System, TimeSpan.Zero);
        using var main = new MainViewModel(provider, TimeProvider.System, appearance, new NoFiles());
        await main.StartAsync();
        var open = main.Chats[^1];
        main.OpenChatCommand.Execute(open);
        await provider.SendAsync(new OutgoingMessage("tuan", "chào"), CancellationToken.None);
        main.SearchText = "không có ai";
        main.SearchText = "";
        main.Filter = ChatFilter.Groups;
        main.Filter = ChatFilter.All;
        Assert.Same(open, main.SelectedChat);
        Assert.Same(open, Assert.Single(main.Chats, c => c.IsSelected));
    });

    [Fact]
    public Task SelectTheme_ShowsAllChatsAgain_BecauseTheNewOneMayHaveNoFilter() => OneThread.RunAsync(async () =>
    {
        var appearance = Appearance();
        appearance.Start();
        using var main = new MainViewModel(new FakeProvider(TimeProvider.System, TimeSpan.Zero), TimeProvider.System, appearance, new NoFiles());
        await main.StartAsync();
        main.Filter = ChatFilter.Groups;
        appearance.IsDark = true;
        Assert.Equal(ChatFilter.Groups, main.Filter);
        appearance.SelectCommand.Execute(appearance.Themes[1]);
        Assert.Equal(ChatFilter.All, main.Filter);
    });

    [Theory]
    [InlineData(DeliveryState.Read, true, DeliveryState.Read)]
    [InlineData(DeliveryState.Failed, true, DeliveryState.Failed)]
    [InlineData(DeliveryState.Read, false, DeliveryState.Sent)]
    public void PreviewState_FollowsMyNewestMessage(DeliveryState state, bool isMine, DeliveryState expected)
    {
        var chat = new ChatViewModel(new Chat("c", "An", new ChatNetwork("n", "N"), false, _now), TimeProvider.System);
        var raised = new List<string?>();
        chat.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Equal(DeliveryState.Sent, chat.PreviewState);
        chat.Timeline.Upsert(new Message("a", "c", "An", isMine, _now, "chào") { State = state });
        chat.Refresh();
        Assert.Equal(expected, chat.PreviewState);
        Assert.Contains(nameof(chat.PreviewState), raised);
    }

    [Fact]
    public void PreviewState_BeforeLoadingComesFromTheChat()
    {
        var chat = new Chat("c", "An", new ChatNetwork("n", "N"), false, _now, PreviewIsMine: true, PreviewIsSeen: true);
        Assert.Equal(DeliveryState.Read, new ChatViewModel(chat, TimeProvider.System).PreviewState);
    }

    [Fact]
    public void Create_ShowsOlderSentMessagesAsSeenOnceANewerOneWas()
    {
        Message Mine(string id, int minute, DeliveryState state) => new(id, "c", "Me", true, _now.AddMinutes(minute), id) { State = state };
        var rows = MessageViewModel.Create(
            [Mine("a", 0, DeliveryState.Sent), Mine("b", 1, DeliveryState.Failed), Mine("c", 2, DeliveryState.Read), Mine("d", 3, DeliveryState.Sent)],
            false, "An", _now);
        Assert.Equal([DeliveryState.Read, DeliveryState.Failed, DeliveryState.Read, DeliveryState.Sent], rows.Select(r => r.State));
    }

    [Fact]
    public void MyMessages_DoNotGetTheOtherPersonsPicture()
    {
        var rows = MessageViewModel.Create([new Message("a", "c", "Me", true, _now, "alo")], false, "An", _now, @"C:\an.png");
        Assert.Null(rows[0].SenderAvatarPath);
    }

    [Theory]
    [InlineData(5, "5")]
    [InlineData(6, "5+")]
    public void ShortUnreadBadge_StopsAtFive(int count, string expected) =>
        Assert.Equal(expected, new ChatViewModel(new Chat("c", "An", new ChatNetwork("n", "N"), false, _now, UnreadCount: count), TimeProvider.System).ShortUnreadBadge);

    [Fact]
    public void Refresh_ReplacesOnlyChangedMessages()
    {
        var chat = new ChatViewModel(new Chat("c", "An", new ChatNetwork("n", "N"), false, _now), TimeProvider.System);
        Message At(string id, int minute) => new(id, "c", "An", false, _now.AddMinutes(minute), id);
        chat.Timeline.Upsert([At("a", 0), At("b", 60), At("d", 180)]);
        chat.Refresh();
        var untouched = chat.Messages[0];
        chat.Timeline.Upsert(At("c", 120));
        chat.Timeline.SetState("d", DeliveryState.Read);
        chat.Refresh();
        Assert.Equal(["a", "b", "c", "d"], chat.Messages.Select(m => m.Id));
        Assert.Same(untouched, chat.Messages[0]);
        Assert.Equal(DeliveryState.Read, chat.Messages[3].State);
    }

    [Fact]
    public void Labels_DescribeTimeLikeChatApps()
    {
        Assert.Equal("5 phút", Labels.Relative(_now.AddMinutes(-5), _now));
        Assert.Equal("Hôm qua", Labels.Relative(_now.AddHours(-20), _now));
        Assert.Equal("14:00", Labels.Clock(_now.AddHours(-1), _now));
        Assert.Equal("T2", Labels.Clock(_now.AddDays(-1), _now));
        Assert.Equal("KL", Labels.Initials("Khánh Linh"));
    }

    [Fact]
    public void Labels_InEnglish_UseEnglishWords()
    {
        var english = LabelWords.For("en");
        Assert.Equal("5 min", Labels.Relative(_now.AddMinutes(-5), _now, english));
        Assert.Equal("Yesterday", Labels.Relative(_now.AddHours(-20), _now, english));
        Assert.Equal("Mon", Labels.Clock(_now.AddDays(-1), _now, english));
        Assert.Equal("Today", Labels.Day(_now, _now, english));
        Assert.Equal("Friday, December 18", Labels.Day(_now.AddDays(-4), _now, english));
    }

    [Fact]
    public Task SelectTheme_InAnotherLanguage_RewritesLoadedMessagesAndKeepsDraft() => OneThread.RunAsync(async () =>
    {
        var english = new ThemePackage(new ThemeManifest("b", "b", 1, "b", "", "", "en"), "");
        var appearance = new AppearanceViewModel(() => new ThemeCatalog([Theme("a"), english], []), (_, _) => { }, new AppSettings("a"), _ => { });
        appearance.Start();
        using var main = new MainViewModel(new FakeProvider(TimeProvider.System, TimeSpan.Zero), TimeProvider.System, appearance, new NoFiles());
        await main.StartAsync();
        var chat = main.Chats.Single(c => c.Id == "long");
        main.OpenChatCommand.Execute(chat);
        chat.Timeline.Upsert(new Message("r", "long", "", true, TimeProvider.System.GetLocalNow(), "ok") { ReplyToId = chat.Messages[^1].Id });
        chat.Refresh();
        chat.Draft = "đang gõ dở";
        Assert.Equal(("Bạn", "Hôm nay"), (chat.Messages[^1].ReplySender, chat.Messages[^1].DateLabel));
        appearance.SelectCommand.Execute(english);
        Assert.Equal(("You", "Today"), (chat.Messages[^1].ReplySender, chat.Messages[^1].DateLabel));
        Assert.Equal("đang gõ dở", chat.Draft);
        appearance.SelectCommand.Execute(appearance.Themes[0]);
        Assert.Equal("Bạn", chat.Messages[^1].ReplySender);
    });

    [Fact]
    public void MyName_IsSavedAndGivesInitials()
    {
        var saved = new AppSettings();
        var preferences = new PreferencesViewModel(saved, s => saved = s);
        Assert.Equal("", preferences.MyName);
        preferences.MyName = "Minh Anh";
        Assert.Equal("Minh Anh", saved.MyName);
        Assert.Equal("MA", preferences.MyInitials);
    }
}
