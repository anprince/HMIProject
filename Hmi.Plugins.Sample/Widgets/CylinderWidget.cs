using System.ComponentModel;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Plugins.Sample.Widgets;

/// <summary>
/// 示例插件控件：气缸操作（双输出控制 + 双到位显示 + 位置动画一体的复合元件）。
/// <para>
/// 对应典型的"双电控阀气缸"回路，输出采用<b>成对置位/复位</b>写法：
/// 「去原位」= 置位去原位输出 + 复位去工位输出；「去工位」相反。
/// 本类演示第三方插件控件的两种进阶扩展点：
/// <list type="number">
/// <item><see cref="IWriteActionSource"/> —— 点击写值：Runtime 按返回的动作清单通用接线，
/// 渲染工厂里给承载点击的 Button 打上对应 ElementTag 即可，无需修改 Runtime；
/// 一个按钮可挂多条动作（共用 ElementTag），点击时依次下发。</item>
/// <item><see cref="IExtraTagNamesSource"/> —— 多绑定轮询：到位信号与输出经画面级变量收集
/// 进入轮询，由 <see cref="CylinderRenderer.Update"/> 刷新活塞位置与指示灯。</item>
/// </list>
/// </para>
/// 绑定均为变量模式（与 Bars/Slices 的收集口径一致）；刻意不继承 DataBoundWidget——
/// 本控件没有"主绑定"概念，具名绑定字段在属性面板上语义更直白。
/// </summary>
public sealed class CylinderWidget : Widget, IHasBorder, IHasInteraction, IWriteActionSource, IExtraTagNamesSource
{
    public CylinderWidget()
    {
        Width = 280;
        Height = 168;
        IsEnabled = true;
    }

    // ─── 数据：两个输出（成对置位/复位写）+ 两个到位信号（读）───

    [Category("数据"), DisplayName("去原位输出"), Description("点击「去原位」时置位的变量（双电控阀去原位线圈），同时自动复位去工位输出"), WidgetEditor("TagPicker")]
    public string GoHomeTag { get; set; } = "";

    [Category("数据"), DisplayName("去工位输出"), Description("点击「去工位」时置位的变量（双电控阀去工位线圈），同时自动复位去原位输出"), WidgetEditor("TagPicker")]
    public string GoWorkTag { get; set; } = "";

    [Category("数据"), DisplayName("原位到位信号"), Description("原位磁性开关（或中间继电器）变量，为 true 表示活塞在原位"), WidgetEditor("TagPicker")]
    public string HomeSensorTag { get; set; } = "";

    [Category("数据"), DisplayName("工位到位信号"), Description("工位磁性开关（或中间继电器）变量，为 true 表示活塞在工位"), WidgetEditor("TagPicker")]
    public string WorkSensorTag { get; set; } = "";

    // ─── 设计态预览（运行态由到位信号覆盖）───

    [Category("内容"), DisplayName("预览·原位亮"), Description("设计态原位指示灯预览；运行态由到位信号决定")]
    public bool DesignHomeOn { get; set; } = true;

    [Category("内容"), DisplayName("预览·工位亮"), Description("设计态工位指示灯预览；运行态由到位信号决定")]
    public bool DesignWorkOn { get; set; }

    // ─── 外观 ───

    [Category("外观"), DisplayName("缸体颜色"), Description("缸筒金属渐变的基准色（自动派生顶面高光与暗部）"), WidgetEditor("ColorPicker")]
    public ColorArgb BodyColor { get; set; } = new(255, 60, 80, 100);

    [Category("外观"), DisplayName("活塞颜色"), Description("活塞金属渐变的基准色"), WidgetEditor("ColorPicker")]
    public ColorArgb PistonColor { get; set; } = new(255, 91, 113, 134);

    [Category("外观"), DisplayName("原位亮色"), Description("原位到位信号为 true 时指示灯与指示芯片的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OnColor { get; set; } = new(255, 47, 214, 166);

    [Category("外观"), DisplayName("工位亮色"), Description("工位到位信号为 true 时指示灯与指示芯片的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb WorkOnColor { get; set; } = new(255, 255, 176, 46);

    [Category("外观"), DisplayName("到位灭色"), Description("到位信号为 false 时指示灯颜色（深色面板下应为暗色）"), WidgetEditor("ColorPicker")]
    public ColorArgb OffColor { get; set; } = new(255, 42, 57, 71);

    [Category("外观"), DisplayName("动作提示色"), Description("活塞移动中（无到位信号）提示文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb MovingColor { get; set; } = new(255, 255, 176, 46);

    [Category("外观"), DisplayName("文字颜色"), Description("原位/工位标签文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb TextColor { get; set; } = new(255, 169, 188, 205);

    // ─── IHasBorder ───

    [Category("外观"), DisplayName("背景色"), Description("面板底色（深色工业风默认深蓝，网格与顶部微光自动叠加）"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; } = new(255, 16, 25, 35);

    [Category("外观"), DisplayName("边框颜色"), Description("边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; } = new(255, 34, 48, 62);

    [Category("外观"), DisplayName("边框宽度"), Description("边框宽度（0 为无边框）")]
    public double BorderThickness { get; set; } = 1;

    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径（0 为直角）")]
    public double BorderRadius { get; set; } = 8;

    // ─── IHasInteraction ───

    [Category("通用"), DisplayName("启用交互"), Description("禁用后两个输出按钮不响应点击")]
    public bool IsEnabled { get; set; }

    // ─── IWriteActionSource ───

    /// <summary>
    /// 双电控阀成对写值：去原位 = 置位去原位输出 + 复位去工位输出；去工位相反。
    /// 每个按钮生成两条动作（共用同一 ElementTag，Runtime 通用接线会把两条都挂到该按钮上，
    /// 点击时先后下发）；只绑定一个输出时自动退化为单线圈用法——另一侧动作因未绑定被跳过。
    /// </summary>
    public IEnumerable<WidgetWriteAction> GetWriteActions()
    {
        if (!string.IsNullOrEmpty(GoHomeTag))
            yield return new WidgetWriteAction
            {
                ElementTag = CylinderRenderer.GoHomeButtonTag,
                BindingKey = GoHomeTag,
                Mode = WidgetWriteMode.SetTrue
            };
        if (!string.IsNullOrEmpty(GoWorkTag))
            yield return new WidgetWriteAction
            {
                ElementTag = CylinderRenderer.GoHomeButtonTag,
                BindingKey = GoWorkTag,
                Mode = WidgetWriteMode.SetFalse
            };
        if (!string.IsNullOrEmpty(GoWorkTag))
            yield return new WidgetWriteAction
            {
                ElementTag = CylinderRenderer.GoWorkButtonTag,
                BindingKey = GoWorkTag,
                Mode = WidgetWriteMode.SetTrue
            };
        if (!string.IsNullOrEmpty(GoHomeTag))
            yield return new WidgetWriteAction
            {
                ElementTag = CylinderRenderer.GoWorkButtonTag,
                BindingKey = GoHomeTag,
                Mode = WidgetWriteMode.SetFalse
            };
    }

    // ─── IExtraTagNamesSource ───

    /// <summary>
    /// 四个绑定都进入画面级轮询：两个到位信号驱动显示；
    /// 两个输出也要轮询——写入模式为 Toggle 时 Runtime 需从缓存读当前值取反。
    /// </summary>
    public IEnumerable<string> GetExtraTagNames()
    {
        yield return GoHomeTag;
        yield return GoWorkTag;
        yield return HomeSensorTag;
        yield return WorkSensorTag;
    }
}
