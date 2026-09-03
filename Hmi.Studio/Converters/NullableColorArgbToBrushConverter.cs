using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Hmi.Core;

namespace Hmi.Studio.Converters;

/// <summary>
/// ColorArgb? → SolidColorBrush 转换器。
/// 值为 null（未配置，按优先级自动着色）时显示为半透明灰并配合"自动"字样。
/// </summary>
public class NullableColorArgbToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is ColorArgb c
            ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B))
            : new SolidColorBrush(Color.FromArgb(60, 150, 150, 150));

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is SolidColorBrush brush
            ? ColorArgb.FromRgb(brush.Color.R, brush.Color.G, brush.Color.B)
            : null!;
}

/// <summary>
/// ColorArgb? ↔ hex 字符串 转换器。用于"显示颜色"列的编辑 TextBox。
/// null（未配置）→ 空字符串；非法 hex → 空字符串（视为清空为自动）。
/// </summary>
public class ColorArgbToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is ColorArgb c ? c.ToString() : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value as string;
        if (string.IsNullOrWhiteSpace(text))
            return null!; // null = 未配置 → 按优先级自动着色
        try
        {
            return ColorArgb.Parse(text.Trim());
        }
        catch (FormatException)
        {
            return null!; // 非法 hex → 清空为自动
        }
    }
}
