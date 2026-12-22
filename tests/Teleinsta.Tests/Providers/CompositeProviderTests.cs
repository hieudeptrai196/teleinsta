using Teleinsta.Core;
using Teleinsta.Providers;

namespace Teleinsta.Tests.Providers;

public class CompositeProviderTests
{
    private readonly FakeProvider _first = new(TimeProvider.System, TimeSpan.Zero);
    private readonly FakeProvider _second = new(TimeProvider.System, TimeSpan.Zero);
    private readonly CompositeProvider _both;

    public CompositeProviderTests() =>
        _both = new CompositeProvider(new Dictionary<string, IChatProvider> { ["a"] = _first, ["b"] = _second });

    [Fact]
    public async Task GetChats_SameIdInTwoConnectors_StaysSeparate()
    {
        var ids = (await _both.GetChatsAsync(CancellationToken.None)).Select(c => c.Id).ToList();
        Assert.Contains("a/linh", ids);
        Assert.Contains("b/linh", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task Send_GoesOnlyToTheConnectorOwningTheChat()
    {
        var sent = await _both.SendAsync(new OutgoingMessage("b/new", "xin chào"), CancellationToken.None);
        Assert.Equal("b/new", sent.ChatId);
        Assert.Empty(await _first.GetMessagesAsync("new", null, 9, CancellationToken.None));
        Assert.Contains(await _second.GetMessagesAsync("new", null, 9, CancellationToken.None), m => m.Text == "xin chào");
    }

    [Fact]
    public async Task Watch_ReportsEventsFromEveryConnector()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _first.MarkReadAsync("linh", stop.Token);
        await _second.MarkReadAsync("linh", stop.Token);
        var seen = new HashSet<string>();
        await foreach (var change in _both.WatchAsync(stop.Token))
        {
            seen.Add(((ChatUpserted)change).Chat.Id);
            if (seen.Count == 2)
            {
                break;
            }
        }

        Assert.Equal(["a/linh", "b/linh"], seen.Order());
    }
}
