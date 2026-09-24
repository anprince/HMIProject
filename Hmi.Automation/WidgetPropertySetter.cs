using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// 按属性名给控件赋值（供 agent 的 update_widget / add_widget 使用）。
/// 支持 JsonElement（MCP 参数反序列化后的形态）、颜色 hex、枚举名、数值互转。
/// </summary>
public static class WidgetPropertySetter
{
    /// <summary>写入属性。失败时返回 false 并给出可读原因（不抛异常，便于工具聚合多个属性的结果）。</summary>
    public static bool TrySet(Widget widget, string propertyName, object? rawValue, out string? error)
    {
        error = null;
        var type = widget.GetType();
        var prop = type.GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        if (prop == null || !prop.CanWrite)
        {
            error = $"控件 {type.Name} 上不存在可写属性 '{propertyName}'";
            return false;
        }

        try
        {
            prop.SetValue(widget, Convert(rawValue, prop.PropertyType));
            return true;
        }
        catch (Exception ex)
        {
            error = $"属性 '{propertyName}' 写入失败（目标类型 {prop.PropertyType.Name}）: {ex.Message}";
            return false;
        }
    }

    private static object? Convert(object? value, Type target)
    {
        // 先剥掉 Nullable<T>：否则下面所有 `target == typeof(X)` 的判断对可空属性全部落空，
        // 最终落到 Convert.ChangeType 抛「String 不能转换为 Nullable<ColorArgb>」。
        // 实测踩到的是 Rectangle/Lamp/Numeric 的 BackgroundColor/BorderBrush（都是 ColorArgb?），
        // 以及 DataBoundWidget 的 DirectDataType（DataType?）——写颜色/枚举直接失败。
        var underlying = Nullable.GetUnderlyingType(target);
        if (underlying != null)
        {
            if (value == null) return null;

            // 注意：MCP 实际传进来的是 JsonElement，不是 string——
            // 只判 `value is string` 会漏掉真实路径（ColorArgb.Parse("") 会抛 hex 不能为 null）
            if (value is JsonElement nullableEl)
            {
                if (nullableEl.ValueKind == JsonValueKind.Null) return null;
                if (nullableEl.ValueKind == JsonValueKind.String
                    && string.IsNullOrWhiteSpace(nullableEl.GetString())) return null;
            }

            // 空串按"清空"处理：agent 用 "" 撤销一个颜色设置比传 null 更自然
            if (value is string nullableText && string.IsNullOrWhiteSpace(nullableText)) return null;

            return Convert(value, underlying);
        }

        if (value == null)
            return target.IsValueType ? Activator.CreateInstance(target) : null;

        if (value is JsonElement el)
        {
            // 数组 → List<T> / T[]：趋势的 TagNames、表格的 HeaderTexts/RowHeights 都走这里。
            // 缺了这段的表现是"写入报成功但列表仍为空"——数组既不是 string 也不是数值，
            // 一路落到末尾的 return null，SetValue 把属性设成 null 而调用方看到 ok=true（参数被静默丢弃）。
            if (el.ValueKind == JsonValueKind.Array
                && TryConvertCollection(el.EnumerateArray().Cast<object>(), target, out var collection))
                return collection;

            if (target == typeof(string))
                return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
            if (target == typeof(bool))
                return el.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => bool.TryParse(el.GetString(), out var b) && b,
                    _ => System.Convert.ToBoolean(el.GetDouble()),
                };
            if (target == typeof(int))
                return el.ValueKind == JsonValueKind.Number
                    ? el.GetInt32()
                    : int.Parse(el.ToString(), CultureInfo.InvariantCulture);
            if (target == typeof(double))
                return el.ValueKind == JsonValueKind.Number
                    ? el.GetDouble()
                    : double.Parse(el.ToString(), CultureInfo.InvariantCulture);
            if (target == typeof(ColorArgb)) return ColorArgb.Parse(el.ToString());
            if (target == typeof(DateTime))
                return DateTimeText.Parse(el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString());
            if (target.IsEnum) return Enum.Parse(target, el.ToString(), ignoreCase: true);

            // JSON 对象 → 普通类（如饼图扇区 PieSlice）：逐个属性递归转换。
            // 缺了这段的表现是"列表里塞进一堆 null"——对象既不是字符串也不是数值，一路落到末尾的
            // return null，而 List<T>.Add(null) 完全合法，直到渲染时才空引用崩溃。
            if (el.ValueKind == JsonValueKind.Object && TryConvertObject(el, target, out var obj))
                return obj;

            if (el.ValueKind == JsonValueKind.String) return el.GetString();
            return null;
        }

        if (target == typeof(ColorArgb) && value is string s) return ColorArgb.Parse(s);
        if (target == typeof(DateTime) && value is string dts) return DateTimeText.Parse(dts);
        if (target.IsEnum && value is string es) return Enum.Parse(target, es, ignoreCase: true);
        if (target == typeof(bool) && value is string bs) return bool.Parse(bs);
        if (target == typeof(int) && value is double d) return (int)d;
        if (target == typeof(double) && value is int i) return (double)i;
        if (target.IsAssignableFrom(value.GetType())) return value;

        // 宿主内部直接传数组/List 时也支持（MCP 路径传的是 JsonElement，见 Convert 开头那段）
        if (value is System.Collections.IEnumerable enumerable and not string
            && TryConvertCollection(enumerable, target, out var fromClr))
            return fromClr;

        return System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// JSON 对象 → 普通类实例：按属性名（忽略大小写）逐个赋值，未知字段直接忽略。
    /// </summary>
    /// <remarks>
    /// 忽略未知字段是刻意的：agent 侧文档与实际模型细节可能不同步，多送一个字段不该让整次工具调用失败
    /// （工程加载对未知字段也是宽容的，两边口径保持一致）。类型没有无参构造时返回 false，由调用方报错。
    /// </remarks>
    private static bool TryConvertObject(JsonElement obj, Type target, out object? result)
    {
        result = null;
        if (target == typeof(string) || target.IsAbstract || target.IsInterface) return false;

        var ctor = target.GetConstructor(Type.EmptyTypes);
        if (ctor == null) return false;

        var instance = ctor.Invoke(null);
        foreach (var prop in obj.EnumerateObject())
        {
            var p = target.GetProperty(prop.Name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (p == null || !p.CanWrite) continue;
            p.SetValue(instance, Convert(prop.Value, p.PropertyType));
        }

        result = instance;
        return true;
    }

    /// <summary>
    /// 集合 → <c>List&lt;T&gt;</c> 或 <c>T[]</c>（元素递归走本类转换，因此颜色/枚举/数值元素同样支持）。
    /// </summary>
    private static bool TryConvertCollection(System.Collections.IEnumerable items, Type target, out object? result)
    {
        result = null;

        var isArray = target.IsArray;
        var elementType = isArray
            ? target.GetElementType()
            : target.IsGenericType && target.GetGenericTypeDefinition() == typeof(List<>)
                ? target.GenericTypeArguments[0]
                : null;

        if (elementType == null) return false;

        var list = (System.Collections.IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(elementType))!;

        foreach (var item in items)
            list.Add(Convert(item, elementType));

        if (!isArray)
        {
            result = list;
            return true;
        }

        var copy = Array.CreateInstance(elementType, list.Count);
        list.CopyTo(copy, 0);
        result = copy;
        return true;
    }
}
