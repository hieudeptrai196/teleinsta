using System.IO;
using System.Security.Cryptography;
using Teleinsta.App;
using Teleinsta.App.Connections;
using Teleinsta.App.Themes;
using Teleinsta.App.ViewModels;
using Teleinsta.Core;
using Teleinsta.Providers;
using Teleinsta.Providers.Link;
using Teleinsta.Tests.Providers;

namespace Teleinsta.Tests.App;

public sealed class ConnectionTests : IAsyncDisposable
{
    private static readonly CancellationToken _timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;
    private readonly ScriptedLink _script = new();
    private readonly LinkProvider _link;
    private readonly string _folder = Directory.CreateTempSubdirectory("teleinsta-key-").FullName;

    public ConnectionTests() => _link = new LinkProvider(() => _script, "dir", "key", TimeProvider.System);

    public async ValueTask DisposeAsync()
    {
        await _link.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private static MainViewModel CreateMain(IChatProvider provider, ConnectionsViewModel? connections = null) => new(
        provider, TimeProvider.System,
        new AppearanceViewModel(() => new ThemeCatalog([], []), (_, _) => { }, new AppSettings(), _ => { }),
        new NoFiles(), connections);

    private static async Task UntilAsync(Func<bool> condition)
    {
        while (!condition())
        {
            await Task.Delay(10, _timeout);
        }
    }

    [Fact]
    public void StorageKey_IsStableAndNotStoredInTheClear()
    {
        var path = Path.Combine(_folder, "secrets", "storage.key");
        var key = StorageKey.GetOrCreate(path);
        Assert.Equal(64, key.Length);
        Assert.Equal(key, StorageKey.GetOrCreate(path));
        Assert.DoesNotContain(key, Convert.ToHexStringLower(File.ReadAllBytes(path)), StringComparison.Ordinal);
        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.ThrowsAny<CryptographicException>(() => StorageKey.GetOrCreate(path));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(path)); // Never replaced silently.
    }

    [Fact]
    public Task OpeningSettings_DoesNotShowNetworkNames() => OneThread.RunAsync(async () =>
    {
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        connections.ToggleCommand.Execute(null);
        main.IsSettingsOpen = true;
        Assert.False(connections.IsOpen);
    });

    [Fact]
    public Task ExpiredSession_TellsTheUserOnceWithoutNamingTheNetwork() => OneThread.RunAsync(async () =>
    {
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        await _script.SendAsync("""{"event":"state","data":{"network":"one","state":"BAD_CREDENTIALS"}}""");
        await UntilAsync(() => main.Notice is not null);
        Assert.DoesNotContain("Mạng Một", main.Notice, StringComparison.Ordinal);
        Assert.True(connections.Items[0].CanConnect);
        Assert.Equal("Cần đăng nhập lại", connections.Items[0].StatusText);
        main.Notice = null;
        await _script.SendAsync("""{"event":"state","data":{"network":"one","state":"LOGGED_OUT"}}""");
        await UntilAsync(() => connections.Items[0].State?.State == "LOGGED_OUT");
        Assert.Null(main.Notice);
    });

    private const string BothSignedIn = """[{"id":"one","name":"Mạng Một","signedIn":true,"avatar":"C:\\mot"},{"id":"two","name":"Mạng Hai","signedIn":true,"avatar":"C:\\hai"}]""";
    private const string ChatsOfBoth = """[{"id":"!a","title":"An","network":"one","networkName":"M"},{"id":"!b","title":"Bình","network":"two","networkName":"H"}]""";

    [Fact]
    public Task OnlyOneNetworkIsUsedAtATime() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = BothSignedIn;
        _script.Results["chats"] = ChatsOfBoth;
        _script.Results["messages"] = "[]";
        await _link.StartAsync(_timeout);
        string? remembered = null;
        var connections = new ConnectionsViewModel(
            _link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true, "two", id => remembered = id);
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        Assert.Equal("Bình", Assert.Single(main.Chats).Title);
        Assert.Equal(@"C:\hai", main.MyAvatarPath);
        Assert.Equal((true, false), (connections.Items[0].CanUse, connections.Items[1].CanUse));
        main.OpenChatCommand.Execute(main.Chats[0]);

        connections.UseCommand.Execute(connections.Items[0]);
        await UntilAsync(() => main.Chats is [{ Title: "An" }]);
        Assert.Null(main.SelectedChat); // A reply can not go to the network that is no longer shown.
        Assert.Equal(@"C:\mot", main.MyAvatarPath);
        Assert.Equal("one", remembered);

