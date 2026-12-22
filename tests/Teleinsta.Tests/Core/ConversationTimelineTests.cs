using Teleinsta.Core;

namespace Teleinsta.Tests.Core;

public class ConversationTimelineTests
{
    private static readonly DateTimeOffset _start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private readonly ConversationTimeline _timeline = new();

    private static Message At(string id, int minute, string text = "") => new(id, "c", "An", false, _start.AddMinutes(minute), text);

    [Fact]
    public void Upsert_OutOfOrderEvents_KeepsOldestFirst()
    {
        _timeline.Upsert([At("b", 2), At("c", 3), At("a", 1)]);
        Assert.Equal(["a", "b", "c"], _timeline.Messages.Select(m => m.Id));
    }

    [Fact]
    public void Upsert_SameMessageTwice_KeepsOneWithLatestContent()
    {
        _timeline.Upsert(At("a", 1, "old"));
        _timeline.Upsert(At("a", 1, "new"));
        Assert.Equal("new", Assert.Single(_timeline.Messages).Text);
    }

    [Fact]
    public void Confirm_WhenEventArrivedFirst_DoesNotDuplicateOrDowngrade()
    {
        _timeline.Upsert(At("local", 1));
        _timeline.Upsert(At("real", 1) with { State = DeliveryState.Read });
        _timeline.Confirm("local", At("real", 1));
        var only = Assert.Single(_timeline.Messages);
        Assert.Equal(("real", DeliveryState.Read), (only.Id, only.State));
    }
}
