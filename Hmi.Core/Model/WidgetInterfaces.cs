namespace Hmi.Core;

/// <summary>具备边框属性能力的控件接口</summary>
public interface IHasBorder
{
    /// <summary>控件背景色</summary>
    ColorArgb? BackgroundColor { get; set; }
    /// <summary>边框颜色</summary>
    ColorArgb? BorderBrush { get; set; }
    /// <summary>边框宽度（像素，0 为无边框）</summary>
    double BorderThickness { get; set; }
    /// <summary>圆角半径（像素，0 为直角）</summary>
    double BorderRadius { get; set; }
}

/// <summary>具备字体属性能力的控件接口</summary>
public interface IHasFont
{
    /// <summary>字体名称（如 Microsoft YaHei、Consolas）</summary>
    string? FontFamily { get; set; }
    /// <summary>字体粗细</summary>
    WidgetFontWeight FontWeight { get; set; }
    /// <summary>字体样式</summary>
    WidgetFontStyle FontStyle { get; set; }
    /// <summary>水平文本对齐方式</summary>
    WidgetTextAlignment TextAlignment { get; set; }
    /// <summary>垂直对齐方式</summary>
    WidgetVerticalAlignment VerticalAlignment { get; set; }
}

/// <summary>
/// 控件带有可测量的显示文本——用于按文本内容自动调整尺寸。
/// </summary>
/// <remarks>
/// 典型场景：标签的文字比控件宽度长时会被裁掉。实现本接口的控件可以由调用方
/// （如自动化工具）按文本量算所需尺寸并自动撑开。
/// 测量口径见 <c>Hmi.Controls.WidgetTextSizer</c>，它刻意与渲染端保持一致。
/// </remarks>
public interface IHasMeasurableText
{
    /// <summary>显示文本</summary>
    string Text { get; set; }

    /// <summary>字号（DIP）</summary>
    double FontSize { get; set; }
}

/// <summary>具备数据绑定能力的控件接口</summary>
public interface IHasDataBinding
{
    /// <summary>数据来源：变量（从工程变量表读取）或直接地址（直连PLC）</summary>
    DataSourceType DataSource { get; set; }
    /// <summary>绑定的PLC变量名</summary>
    string TagName { get; set; }
    /// <summary>直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为"直接地址"时生效</summary>
    string? DirectAddress { get; set; }
    /// <summary>直接地址模式下的数据类型（默认Int16）</summary>
    DataType? DirectDataType { get; set; }
    /// <summary>直接地址模式下的目标设备ID（不填则使用工程首个设备）</summary>
    string? DirectDeviceId { get; set; }

    /// <summary>
    /// 获取运行时缓存 Key：按 DataSource 选择器路由——变量模式返回 TagName（FullName，已唯一），
    /// 直接地址模式返回复合 key "deviceId|address"（DirectDeviceId 为空时退化为 address）。
    /// 复合 key 保证相同 PLC 地址在不同设备上的控件能各自读到对应设备的值，
    /// 与 PollEngine 生成的虚拟 Tag 名（DeviceId 非空才加前缀）完全对齐。
    /// </summary>
    string? GetBindingKey()
    {
        if (DataSource == DataSourceType.DirectAddress)
        {
            if (string.IsNullOrEmpty(DirectAddress)) return null;
            return string.IsNullOrEmpty(DirectDeviceId) ? DirectAddress : $"{DirectDeviceId}|{DirectAddress}";
        }
        return !string.IsNullOrEmpty(TagName) ? TagName : null;
    }
}

/// <summary>具备交互能力的控件接口（启用/禁用）</summary>
public interface IHasInteraction
{
    /// <summary>是否启用交互（禁用后不响应点击和输入）</summary>
    bool IsEnabled { get; set; }
}
