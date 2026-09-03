using System.Windows;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>控件属性定义——用于属性面板动态生成编辑器</summary>
public sealed class PropertyDef
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string? Description { get; init; }
    public string Category { get; init; } = "通用";
    public Type PropertyType { get; init; } = typeof(string);
    public object? DefaultValue { get; init; }

    /// <summary>编辑器类型：TextBox / ComboBox / ColorPicker / CheckBox / Numeric / Slider</summary>
    public string Editor { get; set; } = "TextBox";

    /// <summary>编辑器附加参数（如 ComboBox 的选项列表、Numeric 的 Min/Max）</summary>
    public object? EditorParams { get; set; }

    /// <summary>属性在面板中的排序值（越小越靠前，默认 0）</summary>
    public int SortOrder { get; init; }
}

/// <summary>控件类型 Schema——定义控件显示名、分类、图标、属性列表、渲染工厂（与技术方案 §5.2 对齐）</summary>
public sealed class WidgetSchema
{
    /// <summary>工具箱显示名（如 "按钮"）</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>分类（如 "基础图元"、"指示类"、"输入类"、"数据显示"、"图表"、"系统"）</summary>
    public string Category { get; init; } = "通用";

    /// <summary>FontAwesome 图标键名（如 "CheckSquare"）</summary>
    public string IconKey { get; init; } = "Circle";

    /// <summary>控件 CLR 类型</summary>
    public Type WidgetType { get; init; } = typeof(RectangleWidget);

    /// <summary>
    /// 类型鉴别名（多态 JSON 的 <c>$type</c> 值）。内置控件形如 "AnalogClock"，
    /// 第三方插件形如 "MyGauge"。注册表以此为主键，替代封闭的 WidgetType 枚举。
    /// （set 访问器供 <see cref="WidgetRegistry.RegisterSchema"/> 在 Schema 未自带值时回填，保证查表一致。）
    /// </summary>
    public string Discriminator { get; set; } = "";

    /// <summary>
    /// 渲染工厂：(渲染器实例, 控件数据, 是否设计态) → WPF 元素。
    /// 渲染器实例入参用于复用其本地化解析（<c>T()</c>）与设计态助手（<c>SafeDesign</c>），
    /// 从而让内置渲染方法保持实例方法、绘制代码零改动。
    /// </summary>
    public Func<ScreenRenderer, Widget, bool, FrameworkElement>? RenderFactory { get; init; }

    /// <summary>
    /// 运行时数值刷新委托（可选，插件控件专用）。
    /// <para>
    /// 由 Runtime 的 <c>UpdateWidgetValue</c> 在按控件类型的 switch 未命中时（即内置控件之外）回退调用，
    /// 这样第三方控件无需修改 Runtime 主体，就能在 200ms 轮询中刷新自己的数值。
    /// </para>
    /// </summary>
    /// <param name="fe">本控件渲染出的 WPF 元素（即 RenderFactory 的返回值）</param>
    /// <param name="widget">控件数据</param>
    /// <param name="bindingKey">已解析好的绑定 Key（<c>IHasDataBinding.GetBindingKey()</c>），可能为 null</param>
    /// <param name="values">本轮 TagCache 值快照（按 bindingKey 取 <see cref="TagValue"/>）</param>
    public Action<FrameworkElement, Widget, string?, IReadOnlyDictionary<string, TagValue>>? ValueUpdater { get; init; }

    /// <summary>属性定义列表</summary>
    public List<PropertyDef> Properties { get; init; } = new();

    /// <summary>创建默认 Widget 实例的工厂</summary>
    public Func<Widget>? DefaultFactory { get; init; }

    /// <summary>IconKey 对应的 FA7 Unicode 码点（用于工具箱图标渲染），找不到时兜底实心圆</summary>
    public string IconGlyphUnicode
    {
        get
        {
            var field = typeof(IconGlyph).GetField(IconKey,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (field != null && field.FieldType == typeof(string) && field.IsLiteral)
                return (string)field.GetValue(null)!;
            return "\uf111"; // 兜底：实心圆
        }
    }
}
