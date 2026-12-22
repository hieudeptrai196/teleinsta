using System.Threading.Channels;
using Teleinsta.App;
using Teleinsta.App.Connections;
using Teleinsta.App.Desktop;
using Teleinsta.App.Themes;
using Teleinsta.App.ViewModels;
using Teleinsta.Core;

namespace Teleinsta.Tests.App;

public sealed class PresenceTests : IDisposable
{
    private readonly PushProvider _provider = new();
    private readonly NoFiles _files = new();
    private readonly PreferencesViewModel _preferences = new(new AppSettings(), _ => { });
    private readonly List<NotificationViewModel> _shown = [];
    private readonly MainViewModel _main;

    public PresenceTests()
    {
        var theme = new ThemePackage(new ThemeManifest("a", "a", 1, "Tên App", "", ""), "");
        var appearance = new AppearanceViewModel(() => new ThemeCatalog([theme], []), (_, _) => { }, new AppSettings("a"), _ => { });
        appearance.Start();
        _main = new MainViewModel(_provider, TimeProvider.System, appearance, _files, null, _preferences);
        _main.Announced += _shown.Add;
    }

    public void Dispose() => _main.Dispose();

    private static Message In(string id, string chat = "an", int secondsAgo = 0, string text = "chào") =>
        new(id, chat, "An", false, DateTimeOffset.Now.AddSeconds(-secondsAgo), text);

