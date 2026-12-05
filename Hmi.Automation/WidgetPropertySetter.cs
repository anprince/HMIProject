using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// 按属性名给控件赋值（供 agent 的 update_widget / add_widget 使用）。
/// 支持 JsonElement（MCP 参数反序列化后的形态）、颜色 hex、枚举名、数值互转、
/// JSON 对象 → 结构/类（PointD、PieSlice）与 JSON 对象/数组 → 元组（Thresholds、States）。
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
            // 元组声明名挂在属性上（如 List<(double Min,...)> 的 Min/Max/...），不挂在 ValueTuple 类型上
            var tupleNames = GetTupleElementNames(prop);
            prop.SetValue(widget, Convert(rawValue, prop.PropertyType, tupleNames));
            return true;
        }
        catch (Exception ex)
        {
            error = $"属性 '{propertyName}' 写入失败（目标类型 {prop.PropertyType.Name}）: {ex.Message}";
            return false;
        }
    }

    private static object? Convert(object? value, Type target, IReadOnlyList<string>? tupleNames = null)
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

            return Convert(value, underlying, tupleNames);
        }

        if (value == null)
            return target.IsValueType ? Activator.CreateInstance(target) : null;

        if (value is JsonElement el)
        {
            // 数组 → List<T> / T[]：趋势的 TagNames、表格的 HeaderTexts/RowHeights 都走这里。
            // 缺了这段的表现是"写入报成功但列表仍为空"——数组既不是 string 也不是数值，
            // 一路落到末尾的 return null，SetValue 把属性设成 null 而调用方看到 ok=true（参数被静默丢弃）。
            if (el.ValueKind == JsonValueKind.Array
                && TryConvertCollection(el.EnumerateArray().Cast<object>(), target, out var collection, tupleNames))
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

            // JSON 数组 → 元组（如 NumStateLamp.Thresholds 的 (double,double,ColorArgb)）：按位置递归转换。
            if (el.ValueKind == JsonValueKind.Array && IsValueTuple(target))
                return ConvertValueTuple(el, target);

            // JSON 对象 → 结构/类（PointD、PieSlice、PointD 列表元素等）：优先逐属性赋值，
            // 没有无参构造（record struct、带主构造的类型）时改按构造参数绑定。
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (IsValueTuple(target))
                    return ConvertValueTupleFromObject(el, target, tupleNames);
                if (TryConvertObject(el, target, out var obj))
                    return obj;
                throw new InvalidOperationException($"无法把 JSON 对象转换为 {target.Name}（属性名与构造参数都不匹配）");
            }

            if (el.ValueKind == JsonValueKind.String) return el.GetString();
            if (el.ValueKind is JsonValueKind.Array)
                throw new InvalidOperationException($"无法把 JSON 数组转换为 {target.Name}");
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
            && TryConvertCollection(enumerable, target, out var fromClr, tupleNames))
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
        if (ctor == null) return TryCreateViaConstructor(obj, target, out result);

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
    /// 无参构造缺失时的兜底：按「构造参数名 = JSON 键」绑定调用构造函数。
    /// </summary>
    /// <remarks>
    /// <see cref="Hmi.Core.PointD"/> 这类 record struct（带主构造）反射里拿不到无参构造，
    /// 之前直接返回 false → 单值属性被 <c>SetValue(null)</c> 静默归零（Line 起终点塌成 (0,0) 还报成功），
    /// 集合属性则抛 List.Add(null)。这里把主构造的参数名（X/Y）与 JSON 键对上，值经 <see cref="Convert"/> 递归。
    /// </remarks>
    private static bool TryCreateViaConstructor(JsonElement obj, Type target, out object? result)
    {
        result = null;
        foreach (var ctor in target.GetConstructors().OrderByDescending(c => c.GetParameters().Length))
        {
            var parameters = ctor.GetParameters();
            if (parameters.Length == 0) continue;

            var jsonProps = obj.EnumerateObject().ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
            var args = new object?[parameters.Length];
            var matched = true;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (!jsonProps.TryGetValue(parameters[i].Name!, out var prop))
                {
                    matched = false;
                    break;
                }
                args[i] = Convert(prop.Value, parameters[i].ParameterType);
            }

            if (!matched) continue;
            result = ctor.Invoke(args);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 是否元组类型（如 (double Min, double Max, ColorArgb Color)）。系统的 <c>System.Tuple</c> 不在范围内。
    /// </summary>
    private static bool IsValueTuple(Type t)
        => t.IsValueType && t.IsGenericType && t.Name.StartsWith("ValueTuple`", StringComparison.Ordinal);

    /// <summary>
    /// 属性上的元组声明名（如 (double Min, double Max, ColorArgb Color) 的 Min/Max/Color）。
    /// </summary>
    /// <remarks>
    /// 元组参数名是编译期语法糖，运行期以 <see cref="System.Runtime.CompilerServices.TupleElementNamesAttribute"/>
    /// 形式挂在**使用它的属性**上（如 <c>List&lt;(double Min,...)&gt; Thresholds</c>），不在 ValueTuple 类型上——
    /// 所以只能从 PropertyInfo 取，取不到（裸 ValueTuple）返回 null，由调用方退回按顺序映射。
    /// </remarks>
    private static IReadOnlyList<string>? GetTupleElementNames(PropertyInfo prop)
    {
        var names = prop.GetCustomAttribute<System.Runtime.CompilerServices.TupleElementNamesAttribute>()?.TransformNames;
        return names is { Count: > 0 } ? names.OfType<string>().ToArray() : null;
    }

    /// <summary>在声明名表里找键的位置（忽略大小写）；找不到返回 -1。</summary>
    private static int IndexOfName(IReadOnlyList<string> names, string key)
    {
        for (var i = 0; i < names.Count; i++)
            if (string.Equals(names[i], key, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>JSON 数组 → ValueTuple：按位置递归转换（[min, max, "#FF9E9E9E"]）。</summary>
    private static object ConvertValueTuple(JsonElement array, Type target)
    {
        var fields = target.GetFields(BindingFlags.Public | BindingFlags.Instance);
        var items = array.EnumerateArray().ToList();
        if (items.Count != fields.Length)
            throw new InvalidOperationException(
                $"{target.Name} 需要 {fields.Length} 个元素，收到 {items.Count} 个");
        var args = new object?[fields.Length];
        for (var i = 0; i < fields.Length; i++)
            args[i] = Convert(items[i], fields[i].FieldType);
        return Activator.CreateInstance(target, args)!;
    }

    /// <summary>
    /// JSON 对象 → ValueTuple：有声明名时按键名定位（{"min":0,"max":100,"color":"#FF000000"}，
    /// 也接受 item1..N）；没有声明名（裸 ValueTuple）退回「键出现顺序 = 元组位置」。
    /// </summary>
    /// <remarks>
    /// 声明名匹配是主路径：agent 送的 JSON 键序不保证是声明序（很多序列化器按字母序输出），
    /// 按顺序映射会把 color 塞进 double 字段。
    /// </remarks>
    private static object ConvertValueTupleFromObject(JsonElement obj, Type target, IReadOnlyList<string>? names)
    {
        var fields = target.GetFields(BindingFlags.Public | BindingFlags.Instance);
        var useNames = names is { Count: > 0 } && names.Count == fields.Length;
        var args = new object?[fields.Length];
        var filled = new bool[fields.Length];
        var count = 0;

        foreach (var prop in obj.EnumerateObject())
        {
            if (count >= fields.Length)
                throw new InvalidOperationException($"{target.Name} 只有 {fields.Length} 个字段，JSON 对象键更多");

            var index = count;
            if (useNames)
            {
                index = IndexOfName(names!, prop.Name);
                if (index < 0 && prop.Name.StartsWith("item", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(prop.Name[4..], out var n) && n >= 1 && n <= fields.Length)
                    index = n - 1;
                if (index < 0)
                    throw new InvalidOperationException(
                        $"字段 '{prop.Name}' 不属于 {target.Name}（声明名: {string.Join("/", names!)}）");
            }
            if (filled[index])
                throw new InvalidOperationException($"{target.Name} 第 {index + 1} 个字段被赋值了两次");

            args[index] = Convert(prop.Value, fields[index].FieldType);
            filled[index] = true;
            count++;
        }

        if (count < fields.Length)
            throw new InvalidOperationException($"{target.Name} 需要 {fields.Length} 个字段，只收到 {count} 个");
        return Activator.CreateInstance(target, args)!;
    }

    /// <summary>
    /// 集合 → <c>List&lt;T&gt;</c> 或 <c>T[]</c>（元素递归走本类转换，因此颜色/枚举/数值元素同样支持）。
    /// </summary>
    private static bool TryConvertCollection(System.Collections.IEnumerable items, Type target, out object? result,
        IReadOnlyList<string>? tupleNames = null)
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

        // tupleNames 是属性上的声明名：List<(a,b)> 时即元素元组的名字；元素不是元组时忽略
        var elementNames = IsValueTuple(elementType) ? tupleNames : null;
        foreach (var item in items)
            list.Add(Convert(item, elementType, elementNames));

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
