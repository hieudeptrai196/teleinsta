using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Teleinsta.Core;

namespace Teleinsta.Providers;

/// <summary>In-memory provider with invented people and messages, used to build and review themes.</summary>
public sealed class FakeProvider : IChatProvider
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Chat> _chats = [];
    private readonly Dictionary<string, ConversationTimeline> _timelines = [];
    private readonly Channel<ChatEvent> _events = Channel.CreateUnbounded<ChatEvent>();
    private readonly TimeProvider _clock;
    private readonly TimeSpan _delay;
    private int _nextId;

    public FakeProvider(TimeProvider clock, TimeSpan delay)
    {
        _clock = clock;
        _delay = delay;
        foreach (var (chat, messages) in FakeData.Create(clock.GetLocalNow()))
        {
            _chats[chat.Id] = chat;
            var timeline = _timelines[chat.Id] = new ConversationTimeline();
            timeline.Upsert(messages);
        }
    }

    public Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<Chat>>([.. _chats.Values]);
        }
    }

    public Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var older = beforeId is null
                ? _timelines[chatId].Messages
                : [.. _timelines[chatId].Messages.TakeWhile(m => m.Id != beforeId)];
            return Task.FromResult<IReadOnlyList<Message>>([.. older.TakeLast(limit)]);
        }
    }

    public async Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        await Task.Delay(_delay, _clock, cancellationToken);
        var sent = Add(new Message(NewId(), message.ChatId, "", true, _clock.GetLocalNow(), message.Text)
        {
            ReplyToId = message.ReplyToId,
            Attachments = message.AttachmentPath is { } path ? [AttachmentFiles.Describe(path)] : [],
        });
        _ = AnswerAsync(sent);
        return sent;
    }

    public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_timelines[chatId].Find(messageId) is { } message)
            {
                var others = message.Reactions
                    .Select(r => r.IsMine ? r with { Count = r.Count - 1, IsMine = false } : r)
                    .Where(r => r.Count > 0)
                    .ToList();
                if (emoji is not null)
                {
                    var index = others.FindIndex(r => r.Emoji == emoji);
                    if (index >= 0)
                    {
                        others[index] = others[index] with { Count = others[index].Count + 1, IsMine = true };
                    }
                    else
                    {
                        others.Add(new Reaction(emoji, 1, true));
                    }
                }

                var updated = message with { Reactions = others };
                _timelines[chatId].Upsert(updated);
                _events.Writer.TryWrite(new MessageUpserted(updated));
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Invented attachments are already on disk, so their id is the path.</summary>
    public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken) => Task.FromResult(mediaId);

    public Task MarkReadAsync(string chatId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Publish(_chats[chatId] with { UnreadCount = 0 });
        }

        return Task.CompletedTask;
    }

    /// <summary>Takes the invented chats away once real ones are connected.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            foreach (var id in _chats.Keys)
            {
                _events.Writer.TryWrite(new ChatRemoved(id));
            }

            _chats.Clear();
        }
    }

    public async IAsyncEnumerable<ChatEvent> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var chatEvent in _events.Reader.ReadAllAsync(cancellationToken))
        {
            yield return chatEvent;
        }
    }

    private async Task AnswerAsync(Message sent)
    {
        await Task.Delay(_delay * 3, _clock);
        lock (_gate)
        {
            if (_timelines[sent.ChatId].Find(sent.Id) is { } current)
            {
                var read = current with { State = DeliveryState.Read };
                _timelines[sent.ChatId].Upsert(read);
                _events.Writer.TryWrite(new MessageUpserted(read));
                if (_timelines[sent.ChatId].Messages[^1].Id == read.Id && _chats.TryGetValue(sent.ChatId, out var seenChat))
                {
                    Publish(seenChat with { PreviewIsSeen = true });
                }
            }
        }

        await Task.Delay(_delay * 3, _clock);
        string name;
        lock (_gate)
        {
            if (!_chats.TryGetValue(sent.ChatId, out var chat))
            {
                return;
            }

            name = chat.IsGroup ? "Quang Huy" : chat.Title;
        }

        Add(new Message(NewId(), sent.ChatId, name, false, _clock.GetLocalNow(), "Ok nha, để mình xem rồi nhắn lại 😄"));
    }

    private Message Add(Message message)
    {
        lock (_gate)
        {
            if (!_chats.TryGetValue(message.ChatId, out var chat))
            {
                return message;
            }

            _timelines[message.ChatId].Upsert(message);
            _events.Writer.TryWrite(new MessageUpserted(message));
            Publish(chat with
            {
                LastActivity = message.SentAt,
                Preview = message.Text.Length > 0 ? message.Text : message.Attachments is [var first, ..] ? first.Name : "",
                PreviewIsMine = message.IsMine,
                PreviewSender = chat.IsGroup && !message.IsMine ? message.SenderName : null,
                PreviewIsSeen = message.State == DeliveryState.Read,
                UnreadCount = message.IsMine ? 0 : chat.UnreadCount + 1,
            });
        }

        return message;
    }

    private void Publish(Chat chat)
    {
        _chats[chat.Id] = chat;
        _events.Writer.TryWrite(new ChatUpserted(chat));
    }

    private string NewId() => $"new-{Interlocked.Increment(ref _nextId)}";
}
