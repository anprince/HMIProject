using System.Reflection;
using System.Text.Json;
using Hmi.Agent.Models;
using Hmi.Core;

namespace Hmi.Agent;

/// <summary>将 LLM 输出的 WidgetSpec 列表转换为 Widget 实例</summary>
public sealed class CommandGenerator
{
    private readonly Dictionary<string, Type> _typeMap;

    public CommandGenerator(IEnumerable<Type>? candidateTypes = null)
    {
        // 构建 typeName → CLR Type 映射（小写不敏感）
        // 默认从 Widget 所在程序集(纯数据层)扫描；调用方可注入实际控件程序集(Hmi.Controls)
        var source = candidateTypes
            ?? typeof(Widget).Assembly.GetTypes();
        _typeMap = source
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Widget)))
            .GroupBy(t => t.Name.Replace("Widget", ""), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Last(),   // 允许上层程序集覆盖同名类型
                StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>将 AgentResponse 转换为 Widget 列表和错误信息</summary>
    public (List<Widget> Widgets, List<string> Errors) GenerateWidgets(AgentResponse response)
    {
        var widgets = new List<Widget>();
        var errors = new List<string>();

        foreach (var spec in response.Widgets)
        {
            try
            {
                var widget = CreateWidget(spec);
                if (widget != null) widgets.Add(widget);
            }
            catch (Exception ex)
            {
                errors.Add($"控件 '{spec.Name}' ({spec.Type}): {ex.Message}");
            }
        }

        return (widgets, errors);
    }

    /// <summary>根据 WidgetSpec 创建一个 Widget 实例</summary>
    public Widget CreateWidget(WidgetSpec spec)
    {
        // 1. 查找 CLR 类型
        if (!_typeMap.TryGetValue(spec.Type, out var widgetType))
            throw new ArgumentException($"未知控件类型: {spec.Type}");

        // 2. 实例化 Widget
        var widget = (Widget)Activator.CreateInstance(widgetType)!;

        // 3. 设置基类属性
        widget.Name = spec.Name;
        widget.X = spec.X;
        widget.Y = spec.Y;
        widget.Width = spec.Width > 0 ? spec.Width : 100;
        widget.Height = spec.Height > 0 ? spec.Height : 40;

        // 4. 反射设置子类特有属性
        SetProperties(widget, widgetType, spec.Properties);

        return widget;
    }

    private static void SetProperties(Widget widget, Type type, Dictionary<string, object?> properties)
    {
        foreach (var (propName, value) in properties)
        {
            if (value == null) continue;

            var prop = type.GetProperty(propName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

            if (prop == null || !prop.CanWrite) continue;

            try
            {
                var convertedValue = ConvertValue(value, prop.PropertyType);
                prop.SetValue(widget, convertedValue);
            }
            catch
            {
                // 静默跳过类型不匹配的属性
            }
        }
    }

    private static object? ConvertValue(object value, Type targetType)
    {
        // JsonElement 处理
        if (value is JsonElement jsonEl)
        {
            if (targetType == typeof(string))
                return jsonEl.GetString();
            if (targetType == typeof(int))
                return jsonEl.GetInt32();
            if (targetType == typeof(double))
                return jsonEl.GetDouble();
            if (targetType == typeof(bool))
                return jsonEl.GetBoolean();
            if (targetType == typeof(ColorArgb))
                return ParseColor(jsonEl.GetString() ?? "");
            if (targetType == typeof(object))
            {
                // object 类型，尝试推断
                return jsonEl.ValueKind switch
                {
                    JsonValueKind.Number => jsonEl.GetInt32(),
                    JsonValueKind.String => jsonEl.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null
                };
            }
            return null;
        }

        // 直接类型匹配
        if (value.GetType() == targetType || targetType.IsAssignableFrom(value.GetType()))
            return value;

        // 颜色字符串 → ColorArgb
        if (targetType == typeof(ColorArgb) && value is string colorStr)
            return ParseColor(colorStr);

        // 数值类型转换
        if (targetType == typeof(int) && value is double d)
            return (int)d;
        if (targetType == typeof(double) && value is int i)
            return (double)i;

        return Convert.ChangeType(value, targetType);
    }

    private static ColorArgb ParseColor(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length != 6) return ColorArgb.Black;
        return new ColorArgb(
            A: 255,
            R: byte.Parse(hex[..2], System.Globalization.NumberStyles.HexNumber),
            G: byte.Parse(hex[2..4], System.Globalization.NumberStyles.HexNumber),
            B: byte.Parse(hex[4..6], System.Globalization.NumberStyles.HexNumber));
    }
}
