using Teleinsta.Core;
using Teleinsta.Providers;

namespace Teleinsta.Tests.Providers;

public class FakeProviderTests
{
    private readonly FakeProvider _provider = new(TimeProvider.System, TimeSpan.Zero);

    [Fact]
    public async Task GetMessages_Paging_ReturnsOlderPageWithoutOverlap()
    {
        var newest = await _provider.GetMessagesAsync("linh", null, 30, CancellationToken.None);
        var older = await _provider.GetMessagesAsync("linh", newest[0].Id, 30, CancellationToken.None);
        Assert.Equal((30, 30), (newest.Count, older.Count));
        Assert.Empty(newest.Select(m => m.Id).Intersect(older.Select(m => m.Id)));
        Assert.True(older[^1].SentAt <= newest[0].SentAt);
    }

    [Fact]
    public async Task Send_PublishesMessageAndMovesChatUp()
    {
        var sent = await _provider.SendAsync(new OutgoingMessage("hoa", "chào"), CancellationToken.None);
        var chat = (await _provider.GetChatsAsync(CancellationToken.None)).Single(c => c.Id == "hoa");
        Assert.Equal(sent.Id, (await _provider.GetMessagesAsync("hoa", null, 50, CancellationToken.None)).First(m => m.IsMine).Id);
        Assert.True(chat.LastActivity >= sent.SentAt);
    }

    [Fact]
    public async Task SetReaction_ChangingThenRemoving_KeepsOtherPeoplesReactions()
    {
        async Task<IReadOnlyList<Reaction>> Current() =>
            (await _provider.GetMessagesAsync("team", null, 50, CancellationToken.None)).Single(m => m.Id == "team-4").Reactions;

        await _provider.SetReactionAsync("team", "team-4", "❤️", CancellationToken.None);
        Assert.Equal([new Reaction("👍", 5, false), new Reaction("❤️", 3, true)], await Current());
        await _provider.SetReactionAsync("team", "team-4", null, CancellationToken.None);
        Assert.Equal([new Reaction("👍", 5, false), new Reaction("❤️", 2, false)], await Current());
    }
}
