using Teleinsta.Core;

namespace Teleinsta.Tests.Core;

public class ChatQueryTests
{
    private static readonly DateTimeOffset _now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly ChatNetwork _network = new("n", "Network");
    private readonly Chat[] _chats =
    [
        new("1", "Đức Anh", _network, false, _now.AddHours(-2)),
        new("2", "Nhóm Đá Bóng", _network, true, _now, UnreadCount: 3),
        new("3", "Hà My", _network, false, _now.AddDays(-9), IsPinned: true),
    ];

    private string[] Ids(string search = "", ChatFilter filter = ChatFilter.All) =>
        [.. ChatQuery.Apply(_chats, search, filter).Select(c => c.Id)];

    [Fact]
    public void Apply_NoSearch_PutsPinnedFirstThenMostRecent() => Assert.Equal(["3", "2", "1"], Ids());

    [Theory]
    [InlineData("duc", "1")]
    [InlineData("ĐÁ BÓNG", "2")]
    [InlineData(" ha my ", "3")]
    public void Apply_Search_IgnoresAccentsCaseAndSpaces(string search, string expected) => Assert.Equal([expected], Ids(search));

    [Fact]
    public void Apply_Filter_SelectsMatchingChats()
    {
        Assert.Equal(["2"], Ids(filter: ChatFilter.Unread));
        Assert.Equal(["2"], Ids(filter: ChatFilter.Groups));
        Assert.Equal(["3", "1"], Ids(filter: ChatFilter.Personal));
    }
}
