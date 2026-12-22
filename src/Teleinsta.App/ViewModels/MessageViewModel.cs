using System.IO;
using Teleinsta.Core;

namespace Teleinsta.App.ViewModels;

public sealed record AttachmentViewModel(AttachmentKind Kind, string Name, string? LocalPath, string SizeText, string DurationText, string Extension, string? MediaId = null)
{
    /// <summary>There is a file behind it. Links that were shared have none.</summary>
    public bool HasFile => Id is not null;
    public string? Id => MediaId ?? LocalPath;
}

/// <summary>One message as shown. Immutable: a change replaces the item in the list.</summary>
public sealed record MessageViewModel
{
    public required string Id { get; init; }
    public required string Text { get; init; }
    public required bool IsMine { get; init; }
    public required bool IsGroupChat { get; init; }
    public required string SenderName { get; init; }
    public required string SenderInitials { get; init; }
    public required int SenderColorIndex { get; init; }
    public required string? SenderAvatarPath { get; init; }

    /// <summary>First of consecutive messages from the same person.</summary>
    public required bool IsFirstInRun { get; init; }
    public required bool IsLastInRun { get; init; }

    /// <summary>Set on the first message of each day.</summary>
    public required string? DateLabel { get; init; }
    public required string TimeText { get; init; }
    public required DeliveryState State { get; init; }

    /// <summary>The newest message in the chat, where some apps show the delivery state.</summary>
    public required bool IsNewest { get; init; }
    public required string? ReplySender { get; init; }
    public required string? ReplyText { get; init; }
    public required EquatableList<AttachmentViewModel> Attachments { get; init; }
    public required EquatableList<Reaction> Reactions { get; init; }
    public required EquatableList<string> Mentions { get; init; }

    public bool HasText => Text.Length > 0;

    /// <summary>What "save" in the message menu saves.</summary>
    public AttachmentViewModel? File => Attachments.FirstOrDefault(a => a.HasFile);
    public bool HasFile => File is not null;
    public bool IsPhotoOnly => !HasText && !HasReply && Attachments is [{ Kind: AttachmentKind.Image }];
    public bool HasReply => ReplyText is not null;
    public bool HasReactions => Reactions.Count > 0;
    public bool ShowSender => IsGroupChat && !IsMine && IsFirstInRun;
    public bool HasMyReaction => Reactions.Any(r => r.IsMine);

    public static IReadOnlyList<MessageViewModel> Create(IReadOnlyList<Message> messages, bool isGroup, string chatTitle, DateTimeOffset now, string? chatAvatar = null, LabelWords? words = null)
    {
        words ??= LabelWords.Vietnamese;
        var byId = messages.ToDictionary(m => m.Id);
        // Seeing a message means having seen the ones before it, even if only the newest is marked.
        var lastSeen = messages.Select((m, i) => m is { IsMine: true, State: DeliveryState.Read } ? i : -1).DefaultIfEmpty(-1).Max();
        var result = new List<MessageViewModel>(messages.Count);
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            var previous = i > 0 ? messages[i - 1] : null;
            var next = i + 1 < messages.Count ? messages[i + 1] : null;
            var original = message.ReplyToId is { } id ? byId.GetValueOrDefault(id) : null;
            result.Add(new MessageViewModel
            {
                Id = message.Id,
                Text = message.Text,
                IsMine = message.IsMine,
                IsGroupChat = isGroup,
                SenderName = message.SenderName,
                SenderInitials = Labels.Initials(message.SenderName),
                SenderColorIndex = Labels.ColorIndex(isGroup || message.IsMine ? message.SenderName : chatTitle),
                SenderAvatarPath = message.SenderAvatarPath ?? (isGroup || message.IsMine ? null : chatAvatar),
                IsFirstInRun = !SameRun(previous, message),
                IsLastInRun = !SameRun(message, next),
                DateLabel = previous?.SentAt.Date == message.SentAt.Date ? null : Labels.Day(message.SentAt, now, words),
                TimeText = message.SentAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                State = i < lastSeen && message is { IsMine: true, State: DeliveryState.Sent } ? DeliveryState.Read : message.State,
                IsNewest = next is null,
                ReplySender = original is null ? null : original.IsMine ? words.You : original.SenderName,
                ReplyText = message.ReplyToId is null ? null : original is null ? words.EarlierMessage : Summary(original, words),
                Attachments = new([.. message.Attachments.Select(ToViewModel)]),
                Reactions = new(message.Reactions),
                Mentions = new(message.Mentions),
            });
        }

        return result;
    }

    public static string Summary(Message message, LabelWords? words = null) =>
        message.Text.Length > 0 ? message.Text : message.Attachments is [var first, ..] ? Describe(first, words ?? LabelWords.Vietnamese) : "";

    private static string Describe(Attachment attachment, LabelWords words) => attachment.Kind switch
    {
        AttachmentKind.Image => words.Photo,
        AttachmentKind.Voice => words.Voice,
        AttachmentKind.Video => words.Video,
        _ => attachment.Name,
    };

    private static AttachmentViewModel ToViewModel(Attachment a) => new(
        a.Kind, a.Name, a.LocalPath, Labels.Size(a.SizeBytes), a.Duration.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture),
        Path.GetExtension(a.Name).TrimStart('.').ToUpperInvariant(), a.MediaId);

    private static bool SameRun(Message? first, Message? second) =>
        first is not null && second is not null
        && first.IsMine == second.IsMine && first.SenderName == second.SenderName
        && first.SentAt.Date == second.SentAt.Date
        && second.SentAt - first.SentAt < TimeSpan.FromMinutes(10);
}
