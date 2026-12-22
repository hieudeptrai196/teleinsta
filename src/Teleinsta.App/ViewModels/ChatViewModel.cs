using System.Collections.ObjectModel;
using Teleinsta.Core;

namespace Teleinsta.App.ViewModels;

/// <summary>One conversation. It owns the draft and loaded messages, so changing theme or chat loses nothing.</summary>
public sealed class ChatViewModel(Chat chat, TimeProvider clock) : ObservableObject
{
    private Chat _chat = chat;
    private bool _isSelected;
    private string _draft = "";
    private MessageViewModel? _replyTarget;
    private LabelWords _words = LabelWords.Vietnamese;

    public Chat Chat
    {
        get => _chat;
        set
        {
            _chat = value;
            Raise("");
        }
    }

    /// <summary>Follows the language of the current theme.</summary>
    public LabelWords Words
    {
        get => _words;
        set
        {
            if (Set(ref _words, value))
            {
                Refresh();
                RefreshTimes();
            }
        }
    }

    public ConversationTimeline Timeline { get; } = new();
    public ObservableCollection<MessageViewModel> Messages { get; } = [];
    public bool IsLoaded { get; set; }
    public bool HasOlder { get; set; } = true;

    public string Id => Chat.Id;
    public string Title => Chat.Title;
    public string Initials => Labels.Initials(Title);
    public int ColorIndex => Labels.ColorIndex(Title);
    public string? AvatarPath => Chat.AvatarPath;
    public string Preview => Chat.Preview;
    public bool PreviewIsMine => Chat.PreviewIsMine;

    /// <summary>Who wrote the newest message, in groups only and never me.</summary>
    public string? PreviewSender => Chat.PreviewSender;
    public bool HasPreviewSender => !string.IsNullOrEmpty(Chat.PreviewSender);

    /// <summary>How my newest message is doing. Until messages are loaded only the chat itself tells whether it was seen.</summary>
    public DeliveryState PreviewState => Messages is [.., { IsMine: true } newest] ? newest.State
        : Messages.Count == 0 && Chat is { PreviewIsMine: true, PreviewIsSeen: true } ? DeliveryState.Read : DeliveryState.Sent;

    public bool IsGroup => Chat.IsGroup;
    public bool IsOnline => Chat.IsOnline;
    public bool IsPinned => Chat.IsPinned;
    public bool IsMuted => Chat.IsMuted;
    public int MemberCount => Chat.MemberCount;
    public bool HasUnread => Chat.UnreadCount > 0;
    public int UnreadCount => Chat.UnreadCount;
    public string UnreadBadge => Chat.UnreadCount > 99 ? "99+" : $"{Chat.UnreadCount}";
    public string ShortUnreadBadge => Chat.UnreadCount > 5 ? "5+" : $"{Chat.UnreadCount}";
    public string ClockText => Labels.Clock(Chat.LastActivity, clock.GetLocalNow(), Words);
    public string RelativeText => Labels.Relative(Chat.LastActivity, clock.GetLocalNow(), Words);

    /// <summary>For the tooltip only: themes must not show it unless the user points at the chat name.</summary>
    public string NetworkName => Chat.Network.Name;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public string Draft
    {
        get => _draft;
        set => Set(ref _draft, value);
    }

    public MessageViewModel? ReplyTarget
    {
        get => _replyTarget;
        set => Set(ref _replyTarget, value);
    }

    /// <summary>Applies timeline changes in place, so scrolling and unchanged messages stay put.</summary>
    public void Refresh()
    {
        var wanted = MessageViewModel.Create(Timeline.Messages, IsGroup, Title, clock.GetLocalNow(), AvatarPath, Words);
        var wantedIds = wanted.Select(m => m.Id).ToHashSet();
        for (var i = Messages.Count - 1; i >= 0; i--)
        {
            if (!wantedIds.Contains(Messages[i].Id))
            {
                Messages.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Messages.Count && Messages[i].Id == wanted[i].Id)
            {
                if (!Messages[i].Equals(wanted[i]))
                {
                    Messages[i] = wanted[i];
                }

                continue;
            }

            for (var j = i + 1; j < Messages.Count; j++)
            {
                if (Messages[j].Id == wanted[i].Id)
                {
                    Messages.RemoveAt(j);
                    break;
                }
            }

            Messages.Insert(i, wanted[i]);
        }

        Raise(nameof(PreviewState));
    }

    public void RefreshTimes()
    {
        Raise(nameof(ClockText));
        Raise(nameof(RelativeText));
    }
}
