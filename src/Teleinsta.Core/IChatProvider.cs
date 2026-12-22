namespace Teleinsta.Core;

public abstract record ChatEvent;

public sealed record MessageUpserted(Message Message) : ChatEvent;

public sealed record ChatUpserted(Chat Chat) : ChatEvent;

/// <summary>The sender took a message back.</summary>
public sealed record MessageRemoved(string ChatId, string MessageId) : ChatEvent;

public sealed record ChatRemoved(string ChatId) : ChatEvent;

/// <summary>The provider knows for certain that the message was not sent.</summary>
public sealed class SendRejectedException(string message, Exception? inner = null) : Exception(message, inner);

public interface IChatProvider
{
    Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken);

    /// <summary>Returns up to <paramref name="limit"/> messages, oldest first, sent before <paramref name="beforeId"/>.</summary>
    Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken);

    /// <exception cref="SendRejectedException">Definitely not sent. Any other exception means the result is unknown.</exception>
    Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken);

    /// <summary>Sets my reaction, or removes it when <paramref name="emoji"/> is null.</summary>
    Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken);

    /// <summary>Downloads an attachment if needed and returns its local path.</summary>
    Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken);

    Task MarkReadAsync(string chatId, CancellationToken cancellationToken);

    IAsyncEnumerable<ChatEvent> WatchAsync(CancellationToken cancellationToken);
}
