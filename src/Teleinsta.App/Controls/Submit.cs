using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Teleinsta.App.Controls;

/// <summary>Enter runs the command; Shift+Enter still makes a new line.</summary>
public static class Submit
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(Submit), new PropertyMetadata(null, OnChanged));

    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);

    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox box)
        {
            box.PreviewKeyDown -= OnKeyDown;
            if (e.NewValue is not null)
            {
                box.PreviewKeyDown += OnKeyDown;
            }
        }
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            return;
        }

        e.Handled = true;
        if (GetCommand((TextBox)sender) is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
