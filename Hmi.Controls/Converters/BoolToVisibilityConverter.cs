using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Hmi.Controls.Converters;

/// <summary>
/// bool ↔ Visibility 转换器。True = Visible, False = Collapsed。支持 Invert 参数反转。
/// </summary>
public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        bool invert = parameter is string s &&
                      (s.Equals("Invert", StringComparison.OrdinalIgnoreCase) ||
                       s.Equals("True", StringComparison.OrdinalIgnoreCase));
        if (invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility vis && vis == Visibility.Visible;
    }
}
