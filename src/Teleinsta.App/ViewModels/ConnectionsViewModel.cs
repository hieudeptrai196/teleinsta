using System.Collections.ObjectModel;
using System.IO;
using Teleinsta.Providers.Link;

namespace Teleinsta.App.ViewModels;

public sealed class ConnectionViewModel(LinkNetwork network) : ObservableObject
{
    private bool _isSignedIn = network.SignedIn;
    private bool _isActive;
    private string? _history = network.History;
    private LinkState? _state;
    private string? _avatarPath = network.Avatar;

    public string? AvatarPath
    {
        get => _avatarPath;
        set => Set(ref _avatarPath, value);
    }

    public string Initial => Labels.Initials(Name)[..1];
    public bool IsWorking => _isSignedIn && _isActive && _state?.State is "CONNECTED" or "BACKFILLING";
    public bool HasProblem => _isSignedIn && _state is { NeedsSignIn: true } or { State: "UNKNOWN_ERROR" };

    public LinkNetwork Network => network;
    public string Name => network.Name;
    public bool CanConnect => !_isSignedIn || _state is { NeedsSignIn: true };
    public string ConnectText => _isSignedIn ? "Đăng nhập lại" : "Kết nối";

    public bool IsSignedIn
    {
        get => _isSignedIn;
        set
        {
            _isSignedIn = value;
            Raise("");
        }
    }

    /// <summary>The one network whose chats are shown.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            Raise("");
        }
    }

    public bool CanUse => _isSignedIn && !_isActive;

    /// <summary>Whether encrypted history was restored, in the connector's words.</summary>
    public string? History
    {
        get => _history;
        set
        {
            _history = value;
            Raise("");
        }
    }

    /// <summary>Older messages are missing until the user enters the PIN.</summary>
    public bool CanRestore => _isSignedIn && _history is "available" or "skipped" && _state is not { NeedsSignIn: true };

    public LinkState? State
    {
        get => _state;
        set
        {
            _state = value;
            _history = value?.History ?? _history;
            Raise("");
        }
    }

    public string StatusText => !_isSignedIn ? "Chưa kết nối" : _state?.State switch
    {
        "BAD_CREDENTIALS" or "LOGGED_OUT" => "Cần đăng nhập lại",
        _ when !_isActive => "Đã đăng nhập, không dùng",
        "CONNECTED" or "BACKFILLING" => CanRestore ? "Đang dùng, còn thiếu tin nhắn cũ" : "Đang dùng",
        "TRANSIENT_DISCONNECT" => "Mất kết nối, đang thử lại",
        "UNKNOWN_ERROR" => "Có lỗi. Thử mở lại ứng dụng.",
        "STOPPED" => "Đang khởi động lại",
        _ => "Đang kết nối…",
    };
}

/// <summary>The accounts screen and the sign-in screen. They are the only places that name the networks without being pointed at.</summary>
public sealed class ConnectionsViewModel : ObservableObject
{
    private readonly LinkProvider _link;
    private readonly Func<LinkNetwork, Task> _signIn;
    private readonly Func<string, bool> _confirm;
    private readonly Action<string>? _remember;
    private readonly Func<LinkNetwork, Task>? _restore;
    private bool _isOpen;
    private bool _isBusy;
    private string? _problem;