        await _script.SendAsync("""{"event":"state","data":{"network":"two","state":"LOGGED_OUT"}}""");
        await UntilAsync(() => connections.Items[1].State is not null);
        Assert.Null(main.Notice); // Not in use, so it does not disturb.
    });

    [Fact]
    public Task DisconnectingTheNetworkInUse_GoesToTheOther() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = BothSignedIn;
        _script.Results["chats"] = ChatsOfBoth;
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        Assert.Equal("An", Assert.Single(main.Chats).Title);
        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":false},{"id":"two","name":"Mạng Hai","signedIn":true,"avatar":"C:\\hai"}]""";
        connections.DisconnectCommand.Execute(connections.Items[0]);
        await UntilAsync(() => main.Chats is [{ Title: "Bình" }]);
        Assert.Equal(@"C:\hai", main.MyAvatarPath);
    });

    [Fact]
    public Task WithoutAnyAccount_SignInIsAskedForUntilOneIsConnected() => OneThread.RunAsync(async () =>
    {
        const string NoneSignedIn = """[{"id":"one","name":"Mạng Một","signedIn":false},{"id":"two","name":"Mạng Hai","signedIn":false}]""";
        _script.Results["networks"] = NoneSignedIn;
        _script.Results["chats"] = ChatsOfBoth;
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        var changes = 0;
        connections.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(connections.IsSignedOut) ? 1 : 0;
        Assert.True(connections.IsSignedOut);

        // The sign-in window was closed without signing in.
        connections.ConnectCommand.Execute(connections.Items[1]);
        await UntilAsync(() => connections.ConnectCommand.CanExecute(connections.Items[1]));
        Assert.True(connections.IsSignedOut);

        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":false},{"id":"two","name":"Mạng Hai","signedIn":true}]""";
        connections.ConnectCommand.Execute(connections.Items[1]);
        await UntilAsync(() => main.Chats is [{ Title: "Bình" }]);
        Assert.False(connections.IsSignedOut);
        Assert.True(changes > 0);

        // Leaving the last account asks again, without the settings in the way.
        main.IsSettingsOpen = true;
        _script.Results["networks"] = NoneSignedIn;
        connections.DisconnectCommand.Execute(connections.Items[1]);
        await UntilAsync(() => connections.IsSignedOut);
        await UntilAsync(() => !main.IsSettingsOpen);
    });

    [Fact]
    public Task ANewlyConnectedNetwork_IsUsedAtOnce() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true},{"id":"two","name":"Mạng Hai","signedIn":false}]""";
        _script.Results["chats"] = ChatsOfBoth;
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        _script.Results["networks"] = BothSignedIn;
        connections.ConnectCommand.Execute(connections.Items[1]);
        await UntilAsync(() => main.Chats is [{ Title: "Bình" }]);
        Assert.True(connections.Items[1].IsActive);
    });

    [Fact]
    public Task SkippedHistory_CanBeRestoredLater() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true,"history":"skipped"}]""";
        _script.Results["messages"] = "[]";
        await _link.StartAsync(_timeout);
        LinkNetwork? restored = null;
        var connections = new ConnectionsViewModel(
            _link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true,
            restore: network =>
            {
                restored = network;
                return Task.CompletedTask;
            });
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        Assert.True(connections.Items[0].CanRestore);
        main.OpenChatCommand.Execute(main.Chats[0]);
        await UntilAsync(() => main.Notice is not null); // An empty chat says why it is empty.
        Assert.True(main.CanRestoreFromNotice);
        Assert.DoesNotContain("Mạng Một", main.Notice, StringComparison.Ordinal);

        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true,"history":"restored"}]""";
        main.RestoreFromNoticeCommand.Execute(null);
        await UntilAsync(() => !connections.Items[0].CanRestore);
        Assert.Equal("one", restored?.Id);
        Assert.Null(main.Notice);
        Assert.False(main.IsSettingsOpen);
        await _script.SendAsync("""{"event":"state","data":{"network":"one","state":"CONNECTED","history":"available"}}""");
        await UntilAsync(() => connections.Items[0].CanRestore);
    });

    [Fact]
    public Task RestoringFromTheNotice_SaysSoWhenItFails() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true,"history":"skipped"}]""";
        _script.Results["messages"] = "[]";
        await _link.StartAsync(_timeout);
        var asked = 0;
        var answer = new TaskCompletionSource();
        var connections = new ConnectionsViewModel(
            _link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true,
            restore: _ =>
            {
                asked++;
                return answer.Task;
            });
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        main.OpenChatCommand.Execute(main.Chats[0]);
        await UntilAsync(() => main.CanRestoreFromNotice);
        main.RestoreFromNoticeCommand.Execute(null);
        Assert.False(main.RestoreFromNoticeCommand.CanExecute(null)); // One window at a time.
        Assert.Equal(1, asked);
        answer.SetException(new IOException());
        await UntilAsync(() => main.Notice is not null); // The settings are closed, so the problem would not be seen there.
        Assert.False(main.CanRestoreFromNotice);
    });

    [Fact]
    public Task OtherNotices_DoNotOfferToRestore() => OneThread.RunAsync(async () =>
    {
        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true,"history":"skipped"}]""";
        _script.Results["messages"] = "[]";
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        await main.StartAsync();
        main.OpenChatCommand.Execute(main.Chats[0]);
        await UntilAsync(() => main.CanRestoreFromNotice);
        main.Notice = "Chuyện khác";
        Assert.False(main.CanRestoreFromNotice);
    });

    [Fact]
    public Task HistoryThatArrivesLate_IsShownAndCanBeContinued() => OneThread.RunAsync(async () =>
    {
        _script.Results["messages"] = "[]";
        await _link.StartAsync(_timeout);
        using var main = CreateMain(_link);
        await main.StartAsync();
        main.OpenChatCommand.Execute(main.Chats[0]);
        await UntilAsync(() => main.SelectedChat!.IsLoaded);
        await _script.SendAsync("""{"event":"message","data":{"id":"$1","chat":"!a","network":"one","sender":"A","text":"tin cũ","sentAt":1000}}""");
        await UntilAsync(() => main.SelectedChat!.Messages.Count == 1);
        Assert.True(main.LoadOlderCommand.CanExecute(null));
        main.LoadOlderCommand.Execute(null);
        await UntilAsync(() => !main.LoadOlderCommand.CanExecute(null)); // Nothing older came back.
    });

    [Fact]
    public Task MyPicture_ArrivesLater() => OneThread.RunAsync(async () =>
    {
        await _link.StartAsync(_timeout);
        var connections = new ConnectionsViewModel(_link, await _link.GetNetworksAsync(_timeout), _ => Task.CompletedTask, _ => true);
        using var main = CreateMain(_link, connections);
        Assert.Null(main.MyAvatarPath);
        await _script.SendAsync("""{"event":"me","data":{"network":"one","avatar":"C:\\mot"}}""");
        await UntilAsync(() => main.MyAvatarPath == @"C:\mot");
    });

    [Fact]
    public async Task Disconnect_AsksFirst()
    {
        await _link.StartAsync(_timeout);
        var networks = await _link.GetNetworksAsync(_timeout);
        var refused = new ConnectionsViewModel(_link, networks, _ => Task.CompletedTask, _ => false);
        refused.DisconnectCommand.Execute(refused.Items[0]);
        Assert.DoesNotContain(_script.Received, r => r.Contains("logout", StringComparison.Ordinal));

        _script.Results["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":false}]""";
        var agreed = new ConnectionsViewModel(_link, networks, _ => Task.CompletedTask, _ => true);
        agreed.DisconnectCommand.Execute(agreed.Items[0]);
        await UntilAsync(() => !agreed.Items[0].IsSignedIn);
        Assert.Contains(_script.Received, r => r.Contains("logout", StringComparison.Ordinal));
    }

    [Fact]
    public Task SendingToARealChat_FailsAndSaysWhy() => OneThread.RunAsync(async () =>
    {
        await _link.StartAsync(_timeout);
        _script.Results["messages"] = "[]";
        _script.Errors["send"] = "rejected:signed_out";
        using var main = CreateMain(_link);
        await main.StartAsync();
        main.OpenChatCommand.Execute(main.Chats[0]);
        await UntilAsync(() => main.SelectedChat!.IsLoaded);
        main.SelectedChat!.Draft = "xin chào";
        main.SendCommand.Execute(null);
        await UntilAsync(() => main.Notice is not null);
        Assert.Equal(DeliveryState.Failed, Assert.Single(main.SelectedChat.Messages).State);
    });

    [Fact]
    public Task FakeChats_DisappearOnceARealAccountIsConnected() => OneThread.RunAsync(async () =>
    {
        var fake = new FakeProvider(TimeProvider.System, TimeSpan.Zero);
        using var main = CreateMain(fake);
        await main.StartAsync();
        main.OpenChatCommand.Execute(main.Chats[0]);
        fake.Clear();
        await UntilAsync(() => main.Chats.Count == 0);
        Assert.Null(main.SelectedChat);
    });
}
