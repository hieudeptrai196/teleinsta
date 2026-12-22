using System.Globalization;

namespace Teleinsta.App.ViewModels;

public static class Labels
{
    private static readonly CultureInfo _culture = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>"14:05", "T2", "03/01/26".</summary>
    public static string Clock(DateTimeOffset time, DateTimeOffset now, LabelWords? words = null) => (now.Date - time.Date).Days switch
    {
        <= 0 => time.ToString("HH:mm", _culture),
        < 7 => (words ?? LabelWords.Vietnamese).Weekdays[(int)time.DayOfWeek],
        _ => time.ToString("dd/MM/yy", _culture),
    };

    /// <summary>"Vài giây", "5 phút", "3 giờ", "Hôm qua", "4 ngày", "03/01".</summary>
    public static string Relative(DateTimeOffset time, DateTimeOffset now, LabelWords? words = null)
    {
        words ??= LabelWords.Vietnamese;
        var elapsed = now - time;
        var days = (now.Date - time.Date).Days;
        return elapsed.TotalMinutes < 1 ? words.JustNow
            : elapsed.TotalHours < 1 ? $"{(int)elapsed.TotalMinutes} {words.Minutes}"
            : days <= 0 ? $"{(int)elapsed.TotalHours} {words.Hours}"
            : days == 1 ? words.Yesterday
            : days < 7 ? $"{days} {words.Days}"
            : time.ToString(time.Year == now.Year ? "dd/MM" : "dd/MM/yy", _culture);
    }

    public static string Day(DateTimeOffset time, DateTimeOffset now, LabelWords? words = null)
    {
        words ??= LabelWords.Vietnamese;
        return (now.Date - time.Date).Days switch
        {
            0 => words.Today,
            1 => words.Yesterday,
            _ => time.ToString(time.Year == now.Year ? words.DayThisYear : words.DayOtherYear, words.Culture),
        };
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.#} MB",
    };

    /// <summary>First letters of the first and last word.</summary>
    public static string Initials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).ToList();
        return words.Count switch
        {
            0 => "?",
            1 => words[0][..1].ToUpper(_culture),
            _ => (words[0][..1] + words[^1][..1]).ToUpper(_culture),
        };
    }

    /// <summary>Stable across runs, unlike <see cref="string.GetHashCode()"/>.</summary>
    public static int ColorIndex(string text) => text.Aggregate(7, (hash, c) => ((hash * 31) + c) & 0xFFFF);
}
