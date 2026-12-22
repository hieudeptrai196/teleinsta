using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Teleinsta.Core;

namespace Teleinsta.Providers.Link;

/// <summary>The connector answered that something did not work. The message is a short code without personal data.</summary>
public sealed class LinkException(string message) : IOException(message);

/// <summary>
/// Real chats, through the separate connector program. Nothing is ever sent twice: an unclear result is reported
/// as unclear. If the program dies it is started again, with growing pauses.
/// </summary>
public sealed class LinkProvider(Func<ILinkConnection> connect, string directory, string key, TimeProvider clock) : IChatProvider, IAsyncDisposable
{
    private const string RejectedPrefix = "rejected:";
    private static readonly TimeSpan _maxPause = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _answerTimeout = TimeSpan.FromMinutes(3);

    /// <summary>Large files take a while. A little longer than the connector's own limit.</summary>
    private static readonly TimeSpan _transferTimeout = TimeSpan.FromMinutes(16);

    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement?>> _waiting = [];
    private readonly Channel<ChatEvent> _events = Channel.CreateUnbounded<ChatEvent>();
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Lock _showing = new();
    private readonly HashSet<string> _shown = [];
    private string? _only;
    private ILinkConnection? _connection;
    private Task _running = Task.CompletedTask;
    private long _lastId;

    /// <summary>Raised on a background thread.</summary>
    public event Action<LinkState>? StateChanged;

    /// <summary>The user's own picture changed. Raised on a background thread.</summary>
    public event Action<LinkProfile>? ProfileChanged;

