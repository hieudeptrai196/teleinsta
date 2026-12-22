using System.Globalization;

namespace Teleinsta.App.ViewModels;

public static class Labels
{
    private static readonly CultureInfo _culture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] _days = ["CN", "T2", "T3", "T4", "T5", "T6", "T7"];

    /// <summary>"14:05", "T2", "03/01/26".</summary>
    public static string Clock(DateTimeOffset time, DateTimeOffset now) => (now.Date - time.Date).Days switch
    {
        <= 0 => time.ToString("HH:mm", _culture),
        < 7 => _days[(int)time.DayOfWeek],
        _ => time.ToString("dd/MM/yy", _culture),
    };

    /// <summary>"Vài giây", "5 phút", "3 giờ", "Hôm qua", "4 ngày", "03/01".</summary>
    public static string Relative(DateTimeOffset time, DateTimeOffset now)
    {
        var elapsed = now - time;
        var days = (now.Date - time.Date).Days;
        return elapsed.TotalMinutes < 1 ? "Vài giây"
            : elapsed.TotalHours < 1 ? $"{(int)elapsed.TotalMinutes} phút"
            : days <= 0 ? $"{(int)elapsed.TotalHours} giờ"
            : days == 1 ? "Hôm qua"
            : days < 7 ? $"{days} ngày"
            : time.ToString(time.Year == now.Year ? "dd/MM" : "dd/MM/yy", _culture);
    }

    public static string Day(DateTimeOffset time, DateTimeOffset now) => (now.Date - time.Date).Days switch
    {
        0 => "Hôm nay",
        1 => "Hôm qua",
        _ => time.ToString(time.Year == now.Year ? "d 'tháng' M" : "d 'tháng' M, yyyy", _culture),
    };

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
