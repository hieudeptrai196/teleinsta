namespace Teleinsta.App.ViewModels;

/// <summary>One command per emoji, so a theme can offer any it likes.</summary>
public sealed class ReactionCommands(Action<MessageViewModel, string?> react)
{
    public RelayCommand<MessageViewModel> this[string emoji] => new(m =>
        react(m, m.Reactions.Any(r => r.IsMine && Same(r.Emoji, emoji)) ? null : emoji));

    /// <summary>Networks add or drop the invisible "show as picture" mark.</summary>
    private static bool Same(string a, string b) => a.TrimEnd('\uFE0F') == b.TrimEnd('\uFE0F');
}
