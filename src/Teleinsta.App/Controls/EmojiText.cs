using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Emoji.Wpf;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Teleinsta.App.Controls;

/// <summary>
/// Sets the text of a TextBlock with emoji in color, which WPF cannot do by itself.
/// Inlines written in the theme after the text, such as a spacer for the time, are kept.
/// </summary>
public static class EmojiText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(EmojiText), new PropertyMetadata("", OnTextChanged));

    private static readonly DependencyProperty _addedProperty = DependencyProperty.RegisterAttached(
        "Added", typeof(IReadOnlyList<Inline>), typeof(EmojiText), new PropertyMetadata(Array.Empty<Inline>()));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        var block = (TextBlock)element;
        foreach (var inline in (IReadOnlyList<Inline>)block.GetValue(_addedProperty))
        {
            block.Inlines.Remove(inline);
        }

        var added = Split((string?)e.NewValue ?? "", block.FontSize).ToList();
        var next = block.Inlines.FirstInline;
        foreach (var inline in added)
        {
            if (next is null)
            {
                block.Inlines.Add(inline);
            }
            else
            {
                block.Inlines.InsertBefore(next, inline);
            }
        }

        block.SetValue(_addedProperty, added);
    }

    private static IEnumerable<Inline> Split(string text, double fontSize)
    {
        var position = 0;
        foreach (System.Text.RegularExpressions.Match match in EmojiData.MatchOne.Matches(text))
        {
            if (match.Index > position)
            {
                yield return new Run(text[position..match.Index]);
            }

            yield return new EmojiInline { FontSize = fontSize, Text = match.Value };
            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            yield return new Run(text[position..]);
        }
    }
}
