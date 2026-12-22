using Teleinsta.Core;

namespace Teleinsta.Providers;

internal static class FakeData
{
    private static readonly ChatNetwork _messenger = new("messenger", "Messenger");
    private static readonly ChatNetwork _instagram = new("instagram", "Instagram");
    private static readonly string _assets = Path.Combine(AppContext.BaseDirectory, "fake-assets");

    public static IEnumerable<(Chat Chat, IReadOnlyList<Message> Messages)> Create(DateTimeOffset now)
    {
        yield return Build(new Chat("linh", "Khánh Linh", _instagram, false, now, IsPinned: true, IsOnline: true, AvatarPath: Path.Combine(_assets, "portrait.png")), now,
        [
            .. History(now),
            In("Khánh Linh", 95, "Cuối tuần này rảnh không?"),
            In("Khánh Linh", 94, "Đi cà phê với mấy đứa lớp cũ đi, lâu lắm rồi chưa gặp nhau"),
            Me(90, "Rảnh chiều chủ nhật nha"),
            Me(89, "Quán nào vậy?") with { Reactions = [new Reaction("👍", 1, false)] },
            In("Khánh Linh", 80, "Quán này nè, view đẹp lắm") with { Attachments = [Image("landscape.png")] },
            Me(42, "Đẹp ghê 😍 chốt luôn") with { ReplyToId = "linh-image", Reactions = [new Reaction("❤️", 1, false)] },
            In("Khánh Linh", 12, "Oke, 3 giờ chiều nha. Để mình đặt bàn trước, chỗ đó cuối tuần đông lắm, tới trễ là hết chỗ ngồi ngoài ban công đó"),
            Me(10, "Ok, hẹn gặp mọi người") with { State = DeliveryState.Read },
        ]);
        yield return Build(new Chat("team", "Team Dự Án Mùa Đông", _messenger, true, now, UnreadCount: 128, MemberCount: 14, AvatarPath: Path.Combine(_assets, "landscape.png")), now,
        [
            In("Quang Huy", 70, "Mọi người ơi, bản kế hoạch mới đây"),
            In("Quang Huy", 69, "") with { Attachments = [new Attachment(AttachmentKind.File, "Ke-hoach-quy-1.pdf", SizeBytes: 2_457_600)] },
            In("Bảo Ngọc", 55, "Để tối mình đọc rồi góp ý nha") with { SenderAvatarPath = Path.Combine(_assets, "portrait.png") },
            Me(50, "Mình xem phần ngân sách trước") with { State = DeliveryState.Read },
            In("Thành Đạt", 8, "Nhớ họp lúc 9h sáng mai nhé @Bảo Ngọc với @quanghuy98") with { Mentions = ["@Bảo Ngọc"], Reactions = [new Reaction("👍", 6, true), new Reaction("❤️", 2, false)] },
            In("Bảo Ngọc", 3, "Nhận được rồi ạ"),
        ]);
        yield return Build(new Chat("nam", "Hoàng Nam", _messenger, false, now, UnreadCount: 2), now,
        [
            Me(200, "Tối đá banh không?"),
            In("Hoàng Nam", 27, "") with { Attachments = [new Attachment(AttachmentKind.Video, "Video", SizeBytes: 5_300_000)] },
            In("Hoàng Nam", 26, "") with { Attachments = [new Attachment(AttachmentKind.Voice, "Tin nhắn thoại", Duration: TimeSpan.FromSeconds(17))] },
            In("Hoàng Nam", 25, "Nghe đi rồi trả lời nha"),
        ]);
        yield return Build(new Chat("mai", "Mai Phương", _instagram, false, now, IsOnline: true), now,
        [
            In("Mai Phương", 190, "") with { Attachments = [new Attachment(AttachmentKind.SharedPost, "Công thức bánh chuối nướng")] },
            In("Mai Phương", 189, "Cuối tuần làm thử không"),
            Me(180, "") with { Attachments = [Image("portrait.png")], State = DeliveryState.Read },
            Me(179, "Hôm qua mới làm xong nè 😋") with { State = DeliveryState.Read },
        ]);
        yield return Build(new Chat("family", "Gia đình", _messenger, true, now, IsMuted: true, UnreadCount: 5, MemberCount: 6), now,
        [
            In("Mẹ", 300, "Tối nay cả nhà về ăn cơm nha"),
            In("Bố", 290, "Bố mua trái cây rồi"),
        ]);
        yield return Build(new Chat("long", "Nguyễn Hoàng Phương Thảo Vy (Phòng Kinh Doanh Khu Vực Miền Trung)", _messenger, false, now), now,
        [
            In("Thảo Vy", 1500, "Mình gửi bạn toàn bộ nội dung trao đổi hôm nay: thứ nhất là lịch giao hàng dời sang thứ năm; thứ hai là bên kho cần xác nhận số lượng trước mười giờ sáng; thứ ba là hóa đơn sẽ xuất sau khi hai bên ký biên bản. Nếu có gì thay đổi bạn báo mình sớm để mình còn sắp xếp lại với bên vận chuyển nhé, cảm ơn bạn nhiều!"),
            Me(1490, "Mình nhận được rồi, cảm ơn bạn") with { State = DeliveryState.Failed },
            Me(1470, "Mai mình gửi lại danh sách nhé") with { State = DeliveryState.Unknown },
        ]);
        yield return Build(new Chat("tuan", "Anh Tuấn", _instagram, false, now), now, [Me(3000, "Chúc mừng sinh nhật nha 🎉")]);
        yield return Build(new Chat("hoa", "Thu Hoà", _messenger, false, now), now, [In("Thu Hoà", 4400, "Cảm ơn bạn nhiều nhé")]);
        yield return (new Chat("new", "Gia Bảo", _instagram, false, now.AddDays(-8)), []);
    }

