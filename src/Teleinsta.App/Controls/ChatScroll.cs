using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Teleinsta.App.Controls;

/// <summary>Keeps a message list at the newest message, and loads older ones near the top without jumping.</summary>
public static class ChatScroll
{
    private const double LoadThreshold = 120;

    public static readonly DependencyProperty LoadOlderCommandProperty = DependencyProperty.RegisterAttached(
        "LoadOlderCommand", typeof(ICommand), typeof(ChatScroll), new PropertyMetadata(null, OnChanged));

    private static readonly DependencyProperty _stateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(ChatScroll));

    public static ICommand? GetLoadOlderCommand(DependencyObject element) => (ICommand?)element.GetValue(LoadOlderCommandProperty);

    public static void SetLoadOlderCommand(DependencyObject element, ICommand? value) => element.SetValue(LoadOlderCommandProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollViewer viewer && viewer.GetValue(_stateProperty) is null)
        {
            viewer.SetValue(_stateProperty, new State());
            viewer.ScrollChanged += OnScrollChanged;
            viewer.DataContextChanged += (_, _) =>
            {
                viewer.SetValue(_stateProperty, new State());
                viewer.ScrollToEnd();
            };
            // The first layout may have happened before this was attached.
            viewer.ScrollToEnd();
        }
    }

    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        var state = (State)viewer.GetValue(_stateProperty);
        var count = (viewer.TemplatedParent as ItemsControl)?.Items.Count ?? 0;
        var isAtBottom = viewer.VerticalOffset >= viewer.ScrollableHeight - 4;

        // Heights are estimates while virtualizing and change during scrolling,
        // so moving up always wins over staying at the end.
        if (e.VerticalChange < 0 && !isAtBottom)
        {
            state.IsAtEnd = false;
        }
        else if (isAtBottom)
        {
            state.IsAtEnd = true;
        }

        if (state.CountBeforeLoad is { } before && count > before && e.ExtentHeightChange > 0)
        {
            state.CountBeforeLoad = null;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + e.ExtentHeightChange);
            return;
        }

        if (state.IsAtEnd)
        {
            if (!isAtBottom)
            {
                viewer.ScrollToEnd();
            }

            return;
        }

        if (viewer.VerticalOffset > 2 * LoadThreshold)
        {
            // Allows another try after a load that failed.
            state.CountBeforeLoad = null;
        }
        else if (viewer.VerticalOffset < LoadThreshold && state.CountBeforeLoad is null
            && GetLoadOlderCommand(viewer) is { } command && command.CanExecute(null))
        {
            state.CountBeforeLoad = count;
            command.Execute(null);
        }
    }

    private sealed class State
    {
        public bool IsAtEnd { get; set; } = true;

        /// <summary>Set while older messages are loading.</summary>
        public int? CountBeforeLoad { get; set; }
    }
}
