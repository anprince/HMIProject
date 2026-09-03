using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>数据绑定控件中间基类——实现 IHasDataBinding，避免14个控件各自重复声明5个属性</summary>
public abstract class DataBoundWidget : Widget, IHasDataBinding
{
    private DataSourceType _dataSource = DataSourceType.Variable;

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

    /// <summary>
    /// 获取运行时缓存 Key：按 DataSource 选择器路由——变量模式返回 TagName（FullName，已唯一），
    /// 直接地址模式返回复合 key "deviceId|address"（DirectDeviceId 为空时退化为 address），
    /// 与 PollEngine 生成的虚拟 Tag 名（DeviceId 非空才加前缀）完全对齐，保证同名地址跨设备互不覆盖。
    /// </summary>
    public string? GetBindingKey()
    {
        if (DataSource == DataSourceType.DirectAddress)
        {
            if (string.IsNullOrEmpty(DirectAddress)) return null;
            return string.IsNullOrEmpty(DirectDeviceId) ? DirectAddress : $"{DirectDeviceId}|{DirectAddress}";
        }
        return !string.IsNullOrEmpty(TagName) ? TagName : null;
    }
}
