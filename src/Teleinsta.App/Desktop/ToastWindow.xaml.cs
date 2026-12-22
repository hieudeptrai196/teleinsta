using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Teleinsta.App.ViewModels;

namespace Teleinsta.App.Desktop;

/// <summary>
/// Notifications drawn by the theme in the corner of the screen. Windows' own ones are not used:
/// they would show which app is installed.
/// </summary>
public partial class ToastWindow : Window
{
    private const int MaxShown = 3;
    private static readonly TimeSpan _shownFor = TimeSpan.FromSeconds(6);

    private readonly ObservableCollection<NotificationViewModel> _items = [];

    public ToastWindow()
    {
        InitializeComponent();
        List.ItemsSource = _items;
        SourceInitialized += (_, _) => NativeMethods.MakeUnobtrusive(new WindowInteropHelper(this).Handle);
        SizeChanged += (_, _) => Place();
    }

    public event Action<NotificationViewModel>? Clicked;

    public void Add(NotificationViewModel item)
    {
        // One per chat: only the newest message matters.
        foreach (var old in _items.Where(i => i.ChatId == item.ChatId).ToList())
        {
            _items.Remove(old);
        }

        _items.Add(item);
        if (_items.Count > MaxShown)
        {
            _items.RemoveAt(0);
        }

        Show();
        Place();
        var timer = new DispatcherTimer { Interval = _shownFor };
        timer.Tick += (_, _) =>
        {
            if (!IsMouseOver)
            {
                timer.Stop();
                Remove(item);
            }
        };
        timer.Start();
    }

    public void Clear()
    {
        _items.Clear();
        Hide();
    }

    private void Remove(NotificationViewModel item)
    {
        if (_items.Remove(item) && _items.Count == 0)
        {
            Hide();
        }
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        (Left, Top) = (area.Right - ActualWidth, area.Bottom - ActualHeight);
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        var item = (NotificationViewModel)((FrameworkElement)sender).DataContext;
        Remove(item);
        Clicked?.Invoke(item);
    }

    private void OnDismiss(object sender, MouseButtonEventArgs e) => Remove((NotificationViewModel)((FrameworkElement)sender).DataContext);
}
