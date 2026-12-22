using System.Text.Json;
using System.Text.Json.Serialization;
using Teleinsta.Core;

namespace Teleinsta.Providers.Link;

// The JSON lines exchanged with connector/. Its protocol.go is the other half.

/// <param name="Avatar">The picture of the user's own account, a local file.</param>
/// <param name="History">Of encrypted chats: "available", "skipped" or "restored". Null if the network has none.</param>
public sealed record LinkNetwork(string Id, string Name, bool SignedIn, string? Avatar = null, string? History = null);

public sealed record LinkProfile(string Network, string? Avatar = null);

/// <summary>How the connection to one network is doing. <see cref="State"/> uses the connector's own words.</summary>
public sealed record LinkState(string Network, string State, string? Error = null, string? Name = null, string? History = null)
{
    public bool IsConnected => State == "CONNECTED";
    public bool NeedsSignIn => State is "BAD_CREDENTIALS" or "LOGGED_OUT";
}

public sealed record LinkCookie(string Name, string Domain, bool Required);

public sealed record LinkField(string Id, IReadOnlyList<string>? Options, bool Optional);

/// <summary>What the user has to do next to sign in: "browser", "input" or "done".</summary>
public sealed record LinkStep(
    string Type,
    string Step,
    string? Url = null,
    string? DoneUrl = null,
    IReadOnlyList<LinkCookie>? Cookies = null,
    IReadOnlyList<LinkField>? Fields = null);

internal sealed record LinkRequest(string Op)
{
    public long Id { get; init; }
    public string? Network { get; init; }
    public string? Chat { get; init; }
    public string? Before { get; init; }
    public int? Limit { get; init; }
    public IReadOnlyDictionary<string, string>? Values { get; init; }
    public string? Dir { get; init; }
    public string? Key { get; init; }
    public string? Text { get; init; }
    public string? ReplyTo { get; init; }
    public string? Path { get; init; }
    public string? Message { get; init; }
    public string? Emoji { get; init; }
    public string? Uri { get; init; }
}

internal sealed record LinkLine(long Id, JsonElement? Result, string? Error, string? Event, JsonElement? Data);

internal sealed record LinkChat(
    string Id,
    string Title,
    string Network,
    string NetworkName,
    bool IsGroup,
    long LastActivity,
    string Preview,
    bool PreviewIsMine,
    bool PreviewSeen,
    int Unread,
    bool IsPinned,
    bool IsMuted,
    int Members,
    string? Avatar,
    string? PreviewSender)
{
    public Chat ToCore() => new(
        $"{Network}/{Id}", Title, new ChatNetwork(Network, NetworkName), IsGroup, LinkJson.Time(LastActivity),
        Preview, Unread, IsPinned, IsMuted, MemberCount: Members, PreviewIsMine: PreviewIsMine, AvatarPath: Avatar, PreviewIsSeen: PreviewSeen,
        PreviewSender: PreviewSender);
}

internal sealed record LinkAttachment(string Kind, string Name, string? Path, long Size, long Duration, string? Uri)
{
    public Attachment ToCore() => new(
        Kind switch
        {
            "image" => AttachmentKind.Image,
            "voice" => AttachmentKind.Voice,
            "video" => AttachmentKind.Video,
            "shared" => AttachmentKind.SharedPost,
            _ => AttachmentKind.File,
        },
        Name, Path, Size, TimeSpan.FromMilliseconds(Duration), string.IsNullOrEmpty(Uri) ? null : Uri);
}

internal sealed record LinkReaction(string Emoji, int Count, bool IsMine);

internal sealed record LinkMessage(
    string Id,
    string Chat,
    string Network,
    string Sender,
    bool IsMine,
    long SentAt,
    string Text,
    IReadOnlyList<LinkAttachment>? Attachments,
    IReadOnlyList<LinkReaction>? Reactions,
    string? ReplyTo,
    bool Seen,
    string? SenderAvatar,
    IReadOnlyList<string>? Mentions)
{
    public Message ToCore() => new(Id, $"{Network}/{Chat}", Sender, IsMine, LinkJson.Time(SentAt), Text)
    {
        Attachments = [.. (Attachments ?? []).Select(a => a.ToCore())],
        Reactions = [.. (Reactions ?? []).Select(r => new Reaction(r.Emoji, r.Count, r.IsMine))],
        ReplyToId = ReplyTo,
        State = IsMine && Seen ? DeliveryState.Read : DeliveryState.Sent,
        SenderAvatarPath = SenderAvatar,
        Mentions = Mentions ?? [],
    };
}

internal sealed record LinkRemoved(string Network, string Chat, string? Message);

internal static class LinkJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static DateTimeOffset Time(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime();
}
