using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>数据绑定控件中间基类——实现 IHasDataBinding，避免14个控件各自重复声明5个属性</summary>
public abstract class DataBoundWidget : Widget, IHasDataBinding
{
    private DataSourceType _dataSource = DataSourceType.Variable;

    /// <summary>运行时偏移解析后的直接地址（不序列化、不可写，故不会进 JSON/属性面板/深拷贝）。</summary>
    private string? _resolvedDirectAddress;

    [Browsable(false)]
    [Description("数据来源")]
    public virtual DataSourceType DataSource
    {
        get => _dataSource;
        set { if (_dataSource != value) { _dataSource = value; OnPropertyChanged(); } }
    }

    [Browsable(false)]
    [Description("绑定的PLC变量名")]
    public virtual string TagName { get; set; } = "";

    [Browsable(false)]
    [Description("直接PLC地址模式")]
    public virtual string? DirectAddress { get; set; }

    [Browsable(false)]
    [Description("直接地址模式下的数据类型")]
    public virtual DataType? DirectDataType { get; set; }

    [Browsable(false)]
    [Description("直接地址模式下的目标设备ID")]
    public virtual string? DirectDeviceId { get; set; }

    [Category("数据")]
    [DisplayName("地址偏移（元素）")]
    [Description("直接地址模式下的固定元素偏移：最终地址 = 直接地址 +（偏移 + 索引变量值）× 元素宽度。" +
                 "元素宽度按数据类型算：Int16=1 字、Int32/Float=2 字、Bool=1 位。0 表示不偏移")]
    [WidgetEditor("Numeric", Min = -10000, Max = 10000)]
    public int DirectAddressOffset { get; set; }

    [Category("数据")]
    [DisplayName("偏移索引变量")]
    [Description("可选：绑定一个变量作为运行时索引，其整数值叠加到地址偏移上，让控件跟随索引移动" +
                 "（如分页/选择工位时同一批控件读数组的不同元素）")]
    [WidgetEditor("TagPicker")]
    public string? DirectAddressOffsetTag { get; set; }

    /// <summary>
    /// 运行时生效的直接地址：偏移解析后的地址；尚未解析时退回基地址。
    /// </summary>
    public string? EffectiveDirectAddress => _resolvedDirectAddress ?? DirectAddress;

    /// <summary>由运行时（<c>AddressOffsetResolver</c>）写入偏移解析后的地址。</summary>
    public void SetResolvedDirectAddress(string? address) => _resolvedDirectAddress = address;

    /// <summary>
    /// 获取运行时缓存 Key：按 DataSource 选择器路由——变量模式返回 TagName（FullName，已唯一），
    /// 直接地址模式返回复合 key "deviceId|address"（DirectDeviceId 为空时退化为 address），
    /// 地址取 <see cref="EffectiveDirectAddress"/>（已含地址偏移）。
    /// 复合 key 保证相同 PLC 地址在不同设备上的控件能各自读到对应设备的值，
    /// 与 PollEngine 生成的虚拟 Tag 名（DeviceId 非空才加前缀）完全对齐，保证同名地址跨设备互不覆盖。
    /// </summary>
    public string? GetBindingKey()
    {
        if (DataSource == DataSourceType.DirectAddress)
        {
            var address = EffectiveDirectAddress;
            if (string.IsNullOrEmpty(address)) return null;
            return string.IsNullOrEmpty(DirectDeviceId) ? address : $"{DirectDeviceId}|{address}";
        }
        return !string.IsNullOrEmpty(TagName) ? TagName : null;
    }
}
