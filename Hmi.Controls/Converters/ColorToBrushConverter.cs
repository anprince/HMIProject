using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Hmi.Controls.Converters;

/// <summary>System.Windows.Media.Color → SolidColorBrush 转换器</summary>
public class ColorToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Color color ? new SolidColorBrush(color) : new SolidColorBrush(Colors.Gray);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is SolidColorBrush brush ? brush.Color : Colors.Gray;
}
