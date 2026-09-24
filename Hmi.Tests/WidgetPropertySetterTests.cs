using System.Text.Json;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 自动化属性写入器的回归。
/// </summary>
/// <remarks>
/// 历史缺陷（真机验收时发现）：转换逻辑写成 <c>target == typeof(ColorArgb)</c>，
/// 对可空属性 <c>ColorArgb?</c> 不成立，于是 Rectangle/Lamp/Numeric 的
/// BackgroundColor/BorderBrush 全部写入失败（报 "String 不能转换为 Nullable&lt;ColorArgb&gt;"），
/// agent 配出来的界面全是默认灰。同理 <c>DataType?</c> 也写不进去。
/// </remarks>
public class WidgetPropertySetterTests
{
    [Fact]
    public void TrySet_NullableColor_AcceptsHexString()
    {
        var rect = new RectangleWidget();

        Assert.True(WidgetPropertySetter.TrySet(rect, "BackgroundColor", "#1F3A5F", out var error), error);

        Assert.NotNull(rect.BackgroundColor);
        Assert.Equal(0x1F, rect.BackgroundColor!.Value.R);
        Assert.Equal(0x3A, rect.BackgroundColor!.Value.G);
        Assert.Equal(0x5F, rect.BackgroundColor!.Value.B);
        Assert.Equal(255, rect.BackgroundColor.Value.A);
    }

    [Fact]
    public void TrySet_NullableColor_FromJsonElement()
    {
        // MCP 反序列化后参数就是 JsonElement 形态，这条是最贴近真机的路径
        var rect = new RectangleWidget();
        using var doc = JsonDocument.Parse("\"#2ECC71\"");

        Assert.True(WidgetPropertySetter.TrySet(rect, "BorderBrush", doc.RootElement, out var error), error);

        Assert.NotNull(rect.BorderBrush);
        Assert.Equal(0x2E, rect.BorderBrush!.Value.R);
        Assert.Equal(0xCC, rect.BorderBrush.Value.G);
        Assert.Equal(0x71, rect.BorderBrush.Value.B);
    }

    [Fact]
    public void TrySet_NullableColor_EmptyStringClearsIt()
    {
        var rect = new RectangleWidget();
        rect.BackgroundColor = new ColorArgb(255, 1, 2, 3);

        Assert.True(WidgetPropertySetter.TrySet(rect, "BackgroundColor", "", out var error), error);

        Assert.Null(rect.BackgroundColor);
    }

    [Fact]
    public void TrySet_NullableColor_EmptyStringAsJsonElementClearsIt()
    {
        // 真机路径：MCP 参数反序列化后是 JsonElement，空串清空必须在这条路径上也成立
        var rect = new RectangleWidget();
        rect.BackgroundColor = new ColorArgb(255, 1, 2, 3);
        using var doc = JsonDocument.Parse("\"\"");

        Assert.True(WidgetPropertySetter.TrySet(rect, "BackgroundColor", doc.RootElement, out var error), error);

        Assert.Null(rect.BackgroundColor);
    }

    [Fact]
    public void TrySet_NullableColor_JsonPropertyNullClearsIt()
    {
        var rect = new RectangleWidget();
        rect.BackgroundColor = new ColorArgb(255, 1, 2, 3);
        using var doc = JsonDocument.Parse("null");

        Assert.True(WidgetPropertySetter.TrySet(rect, "BackgroundColor", doc.RootElement, out var error), error);

        Assert.Null(rect.BackgroundColor);
    }

    [Fact]
    public void TrySet_NullableEnum_AcceptsName()
    {
        var button = new ButtonWidget();

        Assert.True(WidgetPropertySetter.TrySet(button, "DirectDataType", "Float", out var error), error);

        Assert.Equal(DataType.Float, button.DirectDataType);
    }

    [Fact]
    public void TrySet_UnknownProperty_ReturnsReadableError()
    {
        var label = new TextLabelWidget();

        Assert.False(WidgetPropertySetter.TrySet(label, "NotAProperty", 1, out var error));

        Assert.NotNull(error);
        Assert.Contains("NotAProperty", error);
    }

    // ─── 集合属性（数组 → List<T> / T[]）───

    [Fact]
    public void TrySet_StringList_FromJsonArray()
    {
        // 趋势控件的「变量列表」就是这么传的：MCP 的 add_widget/update_widget 参数是 JsonElement。
        // 历史缺陷：数组既不是 string 也不是数值，一路落到 return null，属性被设成 null 而工具报 ok=true
        // （参数被静默丢弃，表现为"写了 TagNames 但曲线还是空的"）。
        var trend = new RealtimeTrendWidget();
        using var doc = JsonDocument.Parse("[\"Speed\",\"Temp\"]");

        Assert.True(WidgetPropertySetter.TrySet(trend, "TagNames", doc.RootElement, out var error), error);

        Assert.Equal(new[] { "Speed", "Temp" }, trend.TagNames);
    }