    /// <param name="signIn">Shows the sign-in window and returns when it is closed.</param>
    /// <param name="preferred">The network used last time.</param>
    /// <param name="remember">Saves which network is used.</param>
    /// <param name="restore">Asks for the PIN of encrypted history and returns when that is over.</param>
    public ConnectionsViewModel(
        LinkProvider link, IEnumerable<LinkNetwork> networks, Func<LinkNetwork, Task> signIn, Func<string, bool> confirm,
        string? preferred = null, Action<string>? remember = null, Func<LinkNetwork, Task>? restore = null)
    {
        _link = link;
        _signIn = signIn;
        _confirm = confirm;
        _remember = remember;
        _restore = restore;
        Items = [.. networks.Select(n => new ConnectionViewModel(n))];
        if ((Items.FirstOrDefault(i => i.IsSignedIn && i.Network.Id == preferred) ?? Items.FirstOrDefault(i => i.IsSignedIn)) is { } first)
        {
            Activate(first);
        }

        UseCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => UseAsync(c)), () => !_isBusy);
        RestoreCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => RestoreAsync(c)), () => !_isBusy);
        RestoreActiveCommand = new RelayCommand(() => RestoreCommand.Execute(Lacking), () => !_isBusy);
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        ConnectCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => ConnectAsync(c)), () => !_isBusy);
        DisconnectCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => DisconnectAsync(c)), () => !_isBusy);
        var context = SynchronizationContext.Current;
        void OnUiThread(Action action)
        {
            if (context is null)
            {
                action();
            }
            else
            {
                context.Post(_ => action(), null);
            }
        }

        link.StateChanged += state => OnUiThread(() => Apply(state));
        link.ProfileChanged += profile => OnUiThread(() => Apply(profile));
    }

    /// <summary>An account stopped working until the user signs in again.</summary>
    public event Action? SignInNeeded;

    /// <summary>No account is connected, so there is nothing to show but the ways to sign in.</summary>
    public bool IsSignedOut => Items.All(i => !i.IsSignedIn);

    /// <summary>My picture in the network that is used.</summary>
    public string? MyAvatarPath => Items.FirstOrDefault(i => i is { IsActive: true, IsSignedIn: true })?.AvatarPath;

    public ObservableCollection<ConnectionViewModel> Items { get; }
    public RelayCommand ToggleCommand { get; }
    public RelayCommand<ConnectionViewModel> ConnectCommand { get; }

    /// <summary>Shows the chats of this network instead of the current one.</summary>
    public RelayCommand<ConnectionViewModel> UseCommand { get; }
    public RelayCommand<ConnectionViewModel> DisconnectCommand { get; }

    /// <summary>Gets older encrypted messages back.</summary>
    public RelayCommand<ConnectionViewModel> RestoreCommand { get; }

    /// <summary>The network in use lacks older messages.</summary>
    public bool LacksHistory => Lacking is not null;

    /// <summary>The same as <see cref="RestoreCommand"/>, for the network in use.</summary>
    public RelayCommand RestoreActiveCommand { get; }

    private ConnectionViewModel? Lacking => Items.FirstOrDefault(i => i is { IsActive: true, CanRestore: true });

    /// <summary>Closed by default, so opening the settings does not name any network.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public string? Problem
    {
        get => _problem;
        private set => Set(ref _problem, value);
    }

    private void Apply(LinkState state)
    {
        // Without a network the news is about the connector itself.
        foreach (var item in Items.Where(i => state.Network.Length == 0 || i.Network.Id == state.Network))
        {
            var neededBefore = item.State is { NeedsSignIn: true };
            item.State = state;
            if (item is { IsSignedIn: true, IsActive: true } && state.NeedsSignIn && !neededBefore)
            {
                SignInNeeded?.Invoke();
            }
        }
    }

    private void Apply(LinkProfile profile)
    {
        foreach (var item in Items.Where(i => i.Network.Id == profile.Network))
        {
            item.AvatarPath = profile.Avatar;
        }

        Raise(nameof(MyAvatarPath));
    }

    private void Activate(ConnectionViewModel item)
    {
        foreach (var other in Items)
        {
            other.IsActive = other == item;
        }

        _link.SetOnly(item.Network.Id);
        Raise(nameof(MyAvatarPath));
    }

    private async Task UseAsync(ConnectionViewModel item)
    {
        Activate(item);
        _remember?.Invoke(item.Network.Id);
        if (item.State is { NeedsSignIn: true })
        {
            SignInNeeded?.Invoke(); // It was kept quiet while the network was not used.
        }

        await _link.ReloadAsync(CancellationToken.None);
    }

    private async Task RestoreAsync(ConnectionViewModel item)
    {
        if (_restore is not null)
        {
            await _restore(item.Network);
            await RefreshAsync();
        }
    }

    private async Task ConnectAsync(ConnectionViewModel item)
    {
        await _signIn(item.Network);
        await RefreshAsync();
        if (item.IsSignedIn)
        {
            await UseAsync(item);
        }
    }

    private async Task DisconnectAsync(ConnectionViewModel item)
    {
        if (_confirm($"Ngắt kết nối {item.Name}? Tin nhắn và ảnh đã lưu trên máy này sẽ bị xóa. Trên mạng vẫn còn nguyên."))
        {
            await _link.SignOutAsync(item.Network.Id, CancellationToken.None);
            item.State = null;
            await RefreshAsync();
            if (item.IsActive && Items.FirstOrDefault(i => i.IsSignedIn) is { } other)
            {
                await UseAsync(other);
            }
        }
    }

    private async Task RefreshAsync()
    {
        foreach (var network in await _link.GetNetworksAsync(CancellationToken.None))
        {
            if (Items.FirstOrDefault(i => i.Network.Id == network.Id) is { } item)
            {
                item.IsSignedIn = network.SignedIn;
                item.AvatarPath = network.Avatar;
                item.History = network.History;
            }
        }

        Raise(nameof(IsSignedOut));
        Raise(nameof(MyAvatarPath));
    }

    private async void Run(Func<Task> action)
    {
        _isBusy = true;
        Problem = null;
        try
        {
            await action();
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            Problem = "Không làm được, hãy thử lại.";
        }
        finally
        {
            _isBusy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
