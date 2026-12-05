using System.ComponentModel;
using Hmi.Core;

namespace Hmi.Controls;

// ---- 图形扩展 ----

public sealed class PolylineWidget : Widget
{
    [Category("外观"), DisplayName("线条色"), Description("线条颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb Color { get; set; } = ColorArgb.Black;
    [Category("外观"), DisplayName("线宽"), Description("线条粗细"), WidgetEditor("Numeric", Min = 0, Max = 20, Step = 0.5)]
    public double Thickness { get; set; } = 1;
    [Category("内容"), DisplayName("顶点坐标"), Description("顶点坐标列表")]
    public List<PointD> Points { get; set; } = new()
    {
        new(10, 80), new(35, 20), new(65, 20), new(90, 80)  // W 形折线
    };
    [Category("内容"), DisplayName("顶点数量"), Description("设置后自动生成等分顶点（0=手动模式）"),
     WidgetEditor("Numeric", Min = 0, Max = 48, Step = 1)]
    public int SegmentCount
    {
        get => _segCount;
        set
        {
            _segCount = value;
            // 顶点数与现有数量一致时不重建：工程加载时 Points 先于本属性回填，
            // 无条件重建会把刚加载的自定义顶点覆盖成标准等分点（存盘即丢顶点）
            if (value > 0 && (Points == null || Points.Count != value))
                Points = GeneratePolylinePoints(value, Width, Height);
        }
    }
    private int _segCount = 4;
    internal static List<PointD> GeneratePolylinePoints(int count, double width, double height)
    {
        var pts = new List<PointD>(count);
        double margin = 10;
        for (int i = 0; i < count; i++)
        {
            double x = count == 1 ? width / 2 : margin + (width - 2 * margin) * i / (count - 1);
            double y = i % 2 == 0 ? height - margin : margin;
            pts.Add(new PointD(x, y));
        }
        return pts;
    }
}

public sealed class PolygonWidget : Widget
{
    [Category("外观"), DisplayName("填充色"), Description("填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FillColor { get; set; } = new(255, 204, 204, 204);
    [Category("外观"), DisplayName("边框色"), Description("边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb BorderColor { get; set; } = ColorArgb.Black;
    [Category("外观"), DisplayName("边框宽"), Description("边框粗细"), WidgetEditor("Numeric", Min = 0, Max = 20, Step = 0.5)]
    public double Thickness { get; set; } = 1;
    [Category("内容"), DisplayName("顶点坐标"), Description("顶点坐标列表")]
    public List<PointD> Points { get; set; } = new()
    {
        new(50, 5), new(95, 35), new(80, 85), new(20, 85), new(5, 35)  // 五边形
    };
    [Category("内容"), DisplayName("顶点数量"), Description("设置后自动生成正N边形（0=手动模式）"),
     WidgetEditor("Numeric", Min = 0, Max = 48, Step = 1)]
    public int SegmentCount
    {
        get => _segCount;
        set
        {
            _segCount = value;
            // 同 PolylineWidget：数量一致时不重建，避免加载时覆盖刚回填的自定义顶点
            if (value > 0 && (Points == null || Points.Count != value))
                Points = GeneratePolygonPoints(value, Width, Height);
        }
    }
    private int _segCount = 5;
    internal static List<PointD> GeneratePolygonPoints(int count, double width, double height)
    {
        double cx = width / 2;
        double cy = height / 2;
        double r = Math.Min(width, height) / 2 * 0.85;
        var pts = new List<PointD>(count);
        for (int i = 0; i < count; i++)
        {
            double angle = 2 * Math.PI * i / count - Math.PI / 2;
            pts.Add(new PointD(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle)));
        }
        return pts;
    }
}

public sealed class ArcWidget : Widget
{
    [Category("外观"), DisplayName("线条色"), Description("线条颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb Color { get; set; } = ColorArgb.Black;
    [Category("外观"), DisplayName("线宽"), Description("线条粗细"), WidgetEditor("Numeric", Min = 0, Max = 20, Step = 0.5)]
    public double Thickness { get; set; } = 1;
    [Category("数据"), DisplayName("起始角"), Description("起始角度"), WidgetEditor("Numeric", Min = 0, Max = 360)]
    public double StartAngle { get; set; }
    [Category("数据"), DisplayName("扫过角"), Description("扫过角度"), WidgetEditor("Numeric", Min = 1, Max = 360)]
    public double SweepAngle { get; set; } = 90;
}

public sealed class ScrollLabelWidget : DataBoundWidget, IHasFont
{
    public ScrollLabelWidget()
    {
        FontFamily = null;
        FontWeight = WidgetFontWeight.Normal;
        FontStyle = WidgetFontStyle.Normal;
        TextAlignment = WidgetTextAlignment.Left;
        VerticalAlignment = WidgetVerticalAlignment.Center;
    }

    [Category("外观"), Description("字体名称")]
    public string? FontFamily { get; set; }
    [Category("外观"), Description("字体粗细")]
    public WidgetFontWeight FontWeight { get; set; }
    [Category("外观"), Description("字体样式")]
    public WidgetFontStyle FontStyle { get; set; }
    [Category("外观"), Description("水平文本对齐")]
    public WidgetTextAlignment TextAlignment { get; set; }
    [Category("外观"), Description("垂直对齐")]
    public WidgetVerticalAlignment VerticalAlignment { get; set; }

    [Category("内容"), DisplayName("文本"), Description("滚动标签内容（文本Key 为空时使用）")]
    public string Text { get; set; } = "请输入滚动标签";
    [Category("多语言"), DisplayName("文本Key"), Description("多语言词条 Key，约定 画面名.控件名.用途（如 MainScreen.Marquee.Text）；留空则直接显示文本"), WidgetEditor("LangKey")]
    public string? TextKey { get; set; }
    [Category("外观"), DisplayName("字体色"), Description("字体颜色，默认钢蓝色 #2D82D2"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; } = new(255, 45, 130, 210);
    [Category("行为"), DisplayName("滚动速度"), Description("滚动速度（数值越大越快）"),
     WidgetEditor("Numeric", Min = 1, Max = 10)]
    public int Speed { get; set; } = 2;
    [Category("行为"), DisplayName("滚动方向"), Description("Left=向左 | Right=向右 | Up=向上 | Down=向下")]
    public ScrollDirection Direction { get; set; } = ScrollDirection.Left;
    [Category("行为"), DisplayName("循环停顿"), Description("每次循环首尾停顿时间（毫秒，0=不停顿）"),
     WidgetEditor("Numeric", Min = 0, Max = 5000)]
    public int PauseMs { get; set; }
    [Category("行为"), DisplayName("循环滚动"), Description("是否循环滚动（关闭则滚动一次后停止）")]
    public bool Loop { get; set; } = true;
}

/// <summary>滚动文字方向</summary>
public enum ScrollDirection { Left, Right, Up, Down }

public sealed class StateImageWidget : ImageWidget, IHasDataBinding
{
    /// <summary>运行时偏移解析后的地址（不序列化、不可写）。</summary>
    private string? _resolvedDirectAddress;

    [Category("数据"), DisplayName("绑定变量"), Description("绑定的PLC变量名（整数变量，如 D100）")]
    public string TagName { get; set; } = "";
    [Category("数据"), DisplayName("数据来源"), Description("数据来源：变量（从工程变量表读取）或直接地址（直连PLC）"), WidgetEditor("ComboBox", Options = new[] { "Variable:变量", "DirectAddress:直接地址" })]
    public DataSourceType DataSource { get; set; } = DataSourceType.Variable;
    [Category("数据"), DisplayName("直接地址"), Description("直接PLC地址模式（如D100/M0/DB1.DBW0），数据来源设为\"直接地址\"时生效")]
    public string? DirectAddress { get; set; }
    [Category("数据"), DisplayName("数据类型"), Description("直接地址模式下的数据类型（默认Int16）"), WidgetEditor("ComboBox", Options = new[] { "Bool", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double", "String", "Raw" })]
    public DataType? DirectDataType { get; set; }
    [Category("数据"), DisplayName("目标设备"), Description("直接地址模式下的目标设备ID（不填则使用工程首个设备）"), WidgetEditor("DeviceSelector")]
    public string? DirectDeviceId { get; set; }
    [Category("数据"), DisplayName("地址偏移（元素）"), Description("直接地址模式下的固定元素偏移：最终地址 = 直接地址 +（偏移 + 索引变量值）× 元素宽度。0 表示不偏移"), WidgetEditor("Numeric", Min = -10000, Max = 10000)]
    public int DirectAddressOffset { get; set; }
    [Category("数据"), DisplayName("偏移索引变量"), Description("可选：绑定一个变量作为运行时索引，其整数值叠加到地址偏移上")]
    [WidgetEditor("TagPicker")]
    public string? DirectAddressOffsetTag { get; set; }

    /// <summary>运行时生效的直接地址（含偏移）；尚未解析时退回基地址。</summary>
    public string? EffectiveDirectAddress => _resolvedDirectAddress ?? DirectAddress;

    /// <summary>由运行时写入偏移解析后的地址。</summary>
    public void SetResolvedDirectAddress(string? address) => _resolvedDirectAddress = address;

    [Category("数据"), DisplayName("状态映射"), Description("状态值-图片路径映射列表")]
    public List<(int Value, string Image)> States { get; set; } = new();
}
