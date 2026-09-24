using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 工业设备类 ----

/// <summary>
/// 切换开关控件：带质感外沿的表盘 + 铺满直径的闸刀（含状态色手柄）+ 表盘外侧的两态文字，
/// 绑定布尔变量表示"合上/断开"，点击即切换（写回变量）。
/// 参照 HslControls 开关控件的构成（SwitchBackground 底盘 / SwitchForeground 刀身 / 状态色握把与文字 /
/// SwitchAngle 倾角 / SwitchText 状态文字）实现，并补上工业场景要的变量绑定。
/// </summary>
public sealed class KnifeSwitchWidget : DataBoundWidget, IHasInteraction
{
    public KnifeSwitchWidget()
    {
        Width = 130;
        Height = 130;
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（Bool：断开/合上）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Bool）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; } = Hmi.Core.DataType.Bool;
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("通用"), DisplayName("启用交互"), Description("是否响应点击（禁用后只显示状态）")]
    public bool IsEnabled { get; set; } = true;

    [Category("内容"), DisplayName("合上状态"), Description("当前是否合上（运行时由绑定变量覆盖）")]
    public bool IsOn { get; set; } = false;
    [Category("内容"), DisplayName("合上文字"), Description("合上状态显示的文字")]
    public string OnText { get; set; } = "ON";
    [Category("内容"), DisplayName("断开文字"), Description("断开状态显示的文字")]
    public string OffText { get; set; } = "OFF";
    [Category("内容"), DisplayName("显示文字"), Description("是否在表盘外侧显示两态文字")]
    public bool ShowText { get; set; } = true;

    [Category("外观"), DisplayName("倾角"), Description("闸刀相对水平的倾角（度）：合上偏右、断开偏左，两态相差 2×倾角"), WidgetEditor("Numeric", Min = 10, Max = 80)]
    public double TiltAngle { get; set; } = 45;
    [Category("外观"), DisplayName("底盘色"), Description("开关底盘（外沿）颜色：浅色更接近金属倒角，可自行调深"), WidgetEditor("ColorPicker")]
    public ColorArgb PlateColor { get; set; } = new(255, 192, 196, 200);
    [Category("外观"), DisplayName("闸刀色"), Description("闸刀与盘面颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb LeverColor { get; set; } = new(255, 36, 36, 36);
    [Category("外观"), DisplayName("合上色"), Description("合上状态的手柄与文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OnColor { get; set; } = new(255, 50, 205, 50);
    [Category("外观"), DisplayName("断开色"), Description("断开状态的手柄与文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb OffColor { get; set; } = new(255, 255, 99, 71);

    /// <summary>
    /// 闸刀角度：合上 = 偏右（-TiltAngle），断开 = 偏左（TiltAngle - 180），两态相差 2×TiltAngle（默认 90°）。
    /// 渲染与运行时刷新共用，保证一致。
    /// </summary>
    public double LeverAngle(bool isOn) => isOn ? -TiltAngle : TiltAngle - 180;
}

/// <summary>
/// 鼓风机控件：蜗壳 + 叶轮旋转动画 + 机座 + 出口方向，绑定变量控制启停/转速与转向。
/// 参照 HslControls 鼓风机控件（GraphDirection 出口方向 / MoveSpeed 带符号转速）的设计思路独立实现。
/// </summary>
public sealed class BlowerWidget : DataBoundWidget
{
    public BlowerWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（控制启停）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Bool）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("内容"), DisplayName("运行状态"), Description("当前是否运行（运行时由绑定变量覆盖）")]
    public bool Running { get; set; } = false;
    [Category("内容"), DisplayName("显示文字"), Description("是否在控件下方显示文字")]
    public bool ShowText { get; set; } = false;
    [Category("内容"), DisplayName("文字"), Description("控件下方显示的文字（如 引风机 1#）")]
    public string Text { get; set; } = "";

    [Category("外观"), DisplayName("出口方向"), Description("风机出口朝向：上 / 下 / 左 / 右")]
    public OutletDirection OutletDirection { get; set; } = OutletDirection.Up;
    [Category("外观"), DisplayName("扇叶数量"), Description("扇叶数量"), WidgetEditor("Numeric", Min = 2, Max = 12)]
    public int BladeCount { get; set; } = 6;
    [Category("外观"), DisplayName("机体色"), Description("鼓风机机壳颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BodyColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("扇叶色"), Description("扇叶与机座颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BladeColor { get; set; } = new(255, 60, 60, 60);
    [Category("外观"), DisplayName("转速"), Description("旋转速度（度/秒）；负值=反转，0=静止。可绑变量（属性绑定 Speed ← 数值变量：正/负/0 同时表达转速与转向）"), WidgetEditor("Numeric", Min = 0, Max = 720)]
    public double Speed { get; set; } = 180;
    [Category("外观"), DisplayName("速度系数"), Description("绑定变量时的换算系数：实际转速 = 变量值 × 系数（如变量是 0~1500 的转速，填 0.2 → 300 度/秒）"), WidgetEditor("Numeric")]
    public double SpeedScale { get; set; } = 1.0;
}

/// <summary>风机出口方向</summary>
public enum OutletDirection { Up, Down, Left, Right }

/// <summary>
/// 传送带控件：皮带带体 + 端部滚筒 + 流动虚线，绑定变量控制运行。
/// 支持水平/上坡/下坡三种样式与正反两个方向。
/// 参照 HslControls 传送带/滚筒传送带控件与 HZH_Controls Conveyor 的设计思路独立实现。
/// </summary>
public sealed class ConveyorWidget : DataBoundWidget
{
    public ConveyorWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（控制运行/停止）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Bool）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("内容"), DisplayName("运行状态"), Description("当前是否运行（运行时由绑定变量覆盖）")]
    public bool Running { get; set; } = false;
    [Category("内容"), DisplayName("方向"), Description("皮带运行方向：Forward=正向（左→右 / 下坡向下） | Reverse=反向")]
    public ConveyorDirection Direction { get; set; } = ConveyorDirection.Forward;
    [Category("内容"), DisplayName("显示文字"), Description("是否在皮带中央显示文字")]
    public bool ShowText { get; set; } = false;
    [Category("内容"), DisplayName("文字"), Description("皮带中央显示的文字（如 1# 皮带机）")]
    public string Text { get; set; } = "";

    [Category("外观"), DisplayName("样式"), Description("传送带样式：水平 / 上坡 / 下坡")]
    public ConveyorStyle Style { get; set; } = ConveyorStyle.Horizontal;
    [Category("外观"), DisplayName("皮带色"), Description("皮带颜色（浅色更适合配白色横筋）"), WidgetEditor("ColorPicker")]
    public ColorArgb BeltColor { get; set; } = new(255, 142, 196, 216);
    [Category("外观"), DisplayName("滚轮色"), Description("滚筒/流动标记颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb RollerColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("速度"), Description("皮带移动速度（像素/秒）；负值=反向，0=静止。可绑变量（属性绑定 Speed ← 数值变量：正/负/0 同时表达速度与方向）"), WidgetEditor("Numeric", Min = 0, Max = 500)]
    public double Speed { get; set; } = 80;
    [Category("外观"), DisplayName("速度系数"), Description("绑定变量时的换算系数：实际速度 = 变量值 × 系数（如变量是 0~1500 的转速，填 0.05）"), WidgetEditor("Numeric")]
    public double SpeedScale { get; set; } = 1.0;
}

/// <summary>传送带样式</summary>
public enum ConveyorStyle { Horizontal, Upslope, Downslope }

/// <summary>传送带运行方向</summary>
public enum ConveyorDirection { Forward, Reverse }

/// <summary>
/// 瓶子/液罐控件：液位填充显示，绑定数值变量按 Min/Max 归一化填充。
/// 参照 HZH_Controls Bottle 控件设计思路独立实现。
/// </summary>
public sealed class BottleWidget : DataBoundWidget
{
    public BottleWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（液位值）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("数据"), DisplayName("最小值"), Description("液位最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("液位最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;

    [Category("外观"), DisplayName("容器色"), Description("容器外壁颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BodyColor { get; set; } = new(255, 120, 120, 120);
    [Category("外观"), DisplayName("液位色"), Description("液体颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb LiquidColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("显示数值"), Description("是否显示液位数值文本")]
    public bool ShowText { get; set; } = false;
}

/// <summary>
/// 温度计控件：温度刻度 + 液柱，绑定数值变量按 Min/Max 归一化显示。
/// 参照 HZH_Controls Thermometer 控件设计思路独立实现。
/// </summary>
public sealed class ThermometerWidget : DataBoundWidget
{
    public ThermometerWidget()
    {
        // 竖向温度计：默认 100×40（基类）会被渲染下限 clamp 成 100×80，
        // 导致液柱可用高度小于球泡直径且刻度拥挤，故给出竖向默认尺寸。
        Width = 90;
        Height = 220;
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（温度值）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("数据"), DisplayName("最小值"), Description("温度最小值"), WidgetEditor("Numeric")]
    public double Min { get; set; } = 0;
    [Category("数据"), DisplayName("最大值"), Description("温度最大值"), WidgetEditor("Numeric")]
    public double Max { get; set; } = 100;
    [Category("数据"), DisplayName("当前值"), Description("设计期预览值（运行时由绑定变量覆盖）"), WidgetEditor("Numeric")]
    public double Value { get; set; } = 0;

    [Category("外观"), DisplayName("刻度色"), Description("刻度线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb ScaleColor { get; set; } = new(255, 90, 90, 90);
    [Category("外观"), DisplayName("液柱色"), Description("水银柱颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb MercuryColor { get; set; } = new(255, 220, 40, 40);
    [Category("外观"), DisplayName("显示数值"), Description("是否显示温度数值文本")]
    public bool ShowText { get; set; } = true;
    [Category("外观"), DisplayName("单位"), Description("温度单位文本（如 ℃）")]
    public string Unit { get; set; } = "℃";
    [Category("外观"), DisplayName("小数位"), Description("数值文本小数位数（0=仅整数）"), WidgetEditor("Numeric", Min = 0, Max = 6)]
    public int DecimalPlaces { get; set; } = 1;

    [Category("报警"), DisplayName("高报警值"), Description("高于此值液柱变高报警色；未设置表示不启用"), WidgetEditor("Numeric")]
    public double? AlarmHigh { get; set; }
    [Category("报警"), DisplayName("低报警值"), Description("低于此值液柱变低报警色；未设置表示不启用"), WidgetEditor("Numeric")]
    public double? AlarmLow { get; set; }
    [Category("报警"), DisplayName("高报警色"), Description("超过高报警值时的液柱颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb AlarmHighColor { get; set; } = new(255, 200, 0, 0);
    [Category("报警"), DisplayName("低报警色"), Description("低于低报警值时的液柱颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb AlarmLowColor { get; set; } = new(255, 0, 120, 200);
}
