using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Teleinsta.Core;

namespace Teleinsta.Providers;

/// <summary>
/// Shows several connectors as one. Chat ids become "connector/id" so two connectors can never be mixed up;
/// a message always goes back to the connector its chat came from.
/// </summary>
public sealed class CompositeProvider(IReadOnlyDictionary<string, IChatProvider> providers) : IChatProvider
{
    public async Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken)
    {
        var lists = await Task.WhenAll(providers.Select(async p =>
            (await p.Value.GetChatsAsync(cancellationToken)).Select(c => Outer(p.Key, c))));
        return [.. lists.SelectMany(c => c)];
    }

    public async Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken)
    {
        var (key, provider, id) = Resolve(chatId);
        return [.. (await provider.GetMessagesAsync(id, beforeId, limit, cancellationToken)).Select(m => Outer(key, m))];
    }

    public async Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var (key, provider, id) = Resolve(message.ChatId);
        return Outer(key, await provider.SendAsync(message with { ChatId = id }, cancellationToken));
    }

    public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken)
    {
        var (_, provider, id) = Resolve(chatId);
        return provider.SetReactionAsync(id, messageId, emoji, cancellationToken);
    }

    public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken)
    {
        var (_, provider, id) = Resolve(chatId);
        return provider.GetMediaAsync(id, mediaId, cancellationToken);
    }

    public Task MarkReadAsync(string chatId, CancellationToken cancellationToken)
    {
        var (_, provider, id) = Resolve(chatId);
        return provider.MarkReadAsync(id, cancellationToken);
    }

    public async IAsyncEnumerable<ChatEvent> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var merged = Channel.CreateUnbounded<ChatEvent>();
        var pumps = Task.WhenAll(providers.Select(p => PumpAsync(p.Key, p.Value)));
        _ = pumps.ContinueWith(t => merged.Writer.TryComplete(t.Exception?.InnerException), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        await foreach (var change in merged.Reader.ReadAllAsync(cancellationToken))
        {
            yield return change;
        }

        async Task PumpAsync(string key, IChatProvider provider)
        {
            await foreach (var change in provider.WatchAsync(cancellationToken))
            {
                merged.Writer.TryWrite(change switch
                {
                    MessageUpserted(var message) => new MessageUpserted(Outer(key, message)),
                    ChatUpserted(var chat) => new ChatUpserted(Outer(key, chat)),
                    MessageRemoved(var chatId, var messageId) => new MessageRemoved($"{key}/{chatId}", messageId),
                    ChatRemoved(var chatId) => new ChatRemoved($"{key}/{chatId}"),
                    _ => change,
                });
            }
        }
    }

    private static Chat Outer(string key, Chat chat) => chat with { Id = $"{key}/{chat.Id}" };

    private static Message Outer(string key, Message message) => message with { ChatId = $"{key}/{message.ChatId}" };

    private (string Key, IChatProvider Provider, string Id) Resolve(string chatId)
    {
        var parts = chatId.Split('/', 2);
        return (parts[0], providers[parts[0]], parts[1]);
    }
}
