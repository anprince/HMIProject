using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 工业设备类 ----

/// <summary>
/// 管道控件：可旋转、横/竖方向，绑定布尔变量控制流动动画（介质沿管道方向流动）。
/// 参照 HZH_Controls Conduit 控件设计思路独立实现。
/// </summary>
public sealed class PipeWidget : DataBoundWidget
{
    public PipeWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（控制流动/停止）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Bool）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("外观"), DisplayName("方向"), Description("Horizontal=水平 | Vertical=垂直")]
    public PipeDirection Direction { get; set; } = PipeDirection.Horizontal;
    [Category("外观"), DisplayName("管径"), Description("管道粗细（像素，0=自动按控件尺寸）"), WidgetEditor("Numeric", Min = 0, Max = 200)]
    public double PipeThickness { get; set; }
    [Category("外观"), DisplayName("管道色"), Description("管道主体颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb PipeColor { get; set; } = new(255, 90, 90, 90);
    [Category("外观"), DisplayName("流动色"), Description("流动介质的颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FlowColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("流动"), Description("是否显示流动动画（运行时由绑定变量覆盖）")]
    public bool Flowing { get; set; } = false;
    [Category("外观"), DisplayName("流动速度"), Description("流动动画速度（像素/秒）"), WidgetEditor("Numeric", Min = 1, Max = 500)]
    public double FlowSpeed { get; set; } = 60;
}

/// <summary>管道方向</summary>
public enum PipeDirection { Horizontal, Vertical }

/// <summary>
/// 阀门控件：开/关两种状态，绑定布尔变量，可选角度旋转。
/// 参照 HZH_Controls Valve 控件设计思路独立实现。
/// </summary>
public sealed class ValveWidget : DataBoundWidget
{
    public ValveWidget()
    {
    }

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（控制阀门开/关）")]
    public override string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量或直接地址"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public override DataSourceType DataSource { get => base.DataSource; set => base.DataSource = value; }
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如M0）")]
    public override string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Bool）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public override DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID"), WidgetEditor("DeviceSelector")]
    public override string? DirectDeviceId { get; set; }

    [Category("内容"), DisplayName("打开状态"), Description("当前是否打开（运行时由绑定变量覆盖）")]
    public bool IsOpen { get; set; } = false;
    [Category("外观"), DisplayName("阀体色"), Description("阀门主体颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BodyColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("手柄色"), Description("阀门手柄颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb HandleColor { get; set; } = new(255, 60, 60, 60);
    [Category("外观"), DisplayName("打开色"), Description("打开状态指示色"), WidgetEditor("ColorPicker")]
    public ColorArgb OpenColor { get; set; } = new(255, 0, 200, 0);
    [Category("外观"), DisplayName("关闭色"), Description("关闭状态指示色"), WidgetEditor("ColorPicker")]
    public ColorArgb ClosedColor { get; set; } = new(255, 220, 0, 0);
}

/// <summary>
/// 鼓风机控件：扇叶旋转动画，绑定布尔变量控制启停。
/// 参照 HZH_Controls Blower 控件设计思路独立实现。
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
    [Category("外观"), DisplayName("扇叶数量"), Description("扇叶数量"), WidgetEditor("Numeric", Min = 2, Max = 12)]
    public int BladeCount { get; set; } = 6;
    [Category("外观"), DisplayName("机体色"), Description("鼓风机机体颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BodyColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("扇叶色"), Description("扇叶颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BladeColor { get; set; } = new(255, 60, 60, 60);
    [Category("外观"), DisplayName("转速"), Description("旋转速度（度/秒）"), WidgetEditor("Numeric", Min = 1, Max = 720)]
    public double Speed { get; set; } = 180;
}

/// <summary>
/// 传送带控件：滚轮/皮带运动动画，绑定变量控制运行。
/// 参照 HZH_Controls Conveyor 控件设计思路独立实现。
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
    [Category("外观"), DisplayName("滚轮数量"), Description("滚轮数量"), WidgetEditor("Numeric", Min = 2, Max = 20)]
    public int RollerCount { get; set; } = 6;
    [Category("外观"), DisplayName("皮带色"), Description("皮带颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BeltColor { get; set; } = new(255, 90, 90, 90);
    [Category("外观"), DisplayName("滚轮色"), Description("滚轮颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb RollerColor { get; set; } = new(255, 33, 150, 243);
    [Category("外观"), DisplayName("速度"), Description("皮带移动速度（像素/秒）"), WidgetEditor("Numeric", Min = 1, Max = 500)]
    public double Speed { get; set; } = 80;
}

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
