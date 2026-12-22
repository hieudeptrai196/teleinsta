using Teleinsta.Core;

namespace Teleinsta.Tests.Core;

public class MessageSenderTests
{
    private readonly ConversationTimeline _timeline = new();
    private readonly StubProvider _provider = new();

    private Task<DeliveryState> Send(TimeSpan? timeout = null) =>
        new MessageSender(_provider, TimeProvider.System, timeout ?? TimeSpan.FromSeconds(10))
            .SendAsync(_timeline, new OutgoingMessage("c", "hi"), () => { }, CancellationToken.None);

    [Fact]
    public async Task Send_WhileWaiting_ShowsMessageAsSending()
    {
        var pending = new TaskCompletionSource<Message>();
        _provider.OnSend = () => pending.Task;
        var sending = Send();
        Assert.Equal(DeliveryState.Sending, Assert.Single(_timeline.Messages).State);
        pending.SetResult(new Message("real", "c", "", true, DateTimeOffset.Now, "hi"));
        Assert.Equal(DeliveryState.Sent, await sending);
        Assert.Equal("real", Assert.Single(_timeline.Messages).Id);
    }

    [Fact]
    public async Task Send_WhenResultUnknown_DoesNotRetry()
    {
        _provider.OnSend = () => new TaskCompletionSource<Message>().Task;
        Assert.Equal(DeliveryState.Unknown, await Send(TimeSpan.FromMilliseconds(20)));
        Assert.Equal(1, _provider.SendCount);
        Assert.Equal(DeliveryState.Unknown, Assert.Single(_timeline.Messages).State);
    }

    [Theory]
    [InlineData(true, DeliveryState.Sent)]
    [InlineData(false, DeliveryState.Failed)]
    public async Task Send_WhenTheResultComesLate_CorrectsTheMessage(bool accepted, DeliveryState expected)
    {
        var late = new TaskCompletionSource<Message>();
        _provider.OnSend = () => late.Task;
        Assert.Equal(DeliveryState.Unknown, await Send(TimeSpan.FromMilliseconds(20)));
        if (accepted)
        {
            late.SetResult(new Message("real", "c", "", true, DateTimeOffset.Now, "hi"));
        }
        else
        {
            late.SetException(new SendRejectedException("no"));
        }

        for (var i = 0; i < 100 && _timeline.Messages[0].State == DeliveryState.Unknown; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(expected, Assert.Single(_timeline.Messages).State);
        Assert.Equal(1, _provider.SendCount);
    }

    [Fact]
    public async Task Send_WhenRejected_KeepsMessageAsFailed()
    {
        _provider.OnSend = () => throw new SendRejectedException("no");
        Assert.Equal(DeliveryState.Failed, await Send());
        Assert.Equal("hi", Assert.Single(_timeline.Messages).Text);
    }

    private sealed class StubProvider : IChatProvider
    {
        public Func<Task<Message>> OnSend { get; set; } = () => throw new NotSupportedException();
        public int SendCount { get; private set; }

        public Task<Message> SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
        {
            SendCount++;
            return OnSend();
        }

        public Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Message>> GetMessagesAsync(string chatId, string? beforeId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetReactionAsync(string chatId, string messageId, string? emoji, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetMediaAsync(string chatId, string mediaId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task MarkReadAsync(string chatId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public IAsyncEnumerable<ChatEvent> WatchAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
