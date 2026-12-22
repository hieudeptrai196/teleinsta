namespace Teleinsta.App.Connections;

/// <summary>Words for the extra questions the connector can ask after signing in.</summary>
public static class SignInTexts
{
    public static string Question(string field) => field switch
    {
        "history" => "Đã đăng nhập. Bạn có muốn khôi phục các tin nhắn cũ được mã hóa không? Nếu bỏ qua, nhiều cuộc trò chuyện sẽ trống và chỉ có tin mới. Có thể khôi phục sau trong Cài đặt.",
        "pin" => "Nhập mã PIN 6 số mà bạn đã đặt để khôi phục tin nhắn cũ. Ứng dụng không lưu mã này.",
        "recovery_code" => "Nhập mã khôi phục 40 ký tự. Ứng dụng không lưu mã này.",
        _ => "Cần thêm thông tin để hoàn tất kết nối.",
    };

    public static string Choice(string value) => value switch
    {
        "restore" => "Khôi phục bằng mã PIN",
        "recovery_code" => "Khôi phục bằng mã 40 ký tự",
        "skip" => "Bỏ qua",
        _ => value,
    };
}
