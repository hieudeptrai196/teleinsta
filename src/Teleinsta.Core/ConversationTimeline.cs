namespace Teleinsta.Core;

/// <summary>Messages of one chat, oldest first, without duplicates whatever order events arrive in.</summary>
public sealed class ConversationTimeline
{
    private readonly List<Message> _messages = [];

    public IReadOnlyList<Message> Messages => _messages;

    public Message? Find(string id) => _messages.Find(m => m.Id == id);

    public void Upsert(Message message)
    {
        _messages.RemoveAll(m => m.Id == message.Id);
        var index = _messages.FindLastIndex(m => m.SentAt <= message.SentAt) + 1;
        _messages.Insert(index, message);
    }

    public void Upsert(IEnumerable<Message> messages)
    {
        foreach (var message in messages)
        {
            Upsert(message);
        }
    }

    public void Remove(string id) => _messages.RemoveAll(m => m.Id == id);

    /// <summary>Swaps the local placeholder for the message the network confirmed.</summary>
    public void Confirm(string localId, Message confirmed)
    {
        _messages.RemoveAll(m => m.Id == localId);
        // The realtime event may have arrived first and carry newer data, such as a read state.
        if (Find(confirmed.Id) is null)
        {
            Upsert(confirmed);
        }
    }

    public void SetState(string id, DeliveryState state)
    {
        var index = _messages.FindIndex(m => m.Id == id);
        if (index >= 0)
        {
            _messages[index] = _messages[index] with { State = state };
        }
    }
}
