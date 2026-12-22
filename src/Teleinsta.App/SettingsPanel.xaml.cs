using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace Teleinsta.App;

public partial class SettingsPanel : UserControl
{
    public static readonly IMultiValueConverter AreSame = new SameConverter();

    public SettingsPanel() => InitializeComponent();

    private sealed class SameConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => Equals(values[0], values[1]);

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