    /// <summary>Enough older messages to exercise paging and virtualization.</summary>
    private static IEnumerable<Message> History(DateTimeOffset now)
    {
        string[] lines = ["Hôm nay thế nào rồi?", "Cũng ổn, hơi bận chút", "Nhớ nghỉ ngơi nha", "Haha biết rồi", "Mai gọi nhé", "Ok luôn"];
        return Enumerable.Range(0, 180).Select(i => i % 2 == 0
            ? In("Khánh Linh", 1500 + ((180 - i) * 37), lines[i % lines.Length])
            : Me(1500 + ((180 - i) * 37), lines[i % lines.Length]) with { State = DeliveryState.Read });
    }

    private static (Chat, IReadOnlyList<Message>) Build(Chat chat, DateTimeOffset now, IReadOnlyList<Message> drafts)
    {
        // Drafts carry "minutes ago" as an offset from the epoch until the chat is known.
        var messages = drafts.Select((m, i) => m with
        {
            Id = m.Attachments.Any(a => a.Kind == AttachmentKind.Image) ? $"{chat.Id}-image" : $"{chat.Id}-{i}",
            ChatId = chat.Id,
            SentAt = now - (m.SentAt - DateTimeOffset.UnixEpoch),
        }).ToList();
        var last = messages[^1];
        return (chat with { LastActivity = last.SentAt, Preview = last.Text, PreviewIsMine = last.IsMine, PreviewIsSeen = last.State == DeliveryState.Read, PreviewSender = chat.IsGroup && !last.IsMine ? last.SenderName : null }, messages);
    }

    private static Message In(string sender, int minutesAgo, string text) =>
        new("", "", sender, false, DateTimeOffset.UnixEpoch.AddMinutes(minutesAgo), text);

    private static Message Me(int minutesAgo, string text) =>
        new("", "", "", true, DateTimeOffset.UnixEpoch.AddMinutes(minutesAgo), text);

    private static Attachment Image(string file) => new(AttachmentKind.Image, file, Path.Combine(_assets, file));
}
