#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Teleinsta.App.ViewModels;

namespace Teleinsta.App;

/// <summary>Development only: --shot out.png --theme zalo [--dark] [--chat linh] [--size 1100x720] [--scale 1.5] [--settings] [--send text] [--up] [--toast] [--accounts] [--name An] [--notice] [--signin].</summary>
internal sealed record ScreenshotRequest(string Output, string Theme, bool Dark, string? Chat, Size Size, double Scale, bool Settings, string? Send, bool Up, bool Toast, bool Accounts, string? Name, bool Notice, bool SignIn)
{
    public static ScreenshotRequest? Parse(string[] args)
    {
        string? Value(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        return Value("--shot") is { } output
            ? new ScreenshotRequest(
                output, Value("--theme") ?? "telegram", args.Contains("--dark"), Value("--chat"),
                Size.Parse((Value("--size") ?? "1100x720").Replace('x', ',')),
                double.Parse(Value("--scale") ?? "1", System.Globalization.CultureInfo.InvariantCulture),
                args.Contains("--settings"), Value("--send"), args.Contains("--up"), args.Contains("--toast"), args.Contains("--accounts"), Value("--name"), args.Contains("--notice"), args.Contains("--signin"))
            : null;
    }

    /// <summary>Off screen and without input, so it neither disturbs the user nor reacts to their mouse.</summary>
    public static void Hide(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top) = (-20000, -20000);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.IsHitTestVisible = false;
    }

    public async Task CaptureAsync(Window window, MainViewModel main)
    {
        (window.Width, window.Height) = (Size.Width, Size.Height);
        main.OpenChatCommand.Execute(main.Chats.FirstOrDefault(c => c.Id == $"fake/{Chat}"));
        main.IsSettingsOpen = Settings || Accounts;
        if (Accounts)
        {
            main.Connections!.IsOpen = true;
        }

        main.MyAvatarPath = main.Chats.FirstOrDefault(c => c.IsGroup)?.AvatarPath;
        main.Preferences.MyName = Name ?? "";
        main.Preferences.HotKeyText = "Ctrl+Alt+H: ẩn hoặc hiện nhanh mọi cửa sổ.";
        await Task.Delay(1200);
        if (Send is not null)
        {
            main.SelectedChat!.Draft = Send;
            var input = Find<TextBox>(window, t => Controls.Submit.GetCommand(t) is not null);
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input)!, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });
            await Task.Delay(4500);
        }

        if (Up)
        {
            var list = Find<ScrollViewer>(window, v => Controls.ChatScroll.GetLoadOlderCommand(v) is not null);
            var report = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                list.ScrollToVerticalOffset(60);
                await Task.Delay(500);
                report.Add($"messages {main.SelectedChat!.Messages.Count}, offset {list.VerticalOffset:0}, height {list.ExtentHeight:0}");
            }

            await File.WriteAllLinesAsync(Output + ".txt", report);
        }

        var root = (Grid)window.Content;
        if (Toast)
        {
            var chat = main.Chats[0];
            var toast = new ContentControl
            {
                Content = new NotificationViewModel(chat.Id, chat.Title, "Tối nay đi ăn không? Quán mới mở gần trường đó, nghe nói ngon lắm 😋", chat.Initials, chat.ColorIndex, chat.AvatarPath, window.Title),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            toast.SetResourceReference(ContentControl.ContentTemplateProperty, "ToastTemplate");
            root.Children.Add(toast);
            await Task.Delay(500);
        }

        var bitmap = new RenderTargetBitmap(
            (int)(root.ActualWidth * Scale), (int)(root.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        await using var file = File.Create(Output);
        encoder.Save(file);
    }

    private static T Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject =>
        Descendants(root).OfType<T>().First(match);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }
}
#endif
