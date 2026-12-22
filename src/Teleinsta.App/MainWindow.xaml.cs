using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;

namespace Teleinsta.App;

/// <summary>An empty frame: the theme draws everything, including the title bar and its buttons.</summary>
public partial class MainWindow : Window
{
    private readonly WindowChrome _chrome = new()
    {
        GlassFrameThickness = new Thickness(0, 0, 0, 1),
        ResizeBorderThickness = new Thickness(6),
        CornerRadius = default,
        UseAeroCaptionButtons = false,
    };

    public MainWindow()
    {
        InitializeComponent();
        SetResourceReference(CaptionHeightProperty, "CaptionHeight");
        WindowChrome.SetWindowChrome(this, _chrome);
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => ToggleMaximized()));
        // Windows makes a maximized window slightly larger than the screen.
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
    }

    public static readonly DependencyProperty CaptionHeightProperty = DependencyProperty.Register(
        nameof(CaptionHeight), typeof(double), typeof(MainWindow),
        new PropertyMetadata(32.0, (d, e) => ((MainWindow)d)._chrome.CaptionHeight = Math.Max(0, (double)e.NewValue - 6)));

    public double CaptionHeight
    {
        get => (double)GetValue(CaptionHeightProperty);
        set => SetValue(CaptionHeightProperty, value);
    }

    private void ToggleMaximized()
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }
}