    /// <exception cref="IOException">The connector could not be started.</exception>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var reading = await OpenAsync(cancellationToken);
        _running = KeepRunningAsync(reading);
    }

    public Task<IReadOnlyList<LinkNetwork>> GetNetworksAsync(CancellationToken cancellationToken) =>
        CallAsync<IReadOnlyList<LinkNetwork>>(new LinkRequest("networks"), cancellationToken);

    public Task<LinkStep> StartSignInAsync(string network, CancellationToken cancellationToken) =>
        CallAsync<LinkStep>(new LinkRequest("login") { Network = network }, cancellationToken);

    /// <summary>Asks for what is needed to get encrypted history back, without signing in again.</summary>
    public Task<LinkStep> StartRestoreAsync(string network, CancellationToken cancellationToken) =>
        CallAsync<LinkStep>(new LinkRequest("restore") { Network = network }, cancellationToken);

    /// <summary>Passes on cookies (after a "browser" step) or form answers (after an "input" step). They are not kept here.</summary>
    public Task<LinkStep> ContinueSignInAsync(string network, LinkStep step, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken) =>
        CallAsync<LinkStep>(
            new LinkRequest("submit")
            {
                Network = network,
                Values = step.Type == "input" ? new Dictionary<string, string>(values) { ["_form"] = "1" } : values,
            },
            cancellationToken);

    public Task CancelSignInAsync(string network, CancellationToken cancellationToken) =>
        CallAsync<bool>(new LinkRequest("cancel") { Network = network }, cancellationToken);

    /// <summary>Signs out and deletes the session, messages and pictures stored for the network.</summary>
    public Task SignOutAsync(string network, CancellationToken cancellationToken) =>
        CallAsync<bool>(new LinkRequest("logout") { Network = network }, cancellationToken);

    /// <summary>
    /// Shows the chats of one network only, or of all if null. The others stay signed in and keep storing messages,
    /// but nothing of them comes out of here. Chats shown so far are removed; the new ones come with <see cref="ReloadAsync"/>.
    /// </summary>
    public void SetOnly(string? network)
    {
        lock (_showing)
        {
            _only = network;
            foreach (var chat in _shown.Where(c => !IsShown(Split(c).Network)).ToList())
            {
                _shown.Remove(chat);
                _events.Writer.TryWrite(new ChatRemoved(chat));
            }
        }
    }

    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        foreach (var chat in await GetChatsAsync(cancellationToken))
        {
            Show(chat);
        }
    }

    public async Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken)
    {
        var chats = await CallAsync<List<LinkChat>>(new LinkRequest("chats"), cancellationToken);
        lock (_showing)
        {
            var shown = chats.Where(c => IsShown(c.Network)).Select(c => c.ToCore()).ToList();
            _shown.UnionWith(shown.Select(c => c.Id));
            return shown;
        }
    }

    public async Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken)
    {
        var (network, chat) = Split(chatId);
        var request = new LinkRequest("messages") { Network = network, Chat = chat, Before = beforeId, Limit = limit };
        return [.. (await CallAsync<List<LinkMessage>>(request, cancellationToken)).Select(m => m.ToCore())];
    }

    public async Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var (network, chat) = Split(message.ChatId);
        var request = new LinkRequest("send")
        {
            Network = network,
            Chat = chat,
            Text = message.Text,
            ReplyTo = message.ReplyToId,
            Path = message.AttachmentPath,
        };
        return (await ActAsync<LinkMessage>(request, cancellationToken)).ToCore();
    }

    public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken)
    {
        var (network, chat) = Split(chatId);
        return ActAsync<bool>(new LinkRequest("react") { Network = network, Chat = chat, Message = messageId, Emoji = emoji ?? "" }, cancellationToken);
    }

    public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken) =>
        CallAsync<string>(new LinkRequest("media") { Network = Split(chatId).Network, Uri = mediaId }, cancellationToken, _transferTimeout);

    /// <summary>Clears the unread count on this machine only. The other side is not told.</summary>
    public Task MarkReadAsync(string chatId, CancellationToken cancellationToken)
    {
        var (network, chat) = Split(chatId);
        return CallAsync<bool>(new LinkRequest("read") { Network = network, Chat = chat }, cancellationToken);
    }

    public async IAsyncEnumerable<ChatEvent> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var change in _events.Reader.ReadAllAsync(cancellationToken))
        {
            yield return change;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        if (_connection is { } connection)
        {
            await connection.DisposeAsync();
        }

        await _running;
        _closing.Dispose();
        _writing.Dispose();
    }

    private async Task<T> ActAsync<T>(LinkRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await CallAsync<T>(request, cancellationToken, _transferTimeout);
        }
        catch (LinkException e) when (e.Message.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            throw new SendRejectedException(
                e.Message[RejectedPrefix.Length..] switch
                {
                    "signed_out" => "Chưa gửi: tài khoản cần đăng nhập lại.",
                    "offline" => "Chưa gửi: đang mất kết nối. Hãy thử lại khi có mạng.",
                    "too_large" => "Chưa gửi: tệp quá lớn.",
                    "unsupported" => "Chưa gửi: cuộc trò chuyện này không nhận loại tệp đó.",
                    "unreadable" => "Chưa gửi: không đọc được tệp.",
                    "upload_failed" => "Chưa gửi: không tải tệp lên được.",
                    _ => "Chưa gửi được. Hãy thử lại sau.",
                },
                e);
        }
    }

    private bool IsShown(string network) => _only is null || _only == network;

    private void Show(Chat chat)
    {
        lock (_showing)
        {
            if (IsShown(chat.Network.Id))
            {
                _shown.Add(chat.Id);
                _events.Writer.TryWrite(new ChatUpserted(chat));
            }
        }
    }

    /// <summary>Passes on news about a chat unless its network is not in use.</summary>
    private void Publish(string network, ChatEvent change)
    {
        lock (_showing)
        {
            if (!IsShown(network))
            {
                return;
            }

            if (change is ChatRemoved(var chat))
            {
                _shown.Remove(chat);
            }

            _events.Writer.TryWrite(change);
        }
    }

    private static (string Network, string Chat) Split(string chatId)
    {
        var parts = chatId.Split('/', 2);
        return (parts[0], parts[1]);
    }

    /// <summary>Returns the task that reads until the connector stops.</summary>
    private async Task<Task> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = _connection = connect();
        var reading = ReadAsync(connection.Output);
        try
        {
            await CallAsync<bool>(new LinkRequest("init") { Dir = directory, Key = key }, cancellationToken);
        }
        catch
        {
            await connection.DisposeAsync();
            _connection = null;
            throw;
        }

        return reading;
    }

    private async Task KeepRunningAsync(Task reading)
    {
        var pause = TimeSpan.FromSeconds(1);
        while (true)
        {
            var started = clock.GetTimestamp();
            await reading;
            if (_closing.IsCancellationRequested)
            {
                return;
            }

            if (clock.GetElapsedTime(started) > _maxPause)
            {
                pause = TimeSpan.FromSeconds(1);
            }

            StateChanged?.Invoke(new LinkState("", "STOPPED"));
            try
            {
                await Task.Delay(pause, clock, _closing.Token);
                pause = pause * 2 < _maxPause ? pause * 2 : _maxPause;
                if (_connection is { } old)
                {
                    await old.DisposeAsync();
                }

                reading = await OpenAsync(_closing.Token);
                await ReloadAsync(_closing.Token);
            }
            catch (IOException)
            {
                reading = Task.CompletedTask; // Try again after a longer pause.
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ReadAsync(TextReader output)
    {
        try
        {
            while (await output.ReadLineAsync() is { } line)
            {
                try
                {
                    Handle(JsonSerializer.Deserialize<LinkLine>(line, LinkJson.Options)!);
                }
                catch (JsonException)
                {
                    // Something newer than this app knows about.
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The connector stopped.
        }

        foreach (var id in _waiting.Keys)
        {
            if (_waiting.TryRemove(id, out var waiting))
            {
                waiting.TrySetException(new LinkException("stopped"));
            }
        }
    }

    private void Handle(LinkLine line)
    {
        if (line.Event is null)
        {
            if (_waiting.TryRemove(line.Id, out var waiting))
            {
                if (line.Error is { } error)
                {
                    waiting.TrySetException(new LinkException(error));
                }
                else
                {
                    waiting.TrySetResult(line.Result);
                }
            }

            return;
        }

        if (line.Data is not { } data)
        {
            return;
        }

        switch (line.Event)
        {
            case "chat":
                Show(Read<LinkChat>(data).ToCore());
                break;
            case "message":
                var message = Read<LinkMessage>(data);
                Publish(message.Network, new MessageUpserted(message.ToCore()));
                break;
            case "removed":
                var removed = Read<LinkRemoved>(data);
                var chatId = $"{removed.Network}/{removed.Chat}";
                Publish(removed.Network, string.IsNullOrEmpty(removed.Message) ? new ChatRemoved(chatId) : new MessageRemoved(chatId, removed.Message));
                break;
            case "state":
                StateChanged?.Invoke(Read<LinkState>(data));
                break;
            case "me":
                ProfileChanged?.Invoke(Read<LinkProfile>(data));
                break;
        }
    }

    private static T Read<T>(JsonElement? data) =>
        data is { } value ? value.Deserialize<T>(LinkJson.Options)! : throw new JsonException();

    private async Task<T> CallAsync<T>(LinkRequest request, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        var id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        try
        {
            var line = JsonSerializer.Serialize(request with { Id = id }, LinkJson.Options);
            await _writing.WaitAsync(cancellationToken);
            try
            {
                var input = _connection?.Input ?? throw new LinkException("stopped");
                await input.WriteLineAsync(line.AsMemory(), cancellationToken);
                await input.FlushAsync(cancellationToken);
            }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException)
            {
                throw new LinkException("stopped");
            }
            finally
            {
                _writing.Release();
            }

            return Read<T>(await answer.Task.WaitAsync(timeout ?? _answerTimeout, clock, cancellationToken));
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }
}
