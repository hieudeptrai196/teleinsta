using System.Collections.ObjectModel;
using System.IO;
using Teleinsta.Providers.Link;

namespace Teleinsta.App.ViewModels;

public sealed class ConnectionViewModel(LinkNetwork network) : ObservableObject
{
    private bool _isSignedIn = network.SignedIn;
    private LinkState? _state;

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

    public LinkState? State
    {
        get => _state;
        set
        {
            _state = value;
            Raise("");
        }
    }

    public string StatusText => !_isSignedIn ? "Chưa kết nối" : _state?.State switch
    {
        "CONNECTED" or "BACKFILLING" => "Đang hoạt động",
        "TRANSIENT_DISCONNECT" => "Mất kết nối, đang thử lại",
        "BAD_CREDENTIALS" or "LOGGED_OUT" => "Cần đăng nhập lại",
        "UNKNOWN_ERROR" => "Có lỗi. Thử mở lại ứng dụng.",
        "STOPPED" => "Đang khởi động lại",
        _ => "Đang kết nối…",
    };
}

/// <summary>The accounts screen. It is the only place that names the networks without being pointed at.</summary>
public sealed class ConnectionsViewModel : ObservableObject
{
    private readonly LinkProvider _link;
    private readonly Func<LinkNetwork, Task> _signIn;
    private readonly Func<string, bool> _confirm;
    private bool _isOpen;
    private bool _isBusy;
    private string? _problem;

    /// <param name="signIn">Shows the sign-in window and returns when it is closed.</param>
    public ConnectionsViewModel(LinkProvider link, IEnumerable<LinkNetwork> networks, Func<LinkNetwork, Task> signIn, Func<string, bool> confirm)
    {
        _link = link;
        _signIn = signIn;
        _confirm = confirm;
        Items = [.. networks.Select(n => new ConnectionViewModel(n))];
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        ConnectCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => ConnectAsync(c)), () => !_isBusy);
        DisconnectCommand = new RelayCommand<ConnectionViewModel>(c => Run(() => DisconnectAsync(c)), () => !_isBusy);
        var context = SynchronizationContext.Current;
        link.StateChanged += state =>
        {
            if (context is null)
            {
                Apply(state);
            }
            else
            {
                context.Post(_ => Apply(state), null);
            }
        };
    }

    /// <summary>The first account was connected, so invented chats can go.</summary>
    public event Action? Connected;

    /// <summary>An account stopped working until the user signs in again.</summary>
    public event Action? SignInNeeded;

    public ObservableCollection<ConnectionViewModel> Items { get; }
    public RelayCommand ToggleCommand { get; }
    public RelayCommand<ConnectionViewModel> ConnectCommand { get; }
    public RelayCommand<ConnectionViewModel> DisconnectCommand { get; }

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
            if (item.IsSignedIn && state.NeedsSignIn && !neededBefore)
            {
                SignInNeeded?.Invoke();
            }
        }
    }

    private async Task ConnectAsync(ConnectionViewModel item)
    {
        await _signIn(item.Network);
        await RefreshAsync();
        if (item.IsSignedIn)
        {
            Connected?.Invoke();
        }
    }

    private async Task DisconnectAsync(ConnectionViewModel item)
    {
        if (_confirm($"Ngắt kết nối {item.Name}? Tin nhắn và ảnh đã lưu trên máy này sẽ bị xóa. Trên mạng vẫn còn nguyên."))
        {
            await _link.SignOutAsync(item.Network.Id, CancellationToken.None);
            item.State = null;
            await RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        foreach (var network in await _link.GetNetworksAsync(CancellationToken.None))
        {
            if (Items.FirstOrDefault(i => i.Network.Id == network.Id) is { } item)
            {
                item.IsSignedIn = network.SignedIn;
            }
        }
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
