using System.Globalization;
using System.Windows.Data;

namespace Hmi.Controls.Converters;

/// <summary>布尔值取反转换器</summary>
public class InverseBoolConverter : IValueConverter
{
    /// <summary>静态单例（供 XAML 绑定使用：{x:Static local:InverseBoolConverter.Instance}）</summary>
    public static readonly InverseBoolConverter Instance = new();


    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}
