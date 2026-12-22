using System.IO;
using System.IO.Pipelines;
using System.Text.Json;
using Teleinsta.Core;
using Teleinsta.Providers.Link;

namespace Teleinsta.Tests.Providers;

/// <summary>Plays the connector's side of the conversation in memory.</summary>
internal sealed class ScriptedLink : ILinkConnection
{
    private readonly Pipe _in = new();
    private readonly Pipe _out = new();
    private readonly StreamReader _requests;
    private readonly StreamWriter _answers;

    public ScriptedLink()
    {
        Input = new StreamWriter(_in.Writer.AsStream());
        _requests = new StreamReader(_in.Reader.AsStream());
        _answers = new StreamWriter(_out.Writer.AsStream()) { AutoFlush = true };
        Output = new StreamReader(_out.Reader.AsStream());
        _ = ServeAsync();
    }

    public TextWriter Input { get; }
    public TextReader Output { get; }
    public List<string> Received { get; } = [];
    public Dictionary<string, string> Results { get; } = new()
    {
        ["init"] = "true",
        ["cancel"] = "true",
        ["logout"] = "true",
        ["read"] = "true",
        ["networks"] = """[{"id":"one","name":"Mạng Một","signedIn":true}]""",
        ["chats"] = """[{"id":"!a","title":"An","network":"one","networkName":"Mạng Một","isGroup":false,"lastActivity":1000,"preview":"chào","unread":2,"members":2}]""",
    };

    /// <summary>Error to answer with instead of a result, by operation.</summary>
    public Dictionary<string, string> Errors { get; } = [];

    public Task SendAsync(string line) => _answers.WriteLineAsync(line);

    public void Crash() => _out.Writer.Complete();

    public ValueTask DisposeAsync()
    {
        _in.Writer.Complete();
        _out.Writer.Complete();
        return ValueTask.CompletedTask;
    }

    private async Task ServeAsync()
    {
        while (await _requests.ReadLineAsync() is { } line)
        {
            Received.Add(line);
            var request = JsonDocument.Parse(line).RootElement;
            var (id, op) = (request.GetProperty("id").GetInt64(), request.GetProperty("op").GetString()!);
            if (Errors.TryGetValue(op, out var error))
            {
                await SendAsync($$"""{"id":{{id}},"error":"{{error}}"}""");
            }
            else if (Results.TryGetValue(op, out var result))
            {
                await SendAsync($$"""{"id":{{id}},"result":{{result}}}""");
            }
        }
    }
}

public sealed class LinkProviderTests : IAsyncDisposable
{
    private static readonly CancellationToken _timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private readonly List<ScriptedLink> _links = [];
    private readonly LinkProvider _provider;

    public LinkProviderTests() => _provider = new LinkProvider(Connect, "dir", "secret-key", TimeProvider.System);

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    private ScriptedLink Connect()
    {
        _links.Add(new ScriptedLink());
        return _links[^1];
    }

    private async Task<ChatEvent> NextAsync()
    {
        await foreach (var change in _provider.WatchAsync(_timeout))
        {
            return change;
        }

        throw new InvalidOperationException();
    }

    [Fact]
    public async Task GetChats_KeepsTheNetworkInTheIdAndName()
    {
        await _provider.StartAsync(_timeout);
        var chat = Assert.Single(await _provider.GetChatsAsync(_timeout));
        Assert.Equal(("one/!a", "An", 2, new ChatNetwork("one", "Mạng Một")), (chat.Id, chat.Title, chat.UnreadCount, chat.Network));
    }

