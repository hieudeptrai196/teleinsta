using System.Globalization;
using System.Text;

namespace Teleinsta.Core;

public enum ChatFilter { All, Unread, Personal, Groups }

public static class ChatQuery
{
    /// <summary>Pinned chats first, then most recent.</summary>
    public static IReadOnlyList<Chat> Apply(IEnumerable<Chat> chats, string search, ChatFilter filter)
    {
        var needle = Fold(search.Trim());
        return [.. chats
            .Where(c => filter switch
            {
                ChatFilter.Unread => c.UnreadCount > 0,
                ChatFilter.Personal => !c.IsGroup,
                ChatFilter.Groups => c.IsGroup,
                _ => true,
            })
            .Where(c => needle.Length == 0 || Fold(c.Title).Contains(needle, StringComparison.Ordinal))
            .OrderByDescending(c => c.IsPinned)
            .ThenByDescending(c => c.LastActivity)];
    }

    /// <summary>Lower case without Vietnamese accents, so "duc" finds "Đức".</summary>
    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }
}
