namespace Teleinsta.App.ViewModels;

/// <summary>What a theme shows for a new message. It never says which network the message came from.</summary>
public sealed record NotificationViewModel(string ChatId, string Title, string Text, string Initials, int ColorIndex, string? AvatarPath, string AppName);
