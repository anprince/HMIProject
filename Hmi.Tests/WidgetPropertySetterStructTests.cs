using System.Text.Json;
using Hmi.Automation;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 属性写入器对「无无参构造的结构 / 元组列表」的回归。
/// </summary>
/// <remarks>
/// 真机验收发现（MCPAuto demo 工程构建时）：JSON 对象 → <see cref="PointD"/>（record struct，
/// 反射拿不到无参构造）此前走 TryConvertObject 失败 → 单值属性被 SetValue(null) **静默归零**
/// （Line 起终点塌成 (0,0) 但工具报 ok），集合属性抛 List.Add(null)（报错文案也无从理解）。
/// 同类缺陷：<see cref="NumStateLampWidget.Thresholds"/>、<see cref="StateImageWidget.States"/>
/// 这类 ValueTuple 列表完全无法写入。本文件钉住三条修复行为。
/// </remarks>
public class WidgetPropertySetterStructTests
{
    private static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        // 深拷贝：doc 释放后 JsonElement 失效
        return doc.RootElement.Clone();
    }

    // ─── 1. 单值 PointD（Line 起终点）───

    [Fact]
    public void TrySet_PointD_FromJsonObject()
    {
        var line = new LineWidget();
        Assert.True(WidgetPropertySetter.TrySet(line, "StartPoint",
            Json("""{"x": 10, "y": 90}"""), out var error), error);

        Assert.Equal(10, line.StartPoint.X);
        Assert.Equal(90, line.StartPoint.Y);
    }

    // ─── 2. List<PointD>（Polygon/Polyline 顶点）───

    [Fact]
    public void TrySet_PointList_FromJsonArray()
    {
        var polygon = new PolygonWidget();
        Assert.True(WidgetPropertySetter.TrySet(polygon, "Points",
            Json("""[{"x":70,"y":0},{"x":140,"y":110},{"x":0,"y":110}]"""), out var error), error);

        Assert.Equal(3, polygon.Points.Count);
        Assert.Equal((70d, 0d), (polygon.Points[0].X, polygon.Points[0].Y));
        Assert.Equal((0d, 110d), (polygon.Points[2].X, polygon.Points[2].Y));
    }

    // ─── 3. ValueTuple 列表（NumStateLamp 阈值 / StateImage 状态）───

    [Fact]
    public void TrySet_ThresholdTuples_FromJsonObjects()
    {
        var lamp = new NumStateLampWidget();
        Assert.True(WidgetPropertySetter.TrySet(lamp, "Thresholds",
            Json("""[{"min":0,"max":1000,"color":"#FF9E9E9E"},{"min":1000,"max":3000,"color":"#FF4CAF50"}]"""),
            out var error), error);

        Assert.Equal(2, lamp.Thresholds.Count);
        Assert.Equal((0d, 1000d), (lamp.Thresholds[0].Min, lamp.Thresholds[0].Max));
        Assert.Equal(0x9E, lamp.Thresholds[0].Color.R);
        Assert.Equal(0x4C, lamp.Thresholds[1].Color.R);
    }

    [Fact]
    public void TrySet_StateTuples_FromJsonObjects()
    {
        var state = new StateImageWidget();
        Assert.True(WidgetPropertySetter.TrySet(state, "States",
            Json("""[{"value":1,"image":"run.png"},{"value":0,"image":"stop.png"}]"""), out var error), error);

        Assert.Equal(2, state.States.Count);
        Assert.Equal((1, "run.png"), (state.States[0].Value, state.States[0].Image));
        Assert.Equal("stop.png", state.States[1].Image);
    }

    [Fact]
    public void TrySet_ThresholdTuples_FromPositionalArray()
    {
        var lamp = new NumStateLampWidget();
        Assert.True(WidgetPropertySetter.TrySet(lamp, "Thresholds",
            Json("""[[0, 1000, "#FF9E9E9E"]]"""), out var error), error);

        var t = Assert.Single(lamp.Thresholds);
        Assert.Equal((0d, 1000d), (t.Min, t.Max));
        Assert.Equal(0x9E, t.Color.R);
    }

    // ─── 4. 无法转换时报错而不是静默丢值 ───

    [Fact]
    public void TrySet_PointD_FromUnconvertibleString_FailsLoudly()
    {
        // 之前：Convert 返回 null → SetValue(null) 静默写成 (0,0) 且 ok:true
        var line = new LineWidget();
        Assert.False(WidgetPropertySetter.TrySet(line, "StartPoint", Json("""["abc"]"""), out var error));
        Assert.NotNull(error);
    }

    // ─── 5. 保存/加载往返（ProjectService 的 IncludeFields）───

    [Fact]
    public async Task ProjectService_RoundTrips_TupleProperties()
    {
        // 曾经：ProjectService.JsonOptions 没开 IncludeFields —— 工具写入 ok，保存后
        // Thresholds/States 只剩空对象 {}，重新打开工程数据全丢
        var screen = new Screen { Id = "s1", Name = "P", ScreenNumber = 1, Width = 800, Height = 600 };
        screen.Widgets.Add(new NumStateLampWidget
        {
            Name = "灯", TagName = "数值.Speed",
            Thresholds = { (0, 1000, new ColorArgb(255, 158, 158, 158)), (1000, 3000, new ColorArgb(255, 76, 175, 80)) },
        });
        screen.Widgets.Add(new StateImageWidget
        {
            Name = "状态图", TagName = "IO.Run",
            States = { (1, "run.png"), (0, "stop.png") },
        });
        var project = new Project { Name = "元组往返", StartScreenId = "s1" };
        project.Screens.Add(screen);

        var path = Path.Combine(Path.GetTempPath(), $"hmi_tuple_{Guid.NewGuid():N}.hproj");
        try
        {
            var service = new Hmi.Storage.ProjectService();
            await service.SaveAsync(project, path);
            var loaded = await service.LoadAsync(path);

            var lamp = loaded.Screens[0].Widgets.OfType<NumStateLampWidget>().Single();
            Assert.Equal(2, lamp.Thresholds.Count);
            Assert.Equal((0d, 1000d), (lamp.Thresholds[0].Min, lamp.Thresholds[0].Max));
            Assert.Equal(158, lamp.Thresholds[0].Color.R);

            var state = loaded.Screens[0].Widgets.OfType<StateImageWidget>().Single();
            Assert.Equal(2, state.States.Count);
            Assert.Equal((1, "run.png"), (state.States[0].Value, state.States[0].Image));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
