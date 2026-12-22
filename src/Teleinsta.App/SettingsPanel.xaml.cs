using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Teleinsta.App;

public partial class SettingsPanel : UserControl
{
    public static readonly IMultiValueConverter AreSame = new SameConverter();

    private const string AuthorPage = "https://www.facebook.com/hieu19620/";

    public SettingsPanel() => InitializeComponent();

    /// <summary>Opens in the user's own browser; the app itself does not go online.</summary>
    private void OpenAuthorPage(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AuthorPage) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            // No browser is set up to open links.
        }
    }

    private sealed class SameConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => Equals(values[0], values[1]);

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
