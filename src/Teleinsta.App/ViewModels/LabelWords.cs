using System.Globalization;

namespace Teleinsta.App.ViewModels;

/// <summary>Words the view models put on screen themselves, in the language a theme asks for with "language".</summary>
public sealed record LabelWords(
    CultureInfo Culture,
    IReadOnlyList<string> Weekdays,
    string Today,
    string Yesterday,
    string JustNow,
    string Minutes,
    string Hours,
    string Days,
    string DayThisYear,
    string DayOtherYear,
    string You,
    string EarlierMessage,
    string Photo,
    string Voice,
    string Video,
    string NewMessage)
{
    public static LabelWords Vietnamese { get; } = new(
        CultureInfo.GetCultureInfo("vi-VN"), ["CN", "T2", "T3", "T4", "T5", "T6", "T7"],
        "Hôm nay", "Hôm qua", "Vài giây", "phút", "giờ", "ngày", "d 'tháng' M", "d 'tháng' M, yyyy",
        "Bạn", "Tin nhắn trước đó", "Hình ảnh", "Tin nhắn thoại", "Video", "Bạn có tin nhắn mới");

    public static LabelWords English { get; } = new(
        CultureInfo.GetCultureInfo("en-US"), ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"],
        "Today", "Yesterday", "Just now", "min", "hr", "days", "dddd, MMMM d", "MMMM d, yyyy",
        "You", "Earlier message", "Photo", "Voice message", "Video", "You have a new message");

    public static bool IsKnown(string language) => language is "vi" or "en";

    public static LabelWords For(string? language) => language == "en" ? English : Vietnamese;
}
