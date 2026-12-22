namespace Teleinsta.Core;

/// <summary>
/// Sends once and records the outcome. It never retries, so a slow network cannot cause duplicates.
/// A result that comes after the timeout still corrects what is shown.
/// </summary>
public sealed class MessageSender(IChatProvider provider, TimeProvider clock, TimeSpan timeout)
{
    /// <summary>A message was certainly not sent. Carries the reason in words for the user.</summary>
    public event Action<string>? Rejected;

    public async Task<DeliveryState> SendAsync(
        ConversationTimeline timeline,
        OutgoingMessage outgoing,
        Action timelineChanged,
        CancellationToken cancellationToken)
    {
        var localId = $"local-{Guid.NewGuid():N}";
        timeline.Upsert(new Message(localId, outgoing.ChatId, "", true, clock.GetLocalNow(), outgoing.Text)
        {
            ReplyToId = outgoing.ReplyToId,
            Attachments = outgoing.AttachmentPath is { } path ? [AttachmentFiles.Describe(path)] : [],
            State = DeliveryState.Sending,
        });
        timelineChanged();

        var state = DeliveryState.Unknown;
        Task<Message>? sending = null;
        try
        {
            sending = provider.SendAsync(outgoing, cancellationToken);
            var confirmed = await sending.WaitAsync(outgoing.AttachmentPath is null ? timeout : timeout * 10, clock, cancellationToken);
            timeline.Confirm(localId, confirmed);
            timelineChanged();
            return confirmed.State;
        }
        catch (SendRejectedException e)
        {
            state = DeliveryState.Failed;
            Rejected?.Invoke(e.Message);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or IOException or HttpRequestException)
        {
            state = DeliveryState.Unknown;
        }

        timeline.SetState(localId, state);
        timelineChanged();
        if (sending is { IsCompleted: false })
        {
            _ = FollowAsync(sending, localId, timeline, timelineChanged);
        }

        return state;
    }

    private async Task FollowAsync(Task<Message> sending, string localId, ConversationTimeline timeline, Action timelineChanged)
    {
        try
        {
            timeline.Confirm(localId, await sending);
        }
        catch (SendRejectedException e)
        {
            timeline.SetState(localId, DeliveryState.Failed);
            Rejected?.Invoke(e.Message);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or IOException or HttpRequestException)
        {
            return; // Still unknown.
        }

        timelineChanged();
    }
}
