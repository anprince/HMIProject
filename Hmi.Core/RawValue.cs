using System.Globalization;
using System.Text.Json;

namespace Hmi.Core;

/// <summary>
/// 变量 Raw 值的统一安全数值转换工具。
/// <para>
/// <see cref="TagValue.Raw"/> 是 <see cref="object"/>，可能混入两种形态：
/// ① 驱动读回的原生 CLR 数值（bool/int/double/...）；
/// ② 工程 JSON 反序列化时被 System.Text.Json 还原成的 <see cref="JsonElement"/>
///    （典型如 ButtonWidget.WriteValue 这类 object 属性）。
/// </para>
/// <para>
/// 直接对 <see cref="JsonElement"/> 调 <c>Convert.ToInt32/ToDouble</c> 会抛
/// <see cref="InvalidCastException"/>（JsonElement 不实现 IConvertible），导致
/// Runtime 画面刷新崩溃（见 MainWindow.UpdateWidgetValue）。本工具统一兜底。
/// </para>
/// </summary>
public static class RawValue
{
    /// <summary>安全转换为 double，解析失败回退 0。</summary>
    public static double ToDouble(object? value) => ConvertToDouble(value);

    /// <summary>安全转换为 int，解析失败回退 0。</summary>
    public static int ToInt(object? value) => unchecked((int)Math.Round(ConvertToDouble(value)));

    /// <summary>安全转换为 bool（非零为 true）。</summary>
    public static bool ToBool(object? value)
    {
        switch (value)
        {
            case null: return false;
            case bool b: return b;
            case JsonElement je: return JsonElementToBool(je);
            // 字符串字面量与 JsonElement 分支保持一致：先认 true/false，
            // 认不出再按数值走（"1"/"0"）。少了这一支时 "true" 会经
            // ConvertToDouble 落到 0，于是写入 Bool 变量会静默变成 False。
            case string s:
                if (bool.TryParse(s, out var sb)) return sb;
                return ConvertToDouble(s) != 0;
            default: return ConvertToDouble(value) != 0;
        }
    }

    /// <summary>
    /// 将任意 object（含 JsonElement）按目标 DataType 转为真实 CLR 类型的值。
    /// 用于写入侧：把反序列化得到的 JsonElement 清洗成 bool/数值/字符串，
    /// 避免污染 TagCache 或驱动调用。
    /// </summary>
    public static object? Coerce(object? value, DataType dataType)
    {
        switch (dataType)
        {
            case DataType.Bool: return ToBool(value);
            case DataType.Byte: return checked((byte)ToInt(value));
            case DataType.Int16: return checked((short)ToInt(value));
            case DataType.UInt16: return checked((ushort)ToInt(value));
            case DataType.Int32: return ToInt(value);
            case DataType.UInt32: return checked((uint)ToInt(value));
            case DataType.Int64: return (long)Math.Round(ConvertToDouble(value));
            case DataType.UInt64: return checked((ulong)Math.Round(ConvertToDouble(value)));
            case DataType.Float: return (float)ConvertToDouble(value);
            case DataType.Double: return ConvertToDouble(value);
            case DataType.String: return value is JsonElement sj ? sj.GetString() ?? "" : value?.ToString() ?? "";
            case DataType.Raw: return value;
            default: return value;
        }
    }

    /// <summary>
    /// 严格清洗：把外部传入的值（MCP 工具的字符串入参等）按目标类型解析成真实 CLR 值。
    /// 解析不了或超范围返回 <c>false</c>，<b>绝不静默取 0</b>——调用方应据此返回明确的错误，
    /// 而不是把 0 写进设备。
    /// </summary>
    public static bool TryCoerce(object? value, DataType dataType, out object? coerced)
    {
        coerced = null;
        if (value is string s && !CanParse(s, dataType)) return false;

        try
        {
            coerced = Coerce(value, dataType) ?? value;
            return true;
        }
        catch (OverflowException) { return false; }  // 如 99999 写 Int16
        catch (FormatException) { return false; }
    }

    /// <summary>字符串能否按目标类型解析（与 <see cref="Coerce"/> 的取值口径一致）。</summary>
    private static bool CanParse(string s, DataType dataType) => dataType switch
    {
        DataType.String or DataType.Raw => true,
        DataType.Bool => bool.TryParse(s, out _)
                        || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        DataType.Float or DataType.Double =>
            double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out _),
        // 整型族：数值必须无小数部分（"1450.0" 收，"1450.5" 拒），超范围由 Coerce 的 checked 转换兜住
        _ => double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var d)
             && d == Math.Truncate(d),
    };

    private static double ConvertToDouble(object? value)
    {
        switch (value)
        {
            case null: return 0;
            case bool b: return b ? 1 : 0;
            case byte b: return b;
            case short s: return s;
            case ushort us: return us;
            case int i: return i;
            case uint ui: return ui;
            case long l: return l;
            case ulong ul: return ul;
            case float f: return f;
            case double d: return d;
            case decimal m: return (double)m;
            case string s: return double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var sr) ? sr : 0;
            case JsonElement je: return JsonElementToDouble(je);
            default: return 0;
        }
    }

    private static double JsonElementToDouble(JsonElement je)
    {
        switch (je.ValueKind)
        {
            case JsonValueKind.True: return 1;
            case JsonValueKind.False: return 0;
            case JsonValueKind.Number:
                return je.TryGetDouble(out var d) ? d
                    : je.TryGetInt64(out var l) ? l : 0;
            case JsonValueKind.String:
                var s = je.GetString();
                return double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var sr) ? sr : 0;
            default: return 0;
        }
    }

    private static bool JsonElementToBool(JsonElement je)
    {
        switch (je.ValueKind)
        {
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number: return je.GetDouble() != 0;
            case JsonValueKind.String:
                var s = je.GetString();
                if (bool.TryParse(s, out var b)) return b;
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d != 0;
            default: return false;
        }
    }
}