    [Fact]
    public void TrySet_StringArray_FromJsonArray()
    {
        // 表格的表头/单元格文本是 string[]，此前同样写不进去
        var table = new TableWidget();
        using var doc = JsonDocument.Parse("[\"A\",\"B\",\"C\"]");

        Assert.True(WidgetPropertySetter.TrySet(table, "HeaderTexts", doc.RootElement, out var error), error);

        Assert.Equal(new[] { "A", "B", "C" }, table.HeaderTexts);
    }

    [Fact]
    public void TrySet_DoubleArray_FromJsonArray()
    {
        var table = new TableWidget();
        using var doc = JsonDocument.Parse("[40,0,60]");

        Assert.True(WidgetPropertySetter.TrySet(table, "RowHeights", doc.RootElement, out var error), error);

        Assert.Equal(new[] { 40.0, 0.0, 60.0 }, table.RowHeights);
    }

    [Fact]
    public void TrySet_StringList_FromPlainArray()
    {
        // 宿主内部调用可能直接传 CLR 数组（不走 JsonElement）
        var trend = new RealtimeTrendWidget();

        Assert.True(WidgetPropertySetter.TrySet(trend, "TagNames", new[] { "Speed" }, out var error), error);

        Assert.Equal(new[] { "Speed" }, trend.TagNames);
    }

    [Fact]
    public void TrySet_EmptyJsonArray_ClearsList()
    {
        var trend = new RealtimeTrendWidget { TagNames = { "Old" } };
        using var doc = JsonDocument.Parse("[]");

        Assert.True(WidgetPropertySetter.TrySet(trend, "TagNames", doc.RootElement, out var error), error);

        Assert.Empty(trend.TagNames);
    }

    // ─── 饼图扇区（对象数组 → List<PieSlice>）───

    [Fact]
    public void TrySet_PieSlices_FromJsonArrayOfObjects()
    {
        // 饼图的扇区是对象数组：此前对象既不是字符串也不是数值，一路落到 return null →
        // List<PieSlice>.Add(null) 完全合法，于是"列表长度对、元素全是 null"，直到渲染时空引用崩溃。
        var pie = new PieChartWidget();
        using var doc = JsonDocument.Parse("""
            [
              {"Label":"合格","TagName":"数值.合格数","Color":"#2196F3"},
              {"Label":"不合格","Value":12.5},
              {"label":"其它","tagName":"","value":3}
            ]
            """);

        Assert.True(WidgetPropertySetter.TrySet(pie, "Slices", doc.RootElement, out var error), error);

        Assert.Equal(3, pie.Slices.Count);
        Assert.Equal("合格", pie.Slices[0].Label);
        Assert.Equal("数值.合格数", pie.Slices[0].TagName);
        Assert.Equal(new ColorArgb(255, 0x21, 0x96, 0xF3), pie.Slices[0].Color);
        Assert.Equal(12.5, pie.Slices[1].Value);
        Assert.Null(pie.Slices[1].Color);                       // 未给颜色 → 自动配色
        Assert.Equal("其它", pie.Slices[2].Label);              // 属性名忽略大小写
        Assert.Equal(3, pie.Slices[2].Value);
    }

    [Fact]
    public void TrySet_PieSlice_UnknownFieldIsIgnored()
    {
        // agent 侧文档与模型细节可能不同步：多送一个字段不该让整次工具调用失败
        var pie = new PieChartWidget();
        using var doc = JsonDocument.Parse("""[{"Label":"A","Value":1,"NotAField":true}]""");

        Assert.True(WidgetPropertySetter.TrySet(pie, "Slices", doc.RootElement, out var error), error);

        Assert.Single(pie.Slices);
        Assert.Equal("A", pie.Slices[0].Label);
    }

    // ─── 时间属性（历史趋势的起止时间）───

    [Fact]
    public void TrySet_DateTime_FromJsonString()
    {
        var trend = new HistoricalTrendWidget();
        using var doc = JsonDocument.Parse("\"2026-09-23T20:30:00\"");   // MCP 实际传进来的是 JsonElement

        Assert.True(WidgetPropertySetter.TrySet(trend, "From", "2026-09-23 08:00:00", out var e1), e1);
        Assert.True(WidgetPropertySetter.TrySet(trend, "To", doc.RootElement, out var e2), e2);

        Assert.Equal(new DateTime(2026, 9, 23, 8, 0, 0), trend.From);
        Assert.Equal(new DateTime(2026, 9, 23, 20, 30, 0), trend.To);
    }

    [Fact]
    public void TrySet_DateTime_BadFormat_FailsWithReason()
    {
        var trend = new HistoricalTrendWidget();

        Assert.False(WidgetPropertySetter.TrySet(trend, "From", "昨天下午", out var error));

        Assert.NotNull(error);
        Assert.Contains("From", error);
    }
}
