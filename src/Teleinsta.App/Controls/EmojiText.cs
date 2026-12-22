using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Emoji.Wpf;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Teleinsta.App.Controls;

/// <summary>
/// Sets the text of a TextBlock with emoji in color, which WPF cannot do by itself.
/// Inlines written in the theme after the text, such as a spacer for the time, are kept.
/// Names after an @ get the color of MentionBrush if the theme sets one.
/// </summary>
public static partial class EmojiText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(EmojiText), new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty MentionsProperty = DependencyProperty.RegisterAttached(
        "Mentions", typeof(IReadOnlyList<string>), typeof(EmojiText), new PropertyMetadata(Array.Empty<string>(), OnChanged));

    public static readonly DependencyProperty MentionBrushProperty = DependencyProperty.RegisterAttached(
        "MentionBrush", typeof(Brush), typeof(EmojiText), new PropertyMetadata(null, OnChanged));

    private static readonly DependencyProperty _addedProperty = DependencyProperty.RegisterAttached(
        "Added", typeof(IReadOnlyList<Inline>), typeof(EmojiText), new PropertyMetadata(Array.Empty<Inline>()));

    /// <summary>Pixels per unit, enough to stay sharp on scaled screens.</summary>
    private const int Detail = 3;

    [ThreadStatic]
    private static Dictionary<(string Text, double Size), BitmapSource>? _pictures;

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    public static IReadOnlyList<string>? GetMentions(DependencyObject element) => (IReadOnlyList<string>?)element.GetValue(MentionsProperty);

    public static void SetMentions(DependencyObject element, IReadOnlyList<string>? value) => element.SetValue(MentionsProperty, value);

    public static Brush? GetMentionBrush(DependencyObject element) => (Brush?)element.GetValue(MentionBrushProperty);

    public static void SetMentionBrush(DependencyObject element, Brush? value) => element.SetValue(MentionBrushProperty, value);

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        var block = (TextBlock)element;
        foreach (var inline in (IReadOnlyList<Inline>)block.GetValue(_addedProperty))
        {
            block.Inlines.Remove(inline);
        }

        var added = Split(GetText(block) ?? "", block.FontSize, GetMentionBrush(block), GetMentions(block) ?? []).ToList();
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

    private static IEnumerable<Inline> Split(string text, double fontSize, Brush? mentionBrush, IReadOnlyList<string> mentions)
    {
        var position = 0;
        foreach (Match match in EmojiData.MatchOne.Matches(text))
        {
            if (match.Index > position)
            {
                foreach (var run in Runs(text[position..match.Index], mentionBrush, mentions))
                {
                    yield return run;
                }
            }

            yield return Picture(match.Value, fontSize);
            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            foreach (var run in Runs(text[position..], mentionBrush, mentions))
            {
                yield return run;
            }
        }
    }

    /// <summary>A user name such as @an.98, but not the end of a mail address.</summary>
    [GeneratedRegex(@"(?<![\w.])@[A-Za-z0-9_](?:[A-Za-z0-9_.]*[A-Za-z0-9_])?(?!\w)")]
    private static partial Regex UserName();

    private static IEnumerable<Run> Runs(string text, Brush? mentionBrush, IReadOnlyList<string> mentions)
    {
        var position = 0;
        while (mentionBrush is not null && position < text.Length)
        {
            var name = mentions
                .Select(m => (Start: text.IndexOf(m, position, StringComparison.Ordinal), m.Length))
                .Append(UserName().Match(text, position) is { Success: true } user ? (Start: user.Index, user.Length) : (Start: -1, Length: 0))
                .Where(m => m.Start >= 0 && m.Length > 0)
                .OrderBy(m => m.Start).ThenByDescending(m => m.Length)
                .FirstOrDefault((Start: -1, Length: 0));
            if (name.Start < 0)
            {
                break;
            }

            if (name.Start > position)
            {
                yield return new Run(text[position..name.Start]);
            }

            position = name.Start + name.Length;
            yield return new Run(text[name.Start..position]) { Foreground = mentionBrush };
        }

        if (position < text.Length)
        {
            yield return new Run(text[position..]);
        }
    }

    /// <summary>
    /// The library draws an emoji as layers of colored text. Graphics cards draw those layers white,
    /// so the emoji is turned into a picture first, which is done without the graphics card.
    /// </summary>
    private static InlineUIContainer Picture(string emoji, double fontSize)
    {
        var drawn = new EmojiInline { FontSize = fontSize, Text = emoji };
        Image image = drawn.Child;
        ((InlineUIContainer)drawn).Child = null;
        if (image.Source is { Width: > 0, Height: > 0 } source)
        {
            _pictures ??= [];
            if (!_pictures.TryGetValue((emoji, fontSize), out var picture))
            {
                // The drawing has its own small size, which the library stretches to this height.
                var height = double.IsNaN(image.Height) ? source.Height : image.Height;
                _pictures[(emoji, fontSize)] = picture = Render(source, new Size(height * source.Width / source.Height, height));
            }

            image.Source = picture;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        }

        return new InlineUIContainer(image) { BaselineAlignment = drawn.BaselineAlignment, FontSize = fontSize };
    }

    private static RenderTargetBitmap Render(ImageSource source, Size size)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(source, new Rect(size));
        }

        var picture = new RenderTargetBitmap(
            (int)Math.Ceiling(size.Width * Detail), (int)Math.Ceiling(size.Height * Detail), 96 * Detail, 96 * Detail, PixelFormats.Pbgra32);
        picture.Render(visual);
        picture.Freeze();
        return picture;
    }
}
