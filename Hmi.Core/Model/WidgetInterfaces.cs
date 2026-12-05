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
    /// 直接地址模式下的固定元素偏移（0=不偏移）。最终地址 =
    /// <see cref="DirectAddress"/> 按「固定偏移 + 索引变量值」个元素宽度移动。
    /// </summary>
    int DirectAddressOffset => 0;

    /// <summary>
    /// 直接地址模式下的索引变量（变量表 FullName）：运行时取它的整数值叠加到偏移上，
    /// 让一组控件跟着同一个索引移动（威纶通索引寄存器风格）。
    /// </summary>
    string? DirectAddressOffsetTag => null;

    /// <summary>
    /// 运行时生效的直接地址：偏移解析后的地址；尚未解析（设计期/未启用偏移）时退回
    /// <see cref="DirectAddress"/>。读写与轮询必须统一用这个值，否则会"显示对了但写错地址"。
    /// </summary>
    string? EffectiveDirectAddress => DirectAddress;

    /// <summary>
    /// 由运行时写入偏移解析后的地址。默认空实现：直接实现本接口的插件控件不启用偏移也能正常工作。
    /// </summary>
    void SetResolvedDirectAddress(string? address) { }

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
            var address = EffectiveDirectAddress;
            if (string.IsNullOrEmpty(address)) return null;
            return string.IsNullOrEmpty(DirectDeviceId) ? address : $"{DirectDeviceId}|{address}";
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

/// <summary>复合控件的写入模式（与 Hmi.Controls 的 ButtonWriteMode 语义对齐；定义在 Core 供插件与通用接线使用）</summary>
public enum WidgetWriteMode
{
    /// <summary>点击写 true。</summary>
    SetTrue = 0,
    /// <summary>点击写 false。</summary>
    SetFalse = 1,
    /// <summary>点击读当前值翻转写。</summary>
    Toggle = 2,
    /// <summary>自复位：按下写 true，松开（或移出）写 false。</summary>
    Momentary = 3,
}

/// <summary>一条点击写值动作的描述（由控件数据解析出的快照，Runtime 据此通用接线）</summary>
public sealed class WidgetWriteAction
{
    /// <summary>承载点击的视觉元素 Tag（渲染工厂里给对应 Button 打上，Runtime 按 Tag 定位挂事件）</summary>
    public string ElementTag { get; init; } = "";

    /// <summary>写入目标：变量名（变量模式）。为空表示该输出未配置，接线时跳过。</summary>
    public string BindingKey { get; init; } = "";

    /// <summary>写入模式</summary>
    public WidgetWriteMode Mode { get; init; } = WidgetWriteMode.SetTrue;

    /// <summary>数据类型（变量模式下写入时会按变量表声明的类型覆盖）</summary>
    public DataType DataType { get; init; } = DataType.Bool;
}

/// <summary>
/// 可写控件扩展点：声明点击写值动作，由 Runtime 的 RegisterWidgetEvents 统一接线（内置与插件控件通用）。
/// 用法：控件实现本接口返回动作清单，渲染工厂里给承载点击的 Button 打上对应的 ElementTag；
/// 权限闸门/乐观更新/写入抑制/后台下发由 Runtime 的 PerformWrite 统一处理。
/// </summary>
public interface IWriteActionSource
{
    /// <summary>当前控件配置的全部写值动作（画面接线时调用；未配置输出的动作返回空 BindingKey 由接线方跳过）</summary>
    IEnumerable<WidgetWriteAction> GetWriteActions();
}

/// <summary>
/// 多绑定控件扩展点：声明主绑定（IHasDataBinding）之外的额外轮询变量。
/// 收集口径与 Bars/Slices/TagNames 一致：始终为变量模式（直接地址不参与画面级轮询收集）。
/// 典型用户：气缸等复合控件的两个到位信号。
/// </summary>
public interface IExtraTagNamesSource
{
    /// <summary>额外轮询的变量名（空串由收集方忽略）</summary>
    IEnumerable<string> GetExtraTagNames();
}
