using System.ComponentModel;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Plugins.Sample.Widgets;

/// <summary>
/// 示例插件控件：产出计数卡片（工业现场常见的「计划产量 / 实际产出」看板单元）。
/// <para>
/// 这是<see cref="Hmi.Controls"/> 之外、由第三方插件程序集提供的控件范例，遵守同样的铁律：
/// <b>本类只有数据，一行 WPF 绘制都没有</b>；渲染与运行时刷新分别由
/// <see cref="OutputCounterRenderer.Render"/> 与 <see cref="OutputCounterRenderer.Update"/> 提供，
/// 在 <see cref="SampleWidgetModule"/> 中一并注册进 <see cref="WidgetRegistry"/>。
/// </para>
/// 继承 <see cref="DataBoundWidget"/> 是必须的：Runtime 的按需轮询扫描依赖
/// <see cref="IHasDataBinding"/>，不实现该接口的控件不会被轮询，运行态永远拿不到值。
/// </summary>
public sealed class OutputCounterWidget : DataBoundWidget, IHasBorder, IHasFont
{
    public OutputCounterWidget()
    {
        // 计数卡片默认竖高一些，避免沿用基类 100×40 被压扁
        Width = 180;
        Height = 90;
    }

    // ─── 内容 ───

    [Category("内容"), DisplayName("标题"), Description("卡片标题，如「今日产出」")]
    public string Title { get; set; } = "今日产出";

    [Category("内容"), DisplayName("当前值"), Description("设计态预览值；运行态由绑定变量/直接地址覆盖")]
    public double Value { get; set; }

    [Category("内容"), DisplayName("目标值"), Description("计划产量，用于计算达成率（<=0 表示不显示达成率）")]
    public int Target { get; set; } = 100;

    [Category("内容"), DisplayName("单位"), Description("数值后缀，如 件/PCS")]
    public string Unit { get; set; } = "件";

    [Category("内容"), DisplayName("显示达成率"), Description("是否在数值下方显示「达成率 xx%」")]
    public bool ShowProgress { get; set; } = true;

    [Category("内容"), DisplayName("达标颜色"), Description("达成率 >=100% 时数值的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ReachedColor { get; set; } = new(255, 46, 160, 67);

    // ─── 外观 ───

    [Category("外观"), DisplayName("数值颜色"), Description("未达标时数值的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ValueColor { get; set; } = new(255, 45, 130, 210);

    [Category("外观"), DisplayName("标题颜色"), Description("标题文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TitleColor { get; set; } = new(255, 120, 130, 145);

    [Category("外观"), DisplayName("数值字号"), Description("数值文字大小"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double ValueFontSize { get; set; } = 30;

    [Category("外观"), DisplayName("标题字号"), Description("标题文字大小"), WidgetEditor("Numeric", Min = 6, Max = 200)]
    public double TitleFontSize { get; set; } = 13;

    [Category("外观"), DisplayName("小数位"), Description("数值保留的小数位数"), WidgetEditor("Numeric", Min = 0, Max = 4)]
    public int Decimals { get; set; }

    // ─── IHasFont ───

    [Category("外观"), Description("字体名称")]
    public string? FontFamily { get; set; }

    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; } = WidgetFontWeight.Bold;

    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; } = WidgetFontStyle.Normal;

    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; } = WidgetTextAlignment.Center;

    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; } = WidgetVerticalAlignment.Center;

    // ─── IHasBorder ───

    [Category("外观"), DisplayName("背景色"), Description("卡片背景色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; } = new(255, 250, 251, 253);

    [Category("外观"), DisplayName("边框颜色"), Description("卡片边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; } = new(255, 214, 219, 227);

    [Category("外观"), DisplayName("边框宽度"), Description("卡片边框宽度（0 为无边框）")]
    public double BorderThickness { get; set; } = 1;

    [Category("外观"), DisplayName("圆角半径"), Description("卡片圆角半径（0 为直角）")]
    public double BorderRadius { get; set; } = 8;
}
