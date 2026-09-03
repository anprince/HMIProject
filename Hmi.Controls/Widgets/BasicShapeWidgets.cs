using System.ComponentModel;
using System.IO;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>Font Awesome 字体样式枚举</summary>
public enum FaFontStyle
{
    /// <summary>Solid 实心（Free-Solid-900.otf）</summary>
    Solid,
    /// <summary>Regular 常规（Free-Regular-400.otf）</summary>
    Regular,
    /// <summary>Brands 品牌（Brands-Regular-400.otf）</summary>
    Brands
}

// ---- 基础图元 ----

public sealed class LineWidget : Widget
{
    [Category("外观"), DisplayName("颜色"), Description("线条颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb Color { get; set; } = ColorArgb.Black;
    [Category("外观"), DisplayName("线宽"), Description("线条粗细（像素）"), WidgetEditor("Numeric", Min = 0.5, Max = 20, Step = 0.5)]
    public double Thickness { get; set; } = 2;

    [Category("内容"), DisplayName("起点"), Description("起点坐标（局部坐标，格式 x,y）")]
    public PointD StartPoint { get; set; } = PointD.Zero;

    [Category("内容"), DisplayName("终点"), Description("终点坐标（局部坐标，格式 x,y）")]
    public PointD EndPoint { get; set; } = new(100, 100);
}

public class RectangleWidget : Widget, IHasBorder
{
    public RectangleWidget()
    {
        BackgroundColor = new(255, 204, 204, 204);
        BorderBrush = ColorArgb.Black;
        BorderThickness = 1;
        BorderRadius = 0;
    }

    [Category("外观"), DisplayName("填充色"), Description("填充颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), DisplayName("边框色"), Description("边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; }

    [Category("外观"), DisplayName("边框宽"), Description("边框宽度（像素）"), WidgetEditor("Numeric", Min = 0, Max = 20, Step = 0.5)]
    public double BorderThickness { get; set; }

    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径（像素，0 为直角）"), WidgetEditor("Numeric", Min = 0, Max = 200, Step = 1)]
    public double BorderRadius { get; set; }
}

public sealed class EllipseWidget : RectangleWidget { }

public class ImageWidget : Widget, IHasBorder
{
    public ImageWidget()
    {
        BackgroundColor = null;
        BorderBrush = null;
        BorderThickness = 0;
        BorderRadius = 0;
    }

    [Category("外观"), Description("控件背景色")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), Description("边框颜色")] 
    public ColorArgb? BorderBrush { get; set; }

    [Category("外观"), Description("边框宽度（像素，0 为无边框）")]
    public double BorderThickness { get; set; }

    [Category("外观"), Description("圆角半径（像素，0 为直角）")]
    public double BorderRadius { get; set; }

    private ImageSourceType _sourceType = ImageSourceType.File;

    [Category("内容"), DisplayName("图片来源"), Description("File=文件路径 / Icon=字体图标")]
    public ImageSourceType SourceType
    {
        get => _sourceType;
        set { if (_sourceType != value) { _sourceType = value; OnPropertyChanged(); } }
    }

    private string _source = "";

    [Category("内容"), DisplayName("图片路径"), Description("图片文件路径（SourceType=File时生效）")]
    [HasBrowseButton(Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg")]
    public string Source
    {
        get => _source;
        set
        {
            _source = value ?? "";
            // 选图时自动嵌入二进制：换电脑后 ImageData 可直接渲染，不依赖文件路径
            if (!string.IsNullOrEmpty(_source) && File.Exists(_source))
            {
                try { ImageData = File.ReadAllBytes(_source); }
                catch { /* 文件读取失败不影响路径设置 */ }
            }
            OnPropertyChanged();
        }
    }

    [Browsable(false)]
    public byte[]? ImageData { get; set; }

    [Category("外观"), DisplayName("伸缩模式"), Description("图片缩放填充方式：None=原始尺寸 / Fill=拉伸填充 / Uniform=等比缩放完整显示 / UniformToFill=等比缩放填满裁剪")]
    public WidgetImageStretch Stretch { get; set; } = WidgetImageStretch.Uniform;

    // ─── Icon 模式属性 ───

    [Category("内容"), DisplayName("图标字形"), Description("Font Awesome 图标名称或 Unicode 码点（SourceType=Icon时生效）")]
    public string IconGlyph { get; set; } = "";

    [Category("内容"), DisplayName("图标颜色"), Description("图标前景色"), WidgetEditor("ColorPicker")]
    public ColorArgb? IconColor { get; set; } = new(255, 51, 51, 51);

    [Category("内容"), DisplayName("图标字体"), Description("图标字体样式：Solid/Regular/Brands")]
    public FaFontStyle IconFont { get; set; } = FaFontStyle.Solid;
}

public sealed class GroupContainerWidget : Widget
{
    [Category("内容"), DisplayName("子控件"), Description("子控件列表")]
    public List<Widget> Children { get; set; } = new();
}

// ─── 表格控件 ───

public sealed class TableWidget : Widget, IHasBorder
{
    public TableWidget()
    {
        BackgroundColor = new(255, 255, 255, 255);
        BorderBrush = new(255, 200, 200, 200);
        BorderThickness = 1;
        BorderRadius = 0;
        Rows = 3;
        Columns = 3;
        ShowHeader = true;
        HeaderBackground = new(255, 68, 114, 196);
        HeaderForeground = new(255, 255, 255, 255);
        GridLineColor = new(255, 200, 200, 200);
        GridLineThickness = 1;
        AlternatingColor = new(255, 245, 245, 250);
        FontColor = new(255, 51, 51, 51);
        FontSize = 14;
        CellPadding = 4;
    }

    [Category("外观"), DisplayName("背景色"), Description("表格背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BackgroundColor { get; set; }

    [Category("外观"), DisplayName("边框色"), Description("表格边框颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? BorderBrush { get; set; }

    [Category("外观"), DisplayName("边框宽"), Description("表格边框宽度（像素）"), WidgetEditor("Numeric", Min = 0, Max = 20, Step = 0.5)]
    public double BorderThickness { get; set; }

    [Category("外观"), DisplayName("圆角半径"), Description("圆角半径（像素，0 为直角）"), WidgetEditor("Numeric", Min = 0, Max = 100, Step = 1)]
    public double BorderRadius { get; set; }

    [Category("结构"), DisplayName("行数"), Description("表格行数（不含表头）"), WidgetEditor("Numeric", Min = 1, Max = 100, Step = 1)]
    public int Rows { get; set; }

    [Category("结构"), DisplayName("列数"), Description("表格列数"), WidgetEditor("Numeric", Min = 1, Max = 50, Step = 1)]
    public int Columns { get; set; }

    [Category("结构"), DisplayName("显示表头"), Description("是否显示表头行")]
    public bool ShowHeader { get; set; }

    [Category("结构"), DisplayName("表头背景"), Description("表头行背景颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? HeaderBackground { get; set; }

    [Category("结构"), DisplayName("表头文字色"), Description("表头行文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb? HeaderForeground { get; set; }

    [Category("外观"), DisplayName("网格线色"), Description("网格线颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb GridLineColor { get; set; }

    [Category("外观"), DisplayName("网格线宽"), Description("网格线粗细（像素）"), WidgetEditor("Numeric", Min = 0, Max = 10, Step = 0.5)]
    public double GridLineThickness { get; set; }

    [Category("外观"), DisplayName("交替行色"), Description("奇数行背景色（斑马纹，为空时不启 用）"), WidgetEditor("ColorPicker")]
    public ColorArgb? AlternatingColor { get; set; }

    [Category("外观"), DisplayName("字体颜色"), Description("文字颜色"), WidgetEditor("ColorPicker")]
    public ColorArgb FontColor { get; set; }

    [Category("外观"), DisplayName("字体大小"), Description("文字大小"), WidgetEditor("Numeric", Min = 8, Max = 72, Step = 1)]
    public double FontSize { get; set; }

    [Category("外观"), DisplayName("单元格内边距"), Description("单元格内边距（像素）"), WidgetEditor("Numeric", Min = 0, Max = 40, Step = 1)]
    public double CellPadding { get; set; }

    [Category("结构"), DisplayName("行高列表"), Description("每行数据行高度（像素），0 或未指定=自动等分，索引对应数据行（不含表头）")]
    public List<double> RowHeights { get; set; } = new();

    [Category("结构"), DisplayName("列宽列表"), Description("每列宽度（像素），0 或未指定=自动等分")]
    public List<double> ColumnWidths { get; set; } = new();

    [Category("结构"), DisplayName("默认行高"), Description("未在行高列表中指定的行的默认高度（0=自动等分，>0=固定像素值）"), WidgetEditor("Numeric", Min = 0, Max = 500, Step = 1)]
    public double DefaultRowHeight { get; set; } = 0;

    [Category("结构"), DisplayName("默认列宽"), Description("未在列宽列表中指定的列的默认宽度（0=自动等分，>0=固定像素值）"), WidgetEditor("Numeric", Min = 0, Max = 500, Step = 1)]
    public double DefaultColumnWidth { get; set; } = 0;

    [Category("结构"), DisplayName("表头行高"), Description("表头行高度（0=使用默认行高），仅在显示表头时生效"), WidgetEditor("Numeric", Min = 0, Max = 200, Step = 1)]
    public double HeaderHeight { get; set; } = 0;

    [Category("内容"), DisplayName("表头文本"), Description("表头各列标题文本列表（索引对应列号，空列表或空字符串=显示 A/B/C...）")]
    public List<string> HeaderTexts { get; set; } = new();

    [Category("内容"), DisplayName("单元格文本"), Description("单元格文本列表（按行优先存储，索引 = 行×列数 + 列）")]
    public List<string> CellTexts { get; set; } = new();
}
