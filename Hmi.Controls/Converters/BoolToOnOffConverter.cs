using System.Globalization;
using System.Windows.Data;

namespace Hmi.Controls.Converters;

/// <summary>bool → "ON"/"OFF" 文本转换器</summary>
public class BoolToOnOffConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b && b ? "ON" : "OFF";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && s.Equals("ON", StringComparison.OrdinalIgnoreCase);
}
