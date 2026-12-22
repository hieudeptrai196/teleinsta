namespace Teleinsta.Core;

/// <summary>Where a chat comes from. Supplied by the provider, so a new network needs no change here.</summary>
public sealed record ChatNetwork(string Id, string Name);

public enum AttachmentKind { Image, File, Voice, Video, SharedPost }

/// <summary><see cref="Unknown"/> means the send timed out: it may or may not have been delivered.</summary>
public enum DeliveryState { Sending, Sent, Read, Failed, Unknown }

public sealed record Chat(
    string Id,
    string Title,
    ChatNetwork Network,
    bool IsGroup,
    DateTimeOffset LastActivity,
    string Preview = "",
    int UnreadCount = 0,
    bool IsPinned = false,
    bool IsMuted = false,
    bool IsOnline = false,
    int MemberCount = 2,
    bool PreviewIsMine = false,
    string? AvatarPath = null,
    bool PreviewIsSeen = false,
    string? PreviewSender = null);

/// <param name="MediaId">Lets the provider download the file. Null if there is nothing to download.</param>
public sealed record Attachment(
    AttachmentKind Kind,
    string Name,
    string? LocalPath = null,
    long SizeBytes = 0,
    TimeSpan Duration = default,
    string? MediaId = null);

public sealed record Reaction(string Emoji, int Count, bool IsMine);

public sealed record Message(
    string Id,
    string ChatId,
    string SenderName,
    bool IsMine,
    DateTimeOffset SentAt,
    string Text = "")
{
    public IReadOnlyList<Attachment> Attachments { get; init; } = [];
    public IReadOnlyList<Reaction> Reactions { get; init; } = [];
    public string? ReplyToId { get; init; }
    public DeliveryState State { get; init; } = DeliveryState.Sent;
    public string? SenderAvatarPath { get; init; }

    /// <summary>Parts of the text that name someone in the chat, such as "@An Bình".</summary>
    public IReadOnlyList<string> Mentions { get; init; } = [];
}

public sealed record OutgoingMessage(
    string ChatId,
    string Text,
    string? ReplyToId = null,
    string? AttachmentPath = null);
