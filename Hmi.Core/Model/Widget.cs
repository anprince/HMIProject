using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Hmi.Core;

/// <summary>控件基类——纯数据模型，不含渲染</summary>
public abstract class Widget : INotifyPropertyChanged, IRotatable
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    // ─── 通用 ───
    [Category("通用")]
    [Description("控件唯一标识符")]
    [Browsable(false)]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [Category("通用")]
    [Description("控件名称（用于查找和识别）")]
    public string Name { get; set; } = "";

    [Category("通用")]
    [Description("是否可见")]
    public bool Visible { get; set; } = true;

    [Category("通用")]
    [Description("是否锁定（锁定后不可选中和移动）")]
    public bool Locked { get; set; }

    [Category("通用")]
    [Description("悬浮提示文本（不填则显示 TooltipKey 对应翻译）")]
    public string? TooltipText { get; set; }

    [Category("通用")]
    [Description("所属图层标识")]
    [Browsable(false)]
    public string? LayerId { get; set; }

    [Category("通用")]
    [Description("提示文本的国际化Key")]
    [Browsable(false)]
    public string? TooltipKey { get; set; }

    // ─── 布局 ───
    [Category("布局")]
    [Description("X坐标（像素）")]
    public double X { get; set; }

    [Category("布局")]
    [Description("Y坐标（像素）")]
    public double Y { get; set; }

    [Category("布局")]
    [Description("控件宽度（像素）")]
    public double Width { get; set; } = 100;

    [Category("布局")]
    [Description("控件高度（像素）")]
    public double Height { get; set; } = 40;

    [Category("布局")]
    [Description("旋转角度（度）")]
    public double Rotation { get; set; }

    [Category("布局")]
    [Description("层级顺序（数值越大越靠前）")]
    public int ZIndex { get; set; }

    // ─── 外观 ───
    [Category("外观")]
    [Description("不透明度（0~1，1为完全不透明）")]
    public double Opacity { get; set; } = 1;

    // ─── 安全 ───
    [Category("安全")]
    [Description("最低访问安全级别（0=无限制）")]
    public int MinSecurityLevel { get; set; }

    /// <summary>控件绑定的脚本 ID 列表——当控件事件触发时执行（如 Button 点击）</summary>
    [Category("行为")]
    [Description("绑定的脚本ID列表（控件事件触发时执行）")]
    [Browsable(false)]
    public List<string> ScriptTriggers { get; set; } = new();

    /// <summary>控件绑定列表——将 PLC 变量绑定到控件属性</summary>
    [Browsable(false)]
    public List<TagBinding> Bindings { get; set; } = new();



    /// <summary>深拷贝控件——新 Id，拷贝所有公共可读写属性和 Bindings 集合</summary>
    public Widget DeepClone()
    {
        var type = GetType();
        var clone = (Widget)Activator.CreateInstance(type)!;
        clone.Id = Guid.NewGuid().ToString();

        // 反射拷贝基类 + 子类所有公共可读写属性（跳过 Id）
        foreach (var prop in type.GetProperties())
        {
            if (prop.Name == nameof(Id) || !prop.CanRead || !prop.CanWrite) continue;
            prop.SetValue(clone, DeepCopyValue(prop.GetValue(this)));
        }

        // 深拷贝 Bindings 列表
        clone.Bindings = Bindings.Select(b => new TagBinding
        {
            Property = b.Property,
            TagName = b.TagName,
            Mode = b.Mode
        }).ToList();

        return clone;
    }

    /// <summary>
    /// 属性值深拷贝。集合属性必须换新容器——否则复制/粘贴、克隆画面后，原控件与克隆共享同一列表，
    /// 任何一方原地增删（组容器的 Children、趋势的 TagNames、表格的 CellTexts…）都会同时改掉另一方。
    /// 元素级拷贝规则：<see cref="Widget"/> → DeepClone()；提供公共无参 <c>Clone()</c> 的可变类
    /// （BarItem/PieSlice 等）→ 调用之；结构/字符串等不可变元素直接装入新列表（语义即拷贝）。
    /// 新增带可变集合元素的控件时，请给元素类补一个 <c>Clone()</c>。
    /// </summary>
    private static object? DeepCopyValue(object? value)
    {
        switch (value)
        {
            case null:
            case string _:
                return value;
            case byte[] bytes:
                return bytes.Clone();
            case IList list when list.GetType().IsGenericType
                && list.GetType().GetGenericTypeDefinition() == typeof(List<>):
            {
                var copy = (IList)Activator.CreateInstance(list.GetType())!;
                foreach (var item in list)
                    copy.Add(DeepCopyCollectionElement(item));
                return copy;
            }
            default:
                return value;
        }
    }

    private static object? DeepCopyCollectionElement(object? item)
    {
        switch (item)
        {
            case null:
                return null;
            case Widget widget:
                return widget.DeepClone();
            default:
                // 可变引用元素按约定提供公共无参 Clone()；其余（结构/字符串）引用即拷贝
                var cloneMethod = item.GetType().GetMethod("Clone", Type.EmptyTypes);
                return cloneMethod != null ? cloneMethod.Invoke(item, null) : item;
        }
    }
}

/// <summary>变量绑定——将 PLC 变量绑定到控件属性</summary>
public sealed class TagBinding
{
    [Description("绑定的控件属性名")]
    public string Property { get; set; } = "";
    [Description("PLC变量名")]
    public string TagName { get; set; } = "";
    [Description("绑定模式：Read=只读 / Write=只写 / ReadWrite=读写")]
    public BindingMode Mode { get; set; } = BindingMode.Read;
}

/// <summary>绑定模式</summary>
public enum BindingMode { Read, Write, ReadWrite }
