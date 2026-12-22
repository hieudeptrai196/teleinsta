using System.Collections.ObjectModel;
using Teleinsta.Core;

namespace Teleinsta.App.ViewModels;

/// <summary>What every theme binds to. See <see cref="Themes.ThemeCatalog.ContractVersion"/> before renaming members.</summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int PageSize = 40;
    private const string QuickReaction = "❤️";
    private static readonly TimeSpan _recent = TimeSpan.FromMinutes(2);

    private readonly IChatProvider _provider;
    private readonly TimeProvider _clock;
    private readonly MessageSender _sender;
    private readonly IFileActions _files;
    private readonly HashSet<string> _announced = [];
    private readonly Dictionary<string, Message> _waitingForChat = [];
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, ChatViewModel> _all = [];
    private ChatViewModel? _selectedChat;
    private string _searchText = "";
    private ChatFilter _filter;
    private bool _isSettingsOpen;
    private string? _notice;
    private bool _canRestoreFromNotice;
    private bool _isLoadingOlder;
    private bool _isWindowActive = true;
    private string? _playingId;
    private string? _myAvatarPath;

    public MainViewModel(IChatProvider provider, TimeProvider clock, AppearanceViewModel appearance, IFileActions files, ConnectionsViewModel? connections = null, PreferencesViewModel? preferences = null)
    {
        _provider = provider;
        _clock = clock;
        _files = files;
        _sender = new MessageSender(provider, clock, TimeSpan.FromSeconds(90));
        Appearance = appearance;
        var themeId = appearance.Current?.Id;
        appearance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(appearance.Current))
            {
                if (themeId != appearance.Current?.Id)
                {
                    themeId = appearance.Current?.Id;
                    Filter = ChatFilter.All; // The new theme may have no way to change it back.
                }

                foreach (var chat in _all.Values)
                {
                    chat.Words = Words;
                }
            }
        };
        Connections = connections;
        Preferences = preferences ?? new PreferencesViewModel(new AppSettings(), _ => { });
        if (connections is not null)
        {
            connections.SignInNeeded += () => Notice = "Một tài khoản cần đăng nhập lại. Mở Cài đặt, chọn Kết nối tài khoản.";
            connections.PropertyChanged += (_, e) =>
            {
                // With the settings closed, a problem would not be seen there.
                if (e.PropertyName == nameof(connections.Problem) && connections.Problem is { } problem && !IsSettingsOpen)
                {
                    Notice = problem;
                }

                // The sign-in screen takes over.
                if (e.PropertyName == nameof(connections.IsSignedOut) && connections.IsSignedOut)
                {
                    IsSettingsOpen = false;
                }
            };
            _myAvatarPath = connections.MyAvatarPath;
            connections.PropertyChanged += (_, e) => MyAvatarPath = e.PropertyName == nameof(connections.MyAvatarPath) ? connections.MyAvatarPath : MyAvatarPath;
        }

        _sender.Rejected += reason => Notice = reason;
        OpenChatCommand = new RelayCommand<ChatViewModel>(Open);
        SendCommand = new RelayCommand(() => Run(SendAsync), () => !string.IsNullOrWhiteSpace(SelectedChat?.Draft));
        AttachCommand = new RelayCommand(() => Run(AttachAsync), () => SelectedChat is not null);
        LoadOlderCommand = new RelayCommand(() => Run(LoadOlderAsync), () => SelectedChat is { IsLoaded: true, HasOlder: true });
        ReplyCommand = new RelayCommand<MessageViewModel>(m => SetReply(m));
        CancelReplyCommand = new RelayCommand(() => SetReply(null));
        ReactCommand = new RelayCommand<MessageViewModel>(m => Run(() => ReactAsync(m, m.HasMyReaction ? null : QuickReaction)));
        ReactWith = new ReactionCommands((m, emoji) => Run(() => ReactAsync(m, emoji)));
        OpenAttachmentCommand = new RelayCommand<AttachmentViewModel>(a => Run(() => OpenAttachmentAsync(a)));
        SaveAttachmentCommand = new RelayCommand<AttachmentViewModel>(a => Run(async () => _files.Save(await FetchAsync(a), a.Name)));
        SetFilterCommand = new RelayCommand<ChatFilter>(f => Filter = f);
        ToggleSettingsCommand = new RelayCommand(() => IsSettingsOpen = !IsSettingsOpen);
        DismissNoticeCommand = new RelayCommand(() => Notice = null);
        RestoreFromNoticeCommand = new RelayCommand(
            () =>
            {
                Notice = null;
                connections?.RestoreActiveCommand.Execute(null);
            },
            () => connections?.RestoreActiveCommand.CanExecute(null) == true);
        TestNotificationCommand = new RelayCommand(TestNotification);
    }

    public AppearanceViewModel Appearance { get; }

    private LabelWords Words => LabelWords.For(Appearance.Current?.Manifest.Language);

    /// <summary>For the settings panel only: it names the networks, so themes must not show it.</summary>
    public ConnectionsViewModel? Connections { get; }
    public PreferencesViewModel Preferences { get; }

    /// <summary>The user's own picture, or nothing until an account has one.</summary>
    public string? MyAvatarPath
    {
        get => _myAvatarPath;
        internal set => Set(ref _myAvatarPath, value);
    }

    public ObservableCollection<ChatViewModel> Chats { get; } = [];

    /// <summary>
    /// The only way to change the open chat. Themes run it on a full click; list selection is not used,
    /// because it can also change while dragging or reordering, and a reply would go to the wrong person.
    /// </summary>
    public RelayCommand<ChatViewModel> OpenChatCommand { get; }
    public RelayCommand SendCommand { get; }
    public RelayCommand AttachCommand { get; }
    public RelayCommand LoadOlderCommand { get; }
    public RelayCommand<MessageViewModel> ReplyCommand { get; }
    public RelayCommand CancelReplyCommand { get; }
    public RelayCommand<MessageViewModel> ReactCommand { get; }

    /// <summary>Bind to <c>ReactWith[😂]</c>. Choosing the same one again takes it back.</summary>
    public ReactionCommands ReactWith { get; }

    /// <summary>Plays or stops a voice message, shows a picture or video, or offers to save another file.</summary>
    public RelayCommand<AttachmentViewModel> OpenAttachmentCommand { get; }
    public RelayCommand<AttachmentViewModel> SaveAttachmentCommand { get; }
    public RelayCommand<ChatFilter> SetFilterCommand { get; }
    public RelayCommand ToggleSettingsCommand { get; }
    public RelayCommand DismissNoticeCommand { get; }

    /// <summary>Goes straight to entering the code, without the settings.</summary>
    public RelayCommand RestoreFromNoticeCommand { get; }

    /// <summary>Shows a notification for an invented message, the way a real one would look.</summary>
    public RelayCommand TestNotificationCommand { get; }

    public int TotalUnread => _all.Values.Where(c => !c.IsMuted).Sum(c => c.UnreadCount);
    public bool HasUnread => TotalUnread > 0;
    public string TotalUnreadBadge => TotalUnread > 99 ? "99+" : $"{TotalUnread}";
    public string ShortTotalUnreadBadge => TotalUnread > 5 ? "5+" : $"{TotalUnread}";

    public ChatViewModel? SelectedChat
    {
        get => _selectedChat;
        private set => Set(ref _selectedChat, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                RefreshChats();
            }
        }
    }

    public ChatFilter Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value))
            {
                RefreshChats();
            }
        }
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (Set(ref _isSettingsOpen, value) && Connections is { } connections)
            {
                connections.IsOpen = false;
            }
        }
    }

    /// <summary>The voice message being played, or null.</summary>
    public string? PlayingId
    {
        get => _playingId;
        private set => Set(ref _playingId, value);
    }

    /// <summary>Only what is really looked at counts as read, and only the rest is announced.</summary>
    public bool IsWindowActive
    {
        get => _isWindowActive;
        set
        {
            if (Set(ref _isWindowActive, value) && value && SelectedChat is { HasUnread: true } chat)
            {
                Run(() => _provider.MarkReadAsync(chat.Id, _closing.Token));
            }
        }
    }

    /// <summary>A new message the user has not seen.</summary>
    public event Action<NotificationViewModel>? Announced;

    /// <summary>A problem the user should know about, or null.</summary>
    public string? Notice
    {
        get => _notice;
        set
        {
            CanRestoreFromNotice = false;
            Set(ref _notice, value);
        }
    }

    /// <summary>The notice is about missing older messages, so it offers to get them back.</summary>
    public bool CanRestoreFromNotice
    {
        get => _canRestoreFromNotice;
        private set => Set(ref _canRestoreFromNotice, value);
    }

    public async Task StartAsync()
    {
        foreach (var chat in await _provider.GetChatsAsync(_closing.Token))
        {
            _all[chat.Id] = new ChatViewModel(chat, _clock) { Words = Words };
        }

        RefreshChats();
        Run(WatchAsync);
    }

    public void OpenChat(string id)
    {
        if (_all.TryGetValue(id, out var chat))
        {
            Open(chat);
        }
    }

    public void RefreshTimes()
    {
        foreach (var chat in _all.Values)
        {
            chat.RefreshTimes();
        }
    }

    public void Dispose()
    {
        _closing.Cancel();
        _closing.Dispose();
    }

    private async void Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // The app is closing.
        }
        catch (SendRejectedException e)
        {
            Notice = e.Message;
        }
        catch (Exception e)
        {
            Notice = $"Có lỗi xảy ra, hãy thử lại. ({e.GetType().Name})";
        }
    }

    private async Task WatchAsync()
    {
        await foreach (var change in _provider.WatchAsync(_closing.Token))
        {
            if (change is MessageUpserted(var received))
            {
                Announce(received);
            }

            switch (change)
            {
                case ChatUpserted(var chat):
                    ApplyChat(chat);
                    if (_waitingForChat.Remove(chat.Id, out var waiting))
                    {
                        Announce(waiting);
                    }

                    break;
                case ChatRemoved(var chatId) when _all.Remove(chatId, out var removed):
                    if (removed == SelectedChat)
                    {
                        SelectedChat = null;
                    }

                    RefreshChats();
                    break;
                case MessageRemoved(var chatId, var messageId) when _all.TryGetValue(chatId, out var chat) && chat.IsLoaded:
                    chat.Timeline.Remove(messageId);
                    chat.Refresh();
                    break;
                case MessageUpserted(var message) when _all.TryGetValue(message.ChatId, out var chat) && chat.IsLoaded:
                    chat.Timeline.Upsert(message);
                    chat.HasOlder |= chat.Timeline.Messages[0].Id == message.Id; // Older messages can arrive late.
                    chat.Refresh();
                    break;
            }
        }
    }

    /// <summary>Old messages also arrive here, for example when someone reacts to them or after being offline.</summary>
    private void Announce(Message message)
    {
        if (message.IsMine || _clock.GetLocalNow() - message.SentAt > _recent || _announced.Contains(message.Id))
        {
            return;
        }

        if (!_all.TryGetValue(message.ChatId, out var chat))
        {
            _waitingForChat[message.ChatId] = message;
            return;
        }

        _announced.Add(message.Id);
        if (!Preferences.ShowNotifications || chat.IsMuted || (IsWindowActive && chat == SelectedChat))
        {
            return;
        }

        var text = MessageViewModel.Summary(message, Words);
        Notify(chat.Id, chat.Title, chat.IsGroup ? $"{message.SenderName}: {text}" : text, chat.AvatarPath);
    }

    private void TestNotification()
    {
        if (Preferences.ShowNotifications)
        {
            Notify("", "Khánh Linh", "Tối nay đi ăn không? 😋", null); // No such chat, so a click only shows the app.
        }
    }

    private void Notify(string chatId, string title, string text, string? avatarPath)
    {
        var app = Appearance.Current?.Manifest.WindowTitle ?? "";
        Announced?.Invoke(Preferences.HideNotificationText
            ? new NotificationViewModel(chatId, app, Words.NewMessage, Labels.Initials(app), 0, null, app)
            : new NotificationViewModel(chatId, title, text, Labels.Initials(title), Labels.ColorIndex(title), avatarPath, app));
    }

    private void ApplyChat(Chat chat)
    {
        if (_all.TryGetValue(chat.Id, out var existing))
        {
            var hasNewPicture = existing.IsLoaded && existing.AvatarPath != chat.AvatarPath;
            existing.Chat = chat;
            if (hasNewPicture)
            {
                existing.Refresh();
            }
        }
        else
        {
            existing = _all[chat.Id] = new ChatViewModel(chat, _clock) { Words = Words };
        }

        if (existing == SelectedChat && existing.HasUnread && IsWindowActive)
        {
            Run(() => _provider.MarkReadAsync(chat.Id, _closing.Token));
        }

        RefreshChats();
    }

    private void Open(ChatViewModel chat)
    {
        if (chat == SelectedChat)
        {
            return;
        }

        if (SelectedChat is { } previous)
        {
            previous.IsSelected = false;
        }

        chat.IsSelected = true;
        SelectedChat = chat;
        Run(() => OpenAsync(chat));
    }

    private async Task OpenAsync(ChatViewModel chat)
    {
        if (!chat.IsLoaded)
        {
            chat.Timeline.Upsert(await _provider.GetMessagesAsync(chat.Id, null, PageSize, _closing.Token));
            chat.HasOlder = chat.Timeline.Messages.Count > 0;
            chat.IsLoaded = true;
            if (!chat.HasOlder && Connections is { LacksHistory: true })
            {
                Notice = "Chưa có tin nhắn cũ của cuộc trò chuyện này. Cần nhập mã để khôi phục.";
                CanRestoreFromNotice = true;
            }

            chat.Refresh();
        }

        if (chat.HasUnread && IsWindowActive)
        {
            await _provider.MarkReadAsync(chat.Id, _closing.Token);
        }
    }

    private async Task LoadOlderAsync()
    {
        if (_isLoadingOlder || SelectedChat is not { Timeline.Messages: [var oldest, ..] } chat)
        {
            return;
        }

        _isLoadingOlder = true;
        try
        {
            var older = await _provider.GetMessagesAsync(chat.Id, oldest.Id, PageSize, _closing.Token);
            chat.HasOlder = older.Count > 0;
            chat.Timeline.Upsert(older);
            chat.Refresh();
        }
        finally
        {
            _isLoadingOlder = false;
        }
    }

    private async Task SendAsync()
    {
        var chat = SelectedChat!;
        var outgoing = new OutgoingMessage(chat.Id, chat.Draft.Trim(), chat.ReplyTarget?.Id);
        chat.Draft = "";
        chat.ReplyTarget = null;
        var state = await _sender.SendAsync(chat.Timeline, outgoing, chat.Refresh, _closing.Token);
        if (state == DeliveryState.Failed && chat.Draft.Length == 0)
        {
            chat.Draft = outgoing.Text; // Certainly not sent, so the user can try again without retyping.
        }
    }

    private Task AttachAsync()
    {
        var chat = SelectedChat!;
        return _files.Pick() is { } path
            ? _sender.SendAsync(chat.Timeline, new OutgoingMessage(chat.Id, "", AttachmentPath: path), chat.Refresh, _closing.Token)
            : Task.CompletedTask;
    }

    private Task ReactAsync(MessageViewModel message, string? emoji) =>
        SelectedChat is { } chat ? _provider.SetReactionAsync(chat.Id, message.Id, emoji, _closing.Token) : Task.CompletedTask;

    private async Task<string> FetchAsync(AttachmentViewModel attachment)
    {
        if (attachment.MediaId is not { } mediaId)
        {
            return attachment.LocalPath ?? throw new System.IO.FileNotFoundException();
        }

        const string busy = "Đang tải tệp…";
        Notice = attachment.LocalPath is null ? busy : Notice;
        try
        {
            return await _provider.GetMediaAsync(SelectedChat!.Id, mediaId, _closing.Token);
        }
        finally
        {
            Notice = Notice == busy ? null : Notice;
        }
    }

    private async Task OpenAttachmentAsync(AttachmentViewModel attachment)
    {
        if (!attachment.HasFile)
        {
            return;
        }

        if (attachment.Kind != AttachmentKind.Voice)
        {
            _files.Open(await FetchAsync(attachment), attachment.Name);
            return;
        }

        var id = attachment.Id;
        _files.StopPlaying();
        if (PlayingId == id)
        {
            PlayingId = null;
            return;
        }

        PlayingId = id;
        try
        {
            var path = await FetchAsync(attachment);
            if (PlayingId == id)
            {
                _files.Play(path, played =>
                {
                    PlayingId = null;
                    Notice = played ? Notice : "Máy này không phát được đoạn ghi âm. Bạn có thể lưu tệp về rồi mở bằng app khác.";
                });
            }
        }
        catch
        {
            PlayingId = null;
            throw;
        }
    }

    private void SetReply(MessageViewModel? message)
    {
        if (SelectedChat is { } chat)
        {
            chat.ReplyTarget = message;
        }
    }

    private void RefreshChats()
    {
        var wanted = ChatQuery.Apply(_all.Values.Select(c => c.Chat), SearchText, Filter).Select(c => _all[c.Id]).ToList();
        for (var i = Chats.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Chats[i]))
            {
                Chats.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var current = Chats.IndexOf(wanted[i]);
            if (current < 0)
            {
                Chats.Insert(i, wanted[i]);
            }
            else if (current != i)
            {
                Chats.Move(current, i);
            }
        }

        Raise(nameof(TotalUnread));
        Raise(nameof(HasUnread));
        Raise(nameof(TotalUnreadBadge));
        Raise(nameof(ShortTotalUnreadBadge));
    }
}