    [Fact]
    public async Task GetMessages_AsksTheRightNetworkAndReadsEverything()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["messages"] = """
            [{"id":"$1","chat":"!a","network":"one","sender":"An","isMine":false,"sentAt":60000,"text":"","replyTo":"$0","attachments":[{"kind":"image","name":"Hình ảnh","path":"C:\\x"},{"kind":"voice","name":"v","duration":1500},{"kind":"shared","name":"s"},{"kind":"mới","name":"f","size":9}],"reactions":[{"emoji":"👍","count":2,"isMine":true}],"extra":1}]
            """.Trim();
        var message = Assert.Single(await _provider.GetMessagesAsync("one/!a", "$9", 40, _timeout));
        var request = JsonDocument.Parse(_links[0].Received[^1]).RootElement;
        Assert.Equal(("one", "!a", "$9", 40), (request.GetProperty("network").GetString(), request.GetProperty("chat").GetString(), request.GetProperty("before").GetString(), request.GetProperty("limit").GetInt32()));
        Assert.Equal(("one/!a", "$0"), (message.ChatId, message.ReplyToId));
        Assert.Equal([AttachmentKind.Image, AttachmentKind.Voice, AttachmentKind.SharedPost, AttachmentKind.File], message.Attachments.Select(a => a.Kind));
        Assert.Equal(TimeSpan.FromSeconds(1.5), message.Attachments[1].Duration);
        Assert.Equal(new Reaction("👍", 2, true), Assert.Single(message.Reactions));
    }

    [Fact]
    public async Task Send_GoesToTheRightChatOnceAndReturnsTheStoredMessage()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["send"] = """{"id":"$5","chat":"!a","network":"one","sender":"","isMine":true,"sentAt":1,"text":"xin chào"}""";
        _links[0].Results["react"] = "true";
        var sent = await _provider.SendAsync(new OutgoingMessage("one/!a", "xin chào", "$1", @"C:\a.png"), _timeout);
        Assert.Equal(("$5", "one/!a", true), (sent.Id, sent.ChatId, sent.IsMine));
        var request = JsonDocument.Parse(Assert.Single(_links[0].Received, r => r.Contains("\"send\"", StringComparison.Ordinal))).RootElement;
        string? Sent(string field) => request.GetProperty(field).GetString();
        Assert.Equal(("one", "!a", "xin chào", "$1", @"C:\a.png"), (Sent("network"), Sent("chat"), Sent("text"), Sent("replyTo"), Sent("path")));
        await _provider.SetReactionAsync("one/!a", "$1", null, _timeout);
        Assert.Equal("", JsonDocument.Parse(_links[0].Received[^1]).RootElement.GetProperty("emoji").GetString());
    }

    [Fact]
    public async Task Send_SeparatesCertainFailuresFromUnclearOnes()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Errors["send"] = "rejected:offline";
        var certain = await Assert.ThrowsAsync<SendRejectedException>(() => _provider.SendAsync(new OutgoingMessage("one/!a", "a"), _timeout));
        Assert.Contains("mất kết nối", certain.Message, StringComparison.Ordinal);
        _links[0].Errors["send"] = "not confirmed";
        await Assert.ThrowsAsync<LinkException>(() => _provider.SendAsync(new OutgoingMessage("one/!a", "a"), _timeout));
        _links[0].Errors.Remove("send");
        var waiting = _provider.SendAsync(new OutgoingMessage("one/!a", "a"), _timeout);
        _links[0].Crash();
        await Assert.ThrowsAsync<LinkException>(() => waiting);
    }

    [Fact]
    public async Task PicturesAndMedia_ArePassedOn()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["chats"] = """[{"id":"!a","title":"An","network":"one","networkName":"M","isGroup":false,"avatar":"C:\\a"}]""";
        _links[0].Results["messages"] = """[{"id":"$1","chat":"!a","network":"one","sender":"An","text":"","senderAvatar":"C:\\b","attachments":[{"kind":"video","name":"v","uri":"mxc://x"}]}]""";
        _links[0].Results["media"] = "\"C:\\\\v.mp4\"";
        Assert.Equal(@"C:\a", Assert.Single(await _provider.GetChatsAsync(_timeout)).AvatarPath);
        var message = Assert.Single(await _provider.GetMessagesAsync("one/!a", null, 1, _timeout));
        Assert.Equal((@"C:\b", AttachmentKind.Video), (message.SenderAvatarPath, message.Attachments[0].Kind));
        Assert.Equal(@"C:\v.mp4", await _provider.GetMediaAsync("one/!a", message.Attachments[0].MediaId!, _timeout));
    }

    [Fact]
    public async Task OtherNetworks_StaySilent()
    {
        await _provider.StartAsync(_timeout);
        _provider.SetOnly("one");
        await _links[0].SendAsync("""{"event":"chat","data":{"id":"!b","title":"B","network":"two","networkName":"H"}}""");
        await _links[0].SendAsync("""{"event":"message","data":{"id":"$2","chat":"!b","network":"two","sender":"B","text":"hai"}}""");
        await _links[0].SendAsync("""{"event":"message","data":{"id":"$1","chat":"!a","network":"one","sender":"A","text":"một"}}""");
        await foreach (var change in _provider.WatchAsync(_timeout))
        {
            Assert.Equal("một", Assert.IsType<MessageUpserted>(change).Message.Text);
            break;
        }
    }

    [Fact]
    public async Task PreviewSenderAndMentions_ArePassedOn()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["chats"] = """[{"id":"!a","title":"Nhóm","network":"one","networkName":"M","isGroup":true,"previewSender":"Chi"}]""";
        _links[0].Results["messages"] = """[{"id":"$1","chat":"!a","network":"one","sender":"Chi","text":"@An Bình ơi","mentions":["@An Bình"]}]""";
        Assert.Equal("Chi", Assert.Single(await _provider.GetChatsAsync(_timeout)).PreviewSender);
        Assert.Equal(["@An Bình"], Assert.Single(await _provider.GetMessagesAsync("one/!a", null, 1, _timeout)).Mentions);
    }

    [Fact]
    public async Task Seen_IsPassedOnForMyMessagesOnly()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["chats"] = """[{"id":"!a","title":"An","network":"one","networkName":"M","isGroup":false,"previewIsMine":true,"previewSeen":true}]""";
        _links[0].Results["messages"] = """[{"id":"$1","chat":"!a","network":"one","sender":"An","text":"","seen":true},{"id":"$2","chat":"!a","network":"one","sender":"","isMine":true,"text":"","seen":true},{"id":"$3","chat":"!a","network":"one","sender":"","isMine":true,"text":""}]""";
        Assert.True(Assert.Single(await _provider.GetChatsAsync(_timeout)).PreviewIsSeen);
        Assert.Equal(
            [DeliveryState.Sent, DeliveryState.Read, DeliveryState.Sent],
            (await _provider.GetMessagesAsync("one/!a", null, 9, _timeout)).Select(m => m.State));
    }

    [Fact]
    public async Task Watch_IgnoresWhatItDoesNotKnow()
    {
        await _provider.StartAsync(_timeout);
        await _links[0].SendAsync("không phải json");
        await _links[0].SendAsync("""{"event":"typing","data":{}}""");
        await _links[0].SendAsync("""{"event":"message","data":{"chat":5}}""");
        await _links[0].SendAsync("""{"event":"removed","data":{"network":"one","chat":"!a","message":"$1"}}""");
        Assert.Equal(new MessageRemoved("one/!a", "$1"), await NextAsync());
        await _links[0].SendAsync("""{"event":"removed","data":{"network":"one","chat":"!a"}}""");
        Assert.Equal(new ChatRemoved("one/!a"), await NextAsync());
    }

    [Fact]
    public async Task Crash_FailsWaitingCallsThenStartsAgain()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results.Remove("chats");
        var waiting = _provider.GetChatsAsync(_timeout);
        _links[0].Crash();
        await Assert.ThrowsAsync<LinkException>(() => waiting);
        Assert.Equal("one/!a", Assert.IsType<ChatUpserted>(await NextAsync()).Chat.Id);
        Assert.Equal(2, _links.Count);
    }

    [Fact]
    public async Task Start_WhenTheStorageCannotBeOpened_SaysWhy()
    {
        await using var provider = new LinkProvider(
            () =>
            {
                var link = new ScriptedLink();
                link.Errors["init"] = "wrong storage key";
                return link;
            },
            "dir", "key", TimeProvider.System);
        Assert.Equal("wrong storage key", (await Assert.ThrowsAsync<LinkException>(() => provider.StartAsync(_timeout))).Message);
    }

    [Fact]
    public async Task SignIn_MarksFormAnswersButNotCookies()
    {
        await _provider.StartAsync(_timeout);
        _links[0].Results["submit"] = """{"type":"done","step":"x"}""";
        await _provider.ContinueSignInAsync("one", new LinkStep("browser", "a"), new Dictionary<string, string> { ["session"] = "c" }, _timeout);
        Assert.DoesNotContain("_form", _links[0].Received[^1], StringComparison.Ordinal);
        await _provider.ContinueSignInAsync("one", new LinkStep("input", "b"), new Dictionary<string, string> { ["pin"] = "" }, _timeout);
        Assert.Contains("\"_form\":\"1\"", _links[0].Received[^1], StringComparison.Ordinal);
    }
}
