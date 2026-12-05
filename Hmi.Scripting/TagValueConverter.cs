using System.Globalization;

namespace Hmi.Scripting;

/// <summary>
/// Tags 静态包装类的取值转换器：生成代码的 getter 统一走这里。
/// 缓存里的原始值类型由驱动/写入路径决定，可能与变量定义类型不完全一致
/// （如驱动返回 int 而变量定义是 Int16），生成代码若直接拆箱强转会抛
/// InvalidCastException 使整个脚本失败——这里按"类型匹配 → ChangeType 兜底 →
/// 失败回默认值"三级处理，保证 getter 永不抛异常。
/// </summary>
public static class TagValueConverter
{
    public static T Get<T>(Hmi.Core.IScriptHost? host, string tagName, T defaultValue)
    {
        var value = host?.ReadTagValue(tagName);
        if (value is T typed) return typed;
        if (value == null) return defaultValue;

        var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            return (T)Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture)!;
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return defaultValue;
        }
    }
}
