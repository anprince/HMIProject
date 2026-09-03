using System.Globalization;
using System.Windows.Data;

namespace Hmi.Controls.Converters;

/// <summary>数值 +1 转换器（用于嵌套层级递增）</summary>
public class IncrementConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int n ? n + 1 : 1;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
