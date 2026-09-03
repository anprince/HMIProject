using System.ComponentModel;

namespace Hmi.Controls;

/// <summary>
/// Widget 属性编辑器特性 — 指定属性在 PropertyGrid 中使用的编辑器类型及其参数。
/// 不指定则使用默认编辑器（TextBox / 根据类型自动推断 CheckBox/Enum 等）。
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public class WidgetEditorAttribute : Attribute
{
    /// <summary>编辑器类型：ColorPicker / Numeric / ComboBox / CheckBox / DeviceSelector / Slider</summary>
    public string Editor { get; }

    // ─── Numeric 参数 ───
    public double Min { get; set; } = double.NaN;
    public double Max { get; set; } = double.NaN;
    public double Step { get; set; } = double.NaN;

    // ─── ComboBox 参数 ───
    public string[]? Options { get; set; }

    public WidgetEditorAttribute(string editor)
    {
        Editor = editor;
    }

    /// <summary>将特性参数转换为 EditorParams 匿名对象（与现有 PropertyDef.EditorParams 兼容）</summary>
    public object? ToEditorParams()
    {
        return Editor switch
        {
            "Numeric" => new
            {
                Min = !double.IsNaN(Min) ? Min : (object?)null,
                Max = !double.IsNaN(Max) ? Max : (object?)null,
                Step = !double.IsNaN(Step) ? Step : (object?)null,
            },
            "ComboBox" when Options is { Length: > 0 } => Options,
            _ => null,
        };
    }
}
