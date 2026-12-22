using System.Globalization;
using System.IO;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Teleinsta.App.Controls;

namespace Teleinsta.Tests.App;

// The emoji library keeps shared lists, so only one test at a time may draw.
[Collection("Drawing")]
public sealed class ControlTests
{
    /// <summary>Drawn as text layers, emoji lose their colors on graphics cards, so they must be finished pictures.</summary>
    [Fact]
    public void Emoji_AreColoredPictures() => OnUiThread(() =>
        {
            var block = new TextBlock { FontSize = 13 };
            EmojiText.SetText(block, "Alo 😂!");
            var emoji = Assert.Single(block.Inlines.OfType<InlineUIContainer>());
            var picture = Assert.IsAssignableFrom<BitmapSource>(Assert.IsType<Image>(emoji.Child).Source);
            Assert.True(picture.PixelHeight >= 26, "Too coarse for a sharp picture.");
            var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            Assert.Contains(pixels.Chunk(4), p => p[2] - p[0] > 100); // Yellow: much more red than blue.
        });

    [Fact]
    public void Mentions_AreColoredOnlyWhereTheThemeAsks() => OnUiThread(() =>
        {
            const string Text = "Hỏi @Hà An với @minh.98, mail a@b.com nhé";
            var block = new TextBlock();
            EmojiText.SetText(block, Text);
            Assert.Equal(Text, Assert.IsType<Run>(Assert.Single(block.Inlines)).Text);
            EmojiText.SetMentions(block, ["@Hà", "@Hà An"]);
            EmojiText.SetMentionBrush(block, Brushes.Blue);
            Assert.Equal(["@Hà An", "@minh.98"], block.Inlines.OfType<Run>().Where(r => r.Foreground == Brushes.Blue).Select(r => r.Text));
            Assert.Equal(Text, string.Concat(block.Inlines.OfType<Run>().Select(r => r.Text)));
        });

    private static void OnUiThread(Action test)
    {
        Exception? problem = null;
        var thread = new Thread(() => problem = Record.Exception(test));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("lark")]
    [InlineData("slack")]
    [InlineData("teams")]
    [InlineData("whatsapp")]
    [InlineData("telegram")]
    [InlineData("zalo")]
    public void ThemeIcons_AreSharpInTheSettings(string theme) => OnUiThread(() =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "themes", theme, "assets", "app.ico");
            var icon = Assert.IsAssignableFrom<BitmapSource>(new IconConverter { Width = 64 }.Convert(path, typeof(ImageSource), null, CultureInfo.InvariantCulture));
            Assert.InRange(icon.PixelWidth, 64, 256);
        });

    [Theory]
    [InlineData(879.0, false)]
    [InlineData(880.0, true)]
    public void AtLeast_ComparesWithTheLimit(double width, bool expected) =>
        Assert.Equal(expected, new AtLeastConverter { Limit = 880 }.Convert(width, typeof(bool), null, CultureInfo.InvariantCulture));
}
