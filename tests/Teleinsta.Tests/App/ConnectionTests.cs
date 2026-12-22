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