    private async Task PushAsync(params ChatEvent[] events)
    {
        foreach (var change in events)
        {
            _provider.Events.Writer.TryWrite(change);
        }

        var marker = new Chat("marker" + Guid.NewGuid(), "", _provider.Network, false, DateTimeOffset.Now);
        _provider.Events.Writer.TryWrite(new ChatUpserted(marker));
        for (var i = 0; i < 500 && _main.Chats.All(c => c.Id != marker.Id); i++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task NewMessages_AreAnnouncedOnceAndNeverNameTheNetwork()
    {
        await _main.StartAsync();
        await PushAsync(new MessageUpserted(In("1")), new MessageUpserted(In("1")), new MessageUpserted(In("old", secondsAgo: 600)),
            new MessageUpserted(In("mine") with { IsMine = true }), new MessageUpserted(In("2", "muted")));
        var item = Assert.Single(_shown);
        Assert.Equal(("an", "An Nguyễn", "chào"), (item.ChatId, item.Title, item.Text));
        Assert.DoesNotContain(_provider.Network.Name, item.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MessageBeforeItsChat_IsAnnouncedWithTheChatsName()
    {
        await _main.StartAsync();
        await PushAsync(new MessageUpserted(In("1", "new")), new ChatUpserted(new Chat("new", "Bảo", _provider.Network, false, DateTimeOffset.Now)));
        Assert.Equal("Bảo", Assert.Single(_shown).Title);
    }

    [Fact]
    public async Task OpenChat_IsQuietAndReadOnlyWhileTheUserLooksAtIt()
    {
        await _main.StartAsync();
        _main.OpenChat("an");
        var unread = _main.SelectedChat!.Chat with { UnreadCount = 1 };
        await PushAsync(new MessageUpserted(In("1")), new ChatUpserted(unread));
        Assert.Empty(_shown);
        Assert.Equal(1, _provider.ReadCount);

        _main.IsWindowActive = false;
        await PushAsync(new MessageUpserted(In("2")), new ChatUpserted(unread));
        Assert.Single(_shown);
        Assert.Equal(1, _provider.ReadCount);
        _main.IsWindowActive = true;
        Assert.Equal(2, _provider.ReadCount);
    }

    [Fact]
    public async Task Preferences_HideTheTextOrEverything()
    {
        await _main.StartAsync();
        _preferences.HideNotificationText = true;
        await PushAsync(new MessageUpserted(In("1", text: "bí mật")));
        Assert.DoesNotContain("bí mật", Assert.Single(_shown).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("An Nguyễn", _shown[0].ToString(), StringComparison.Ordinal);
        _preferences.ShowNotifications = false;
        await PushAsync(new MessageUpserted(In("2")));
        Assert.Single(_shown);
    }

    [Fact]
    public void TestNotification_FollowsThePreferences()
    {
        _main.TestNotificationCommand.Execute(null);
        Assert.Equal("Khánh Linh", Assert.Single(_shown).Title);
        _preferences.HideNotificationText = true;
        _main.TestNotificationCommand.Execute(null);
        Assert.DoesNotContain("Khánh Linh", _shown[1].ToString(), StringComparison.Ordinal);
        _preferences.ShowNotifications = false;
        _main.TestNotificationCommand.Execute(null);
        Assert.Equal(2, _shown.Count);
    }

    [Fact]
    public async Task Attachments_PlayStopAndSave()
    {
        await _main.StartAsync();
        _main.OpenChat("an");
        var voice = new AttachmentViewModel(AttachmentKind.Voice, "v", null, "", "", "", "id1");
        _main.OpenAttachmentCommand.Execute(voice);
        Assert.Equal("id1", _main.PlayingId);
        _main.OpenAttachmentCommand.Execute(voice);
        Assert.Null(_main.PlayingId);
        _main.OpenAttachmentCommand.Execute(voice);
        _files.End(false);
        Assert.Null(_main.PlayingId);
        Assert.NotNull(_main.Notice);
        _main.OpenAttachmentCommand.Execute(new AttachmentViewModel(AttachmentKind.Video, "v", null, "", "", "", "id2"));
        _main.SaveAttachmentCommand.Execute(new AttachmentViewModel(AttachmentKind.Image, "ảnh", null, "", "", "", "id3"));
        _main.OpenAttachmentCommand.Execute(new AttachmentViewModel(AttachmentKind.SharedPost, "s", null, "", "", ""));
        Assert.Equal(["play got id1", "play got id1", "open got id2", "save got id3 as ảnh"], _files.Actions);
    }

    [Fact]
    public async Task RejectedText_ReturnsToTheInput()
    {
        await _main.StartAsync();
        _main.OpenChat("an");
        _main.SelectedChat!.Draft = "xin chào";
        _main.SendCommand.Execute(null);
        Assert.Equal("xin chào", _main.SelectedChat.Draft);
        Assert.Equal("không có mạng", _main.Notice);
    }

    [Theory]
    [InlineData("https://www.instagram.com/#_=_", true)]
    [InlineData("https://www.instagram.com/?a=1#", true)]
    [InlineData("https://www.instagram.com/accounts/login/", false)]
    [InlineData("https://www.facebook.com/login.php?next=https://www.instagram.com/", false)]
    [InlineData("https://evil.example/#https://www.instagram.com/", false)]
    public void SignIn_IsDoneOnlyOnTheRightPage(string address, bool done) =>
        Assert.Equal(done, SignInAddress.IsDone(@"^https://www\.instagram\.com/(?:accounts/onetap/)?(?:\?.*)?$", address));

    [Theory]
    [InlineData("ảnh", "C:\\x\\a.jpg", "ảnh.jpg")]
    [InlineData("..\\..\\a:b.pdf", "C:\\x\\a", "_.._a_b.pdf")]
    [InlineData("anh\u202Egpj.exe", "C:\\x\\a", "anhgpj.exe")]
    [InlineData("", "C:\\x\\a.mp4", "tep.mp4")]
    public void SavedFiles_GetSafeNames(string name, string path, string expected) => Assert.Equal(expected, SavedFiles.Name(name, path));

    [Fact]
    public void SecondCopy_AsksTheFirstToShowItself()
    {
        var name = @"Local\TeleinstaTest" + Guid.NewGuid();
        using var first = new RunningApp(name);
        using var shown = new ManualResetEventSlim();
        first.Listen(shown.Set, () => { });
        using var second = new RunningApp(name);
        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
        Assert.True(shown.Wait(TimeSpan.FromSeconds(5)));
    }

    private sealed class PushProvider : IChatProvider
    {
        public ChatNetwork Network { get; } = new("n", "Mạng Một");
        public Channel<ChatEvent> Events { get; } = Channel.CreateUnbounded<ChatEvent>();
        public int ReadCount { get; private set; }

        public Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Chat>>(
            [new Chat("an", "An Nguyễn", Network, false, DateTimeOffset.Now), new Chat("muted", "Ồn", Network, true, DateTimeOffset.Now, IsMuted: true)]);

        public Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Message>>([]);

        public Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken) => throw new SendRejectedException("không có mạng");
        public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken) => Task.FromResult($"got {mediaId}");
        public IAsyncEnumerable<ChatEvent> WatchAsync(CancellationToken cancellationToken) => Events.Reader.ReadAllAsync(cancellationToken);

        public Task MarkReadAsync(string chatId, CancellationToken cancellationToken)
        {
            ReadCount++;
            return Task.CompletedTask;
        }
    }
}
