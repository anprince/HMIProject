using System.Reflection;

namespace Hmi.Core;

/// <summary>
/// 旧工程文本迁移：把控件字面量里写死的 <c>@lang:key</c> 搬进显式 <c>*Key</c> 字段。
/// </summary>
/// <remarks>
/// <para>
/// 早期多语言只支持"文本属性里手写前缀"，属性面板既看不到 Key、也没法校验。现在改为显式字段
/// （<c>TextKey</c> / <c>OnTextKey</c> / <c>OffTextKey</c> / 已有的 <c>TooltipKey</c>），
/// 打开旧工程时在这里一次性搬过去，之后渲染只认字段。
/// </para>
/// <para>
/// 约定：<c>Text → TextKey</c>、<c>OnText → OnTextKey</c>，以及"去掉 Text 后缀再拼 Key"
/// （<c>TooltipText → TooltipKey</c>）。找不到对应 Key 字段的属性（如表格的 <c>HeaderTexts</c>）
/// 原样保留，渲染端仍按前缀解析，不丢数据。
/// </para>
/// <para>
/// 幂等：迁移会清空原字面量，第二次执行改动为 0，因此"打开但不保存"也不会出错。
/// </para>
/// </remarks>
public static class WidgetTextKeyMigration
{
    private const string Prefix = "@lang:";

    /// <summary>迁移整个工程，返回改动条数。</summary>
    public static int Apply(Project? project)
    {
        if (project?.Screens == null) return 0;

        var count = 0;
        foreach (var screen in project.Screens)
            count += MigrateWidgets(screen?.Widgets);
        return count;
    }

    /// <summary>迁移一组控件（递归组容器），返回改动条数。</summary>
    public static int MigrateWidgets(IEnumerable<Widget>? widgets)
    {
        if (widgets == null) return 0;

        var count = 0;
        foreach (var widget in widgets)
        {
            if (widget == null) continue;
            count += MigrateWidget(widget);
            count += MigrateWidgets(GetChildWidgets(widget));
        }
        return count;
    }

    /// <summary>迁移单个控件的字符串属性，返回改动条数。</summary>
    public static int MigrateWidget(Widget widget)
    {
        var count = 0;

        foreach (var prop in widget.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.PropertyType != typeof(string) || !prop.CanRead || !prop.CanWrite) continue;
            if (prop.GetIndexParameters().Length > 0) continue;
            if (prop.GetValue(widget) is not string text) continue;
            if (!text.StartsWith(Prefix, StringComparison.Ordinal)) continue;

            var key = text[Prefix.Length..].Trim();
            if (key.Length == 0) continue;

            var keyProp = FindKeyProperty(widget.GetType(), prop.Name);
            if (keyProp == null || !keyProp.CanRead || !keyProp.CanWrite) continue;
            if (keyProp.GetValue(widget) is string existing && !string.IsNullOrWhiteSpace(existing)) continue;

            keyProp.SetValue(widget, key);
            prop.SetValue(widget, "");
            count++;
        }

        return count;
    }

    /// <summary>
    /// 找与文本属性配对的关键字字段：先 <c>{名}Key</c>，再"去掉 Text 后缀 + Key"。
    /// </summary>
    private static PropertyInfo? FindKeyProperty(Type widgetType, string textPropertyName)
    {
        var direct = widgetType.GetProperty(textPropertyName + "Key",
            BindingFlags.Public | BindingFlags.Instance);
        if (direct?.PropertyType == typeof(string)) return direct;

        if (textPropertyName.EndsWith("Text", StringComparison.Ordinal) && textPropertyName.Length > 4)
        {
            var stripped = widgetType.GetProperty(textPropertyName[..^4] + "Key",
                BindingFlags.Public | BindingFlags.Instance);
            if (stripped?.PropertyType == typeof(string)) return stripped;
        }

        return null;
    }

    /// <summary>组容器等"持有子控件集合"的属性（如 <c>Children</c>）。</summary>
    private static IEnumerable<Widget> GetChildWidgets(Widget widget)
    {
        foreach (var prop in widget.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            if (!typeof(IEnumerable<Widget>).IsAssignableFrom(prop.PropertyType)) continue;
            if (prop.GetValue(widget) is not IEnumerable<Widget> children) continue;

            foreach (var child in children)
                if (child != null) yield return child;
        }
    }
}
