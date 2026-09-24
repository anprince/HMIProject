using Hmi.Controls;
using Hmi.Core;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Hmi.Tests;

/// <summary>
/// M4 新增控件（样式美化类/数据显示扩展/工业设备类）测试：
/// 验证 WidgetType 枚举注册、多态 JSON 序列化往返，以及关键属性默认值。
/// </summary>
public class NewWidgetsTests
{
    private static JsonSerializerOptions Options() => new()
    {
        Converters = { new WidgetJsonConverter() }
    };

    private static T RoundTrip<T>(T original) where T : Widget
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var json = JsonSerializer.Serialize((Widget)original, Options());
        var restored = (T?)JsonSerializer.Deserialize<Widget>(json, Options());
        Assert.NotNull(restored);
        return restored!;
    }

    // ─── 枚举注册契约 ───

    [Theory]
    [InlineData(nameof(WidgetType.Progress), typeof(ProgressWidget))]
    [InlineData(nameof(WidgetType.Step), typeof(StepWidget))]
    [InlineData(nameof(WidgetType.Panel), typeof(PanelWidget))]
    [InlineData(nameof(WidgetType.Led), typeof(LedWidget))]
    [InlineData(nameof(WidgetType.Wave), typeof(WaveWidget))]
    [InlineData(nameof(WidgetType.Blower), typeof(BlowerWidget))]
    [InlineData(nameof(WidgetType.Conveyor), typeof(ConveyorWidget))]
    [InlineData(nameof(WidgetType.Bottle), typeof(BottleWidget))]
    [InlineData(nameof(WidgetType.Thermometer), typeof(ThermometerWidget))]
    [InlineData(nameof(WidgetType.Gauge), typeof(GaugeWidget))]
    public void NewWidget_Registered_InJsonConverter(string typeName, Type expectedType)
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        Assert.True(WidgetJsonConverter.KnownTypes.ContainsKey(typeName));
        Assert.Equal(expectedType, WidgetJsonConverter.KnownTypes[typeName]);
    }

    // ─── 序列化往返契约 ───

    [Fact]
    public void ProgressWidget_RoundTrip_PreservesShapeAndValue()
    {
        var original = new ProgressWidget
        {
            Name = "p",
            Shape = ProgressShape.Ring,
            Min = 0, Max = 200, Value = 50,
            FillColor = new ColorArgb(255, 33, 150, 243),
            ShowText = true
        };
        var r = RoundTrip(original);
        Assert.Equal(ProgressShape.Ring, r.Shape);
        Assert.Equal(50, r.Value);
        Assert.Equal(200, r.Max);
        Assert.True(r.ShowText);
    }

    [Fact]
    public void PanelWidget_RoundTrip_PreservesTitleAndGradient()
    {
        var original = new PanelWidget
        {
            Title = "工序A",
            TitleHeight = 32,
            UseGradient = true,
            GradientEndColor = ColorArgb.White,
            BorderRadius = 8
        };
        var r = RoundTrip(original);
        Assert.Equal("工序A", r.Title);
        Assert.Equal(32, r.TitleHeight);
        Assert.True(r.UseGradient);
        Assert.Equal(8, r.BorderRadius);
    }

    [Fact]
    public void IndustrialWidget_RoundTrip_PreservesState()
    {
        var conveyor = RoundTrip(new ConveyorWidget { Style = ConveyorStyle.Upslope, Direction = ConveyorDirection.Reverse, ShowText = true, Text = "1# 皮带机" });
        Assert.Equal(ConveyorStyle.Upslope, conveyor.Style);
        Assert.Equal(ConveyorDirection.Reverse, conveyor.Direction);
        Assert.True(conveyor.ShowText);
        Assert.Equal("1# 皮带机", conveyor.Text);

        var knife = RoundTrip(new KnifeSwitchWidget { IsOn = true, TagName = "IO.Auto", OnText = "合", OffText = "断", TiltAngle = 30, ShowText = true });
        Assert.True(knife.IsOn);
        Assert.Equal("IO.Auto", knife.TagName);
        Assert.Equal("合", knife.OnText);
        Assert.Equal("断", knife.OffText);
        Assert.Equal(30, knife.TiltAngle);

        var blower = RoundTrip(new BlowerWidget { Running = true, BladeCount = 8, OutletDirection = OutletDirection.Right, ShowText = true, Text = "引风机", SpeedScale = 0.2 });
        Assert.True(blower.Running);
        Assert.Equal(8, blower.BladeCount);
        Assert.Equal(OutletDirection.Right, blower.OutletDirection);
        Assert.True(blower.ShowText);
        Assert.Equal("引风机", blower.Text);
        Assert.Equal(0.2, blower.SpeedScale);
    }

    [Fact]
    public void LedWave_RoundTrip_PreservesDisplayProps()
    {
        var led = RoundTrip(new LedWidget { Digits = 5, Decimals = 2, Value = 12.34 });
        Assert.Equal(5, led.Digits);
        Assert.Equal(2, led.Decimals);
        Assert.Equal(12.34, led.Value);

        var wave = RoundTrip(new WaveWidget { SampleCount = 200, Min = -10, Max = 10 });
        Assert.Equal(200, wave.SampleCount);
        Assert.Equal(-10, wave.Min);
        Assert.Equal(10, wave.Max);
    }

    [Fact]
    public void GaugeWidget_RoundTrip_PreservesUnitTitleAndAlarm()
    {
        var original = new GaugeWidget
        {
            Name = "g",
            Min = 0, Max = 240, Value = 160,
            ArcAngle = GaugeArcAngle.ThreeQuarter,
            Unit = "km/h",
            DecimalPlaces = 2,
            CenterTitle = "当前车速",
            AlarmHigh = 200, AlarmLow = 20,
            WarningStart = 160, WarningEnd = 200,
            ShowProgressArc = true,
            ShowValue = false,
        };
        var r = RoundTrip(original);

        Assert.Equal(0, r.Min);
        Assert.Equal(240, r.Max);
        Assert.Equal(160, r.Value);
        Assert.Equal(GaugeArcAngle.ThreeQuarter, r.ArcAngle);
        Assert.Equal("km/h", r.Unit);
        Assert.Equal(2, r.DecimalPlaces);
        Assert.Equal("当前车速", r.CenterTitle);
        Assert.Equal(200, r.AlarmHigh);
        Assert.Equal(20, r.AlarmLow);
        Assert.Equal(160, r.WarningStart);
        Assert.Equal(200, r.WarningEnd);
        Assert.True(r.ShowProgressArc);
        Assert.False(r.ShowValue);
    }

    [Fact]
    public void GaugeWidget_Defaults_AreSane()
    {
        var w = new GaugeWidget();

        Assert.Equal(GaugeArcAngle.Half, w.ArcAngle);
        Assert.Equal(0, w.Min);
        Assert.Equal(100, w.Max);
        Assert.True(w.ShowValue);
        Assert.Equal("", w.Unit);
        Assert.Equal("", w.CenterTitle);
        Assert.Equal(1, w.DecimalPlaces);
        // 报警相关默认全部关闭，保证拖出来就是一张干净表盘
        Assert.Null(w.AlarmHigh);
        Assert.Null(w.AlarmLow);
        Assert.Null(w.WarningStart);
        Assert.Null(w.WarningEnd);
        Assert.False(w.ShowProgressArc);
        // 仪表为「上半部表盘 + 下半部文字」的横向布局，默认尺寸应宽大于高
        Assert.True(w.Width > w.Height);
    }

    [Fact]
    public void ScrollLabel_HasDirectionProperties()
    {
        var w = new ScrollLabelWidget
        {
            Direction = ScrollDirection.Right,
            PauseMs = 500,
            Loop = false
        };
        Assert.Equal(ScrollDirection.Right, w.Direction);
        Assert.Equal(500, w.PauseMs);
        Assert.False(w.Loop);
    }

    [Fact]
    public void InputWidgets_HaveThemeProperties()
    {
        var btn = new ButtonWidget { UseGradient = true, HoverColor = new ColorArgb(255, 1, 2, 3) };
        Assert.True(btn.UseGradient);
        Assert.Equal(new ColorArgb(255, 1, 2, 3), btn.HoverColor);

        var toggle = new ToggleSwitchWidget { OnColor = new ColorArgb(255, 0, 255, 0) };
        Assert.Equal(new ColorArgb(255, 0, 255, 0), toggle.OnColor);

        var slider = new SliderWidget { FillColor = new ColorArgb(255, 33, 150, 243) };
        Assert.Equal(new ColorArgb(255, 33, 150, 243), slider.FillColor);
    }

    // ─── 渲染 Tag 标记契约（Runtime 值刷新接线的前提）───

    /// <summary>在 STA 线程执行创建 WPF 元素的断言</summary>
    private static void StaRun(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new System.Reflection.TargetInvocationException(error);
    }

    /// <summary>DFS 查找子树中首个 Tag 匹配的 FrameworkElement</summary>
    private static T? FindTagged<T>(FrameworkElement root, string tag) where T : FrameworkElement
    {
        if (root.Tag?.ToString() == tag && root is T self) return self;
        foreach (var child in LogicalChildren(root))
        {
            var found = FindTagged<T>(child, tag);
            if (found != null) return found;
        }
        return null;
    }

    private static IEnumerable<FrameworkElement> LogicalChildren(FrameworkElement fe)
    {
        if (fe is Panel panel)
            foreach (var c in panel.Children) if (c is FrameworkElement f) yield return f;
        if (fe is Border { Child: FrameworkElement inner }) yield return inner;
        if (fe is ContentControl { Content: FrameworkElement content }) yield return content;
        if (fe is System.Windows.Controls.Decorator { Child: FrameworkElement deco }) yield return deco;
    }

    [Fact]
    public void ProgressBar_Render_HasProgressBarAndTextTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ProgressWidget { Shape = ProgressShape.Bar, ShowText = true, Width = 200, Height = 30 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<ProgressBar>(fe, "ProgressBar"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "ProgressText"));
        });
    }

    [Fact]
    public void ProgressRing_Render_HasRingArcTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ProgressWidget { Shape = ProgressShape.Ring, ShowText = true, Width = 100, Height = 100, Value = 50 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<System.Windows.Shapes.Path>(fe, "ProgressRingArc"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "ProgressText"));
        });
    }

    [Fact]
    public void Led_Render_HasLedPanelTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new LedWidget { Digits = 4, Decimals = 0, Value = 12 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<StackPanel>(fe, "LedPanel"));
        });
    }

    [Fact]
    public void Bottle_Render_HasLiquidAndTextTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new BottleWidget { ShowText = true, Width = 60, Height = 120, Min = 0, Max = 100, Value = 50 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<Border>(fe, "BottleLiquid"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "BottleText"));
        });
    }

    [Fact]
    public void Gauge_Render_HasNeedleValueUnitTitleTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget
            {
                Width = 260, Height = 180, Min = 0, Max = 240, Value = 160,
                Unit = "km/h", CenterTitle = "当前车速"
            };
            var fe = renderer.Render(w, designMode: false);

            // 运行时 UpdateGaugeValue 依赖这几个 Tag 定位子元素，缺一即静默失效
            Assert.NotNull(FindTagged<Polygon>(fe, "GaugeNeedle"));
            Assert.NotNull(FindTagged<Ellipse>(fe, "GaugeCenterCap"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "GaugeValue"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "GaugeUnit"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "GaugeTitle"));
        });
    }

    [Fact]
    public void Gauge_Render_HidesUnitAndTitle_WhenEmpty()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget { Width = 260, Height = 180, Max = 100, Value = 50 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<TextBlock>(fe, "GaugeValue"));
            Assert.Null(FindTagged<TextBlock>(fe, "GaugeUnit"));
            Assert.Null(FindTagged<TextBlock>(fe, "GaugeTitle"));
        });
    }

    /// <summary>指针的旋转中心必须精确落在圆心 (cx, cy)，且 WPF Shape 局部坐标 (0,0) = Canvas.SetLeft/Top。
    /// 之前的 bug：错写 RotateTransform(angle, halfW, len) + Canvas.SetLeft(cx-halfW) 导致实际旋转中心
    /// 在 (cx+halfW, cy+len)，值=中值时指针转到水平方向。锁定此契约避免再次回归。</summary>
    [Fact]
    public void Gauge_Render_NeedleAngleIsCorrectAtEndpoints()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();

            // Value=Min → 指针应指 StartDeg = -90°（半圆 9 点钟方向，水平向左）
            var wMin = new GaugeWidget
            {
                Width = 260, Height = 180, Min = 0, Max = 150, Value = 0
            };
            var feMin = renderer.Render(wMin, designMode: false);
            var rtMin = (RotateTransform)FindTagged<Polygon>(feMin, "GaugeNeedle")!.RenderTransform;
            Assert.Equal(-90, rtMin.Angle, 6);

            // Value=Max → 指针应指 StartDeg + SweepDeg = -90 + 180 = +90°（3 点钟方向，水平向右）
            var wMax = new GaugeWidget
            {
                Width = 260, Height = 180, Min = 0, Max = 150, Value = 150
            };
            var feMax = renderer.Render(wMax, designMode: false);
            var rtMax = (RotateTransform)FindTagged<Polygon>(feMax, "GaugeNeedle")!.RenderTransform;
            Assert.Equal(90, rtMax.Angle, 6);

            // Value=中值 → 指针应指 0°（12 点钟方向，正上方）
            var wMid = new GaugeWidget
            {
                Width = 260, Height = 180, Min = 0, Max = 150, Value = 75
            };
            var feMid = renderer.Render(wMid, designMode: false);
            var rtMid = (RotateTransform)FindTagged<Polygon>(feMid, "GaugeNeedle")!.RenderTransform;
            Assert.Equal(0, rtMid.Angle, 6);
        });
    }

    /// <summary>如果 Min 改为负值，Value=0 落在量程中点，指针应指 0°（12 点钟方向）。
    /// 这是用户改 Min 后容易误以为"指针错位"的典型场景——量程 [Min, Max] 把 0 放在中间了。</summary>
    [Fact]
    public void Gauge_Render_NeedleMidrangeWhenMinIsNegative()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget
            {
                Width = 260, Height = 180,
                Min = -75, Max = 75, Value = 0
            };
            var fe = renderer.Render(w, designMode: false);

            var rt = (RotateTransform)FindTagged<Polygon>(fe, "GaugeNeedle")!.RenderTransform;
            Assert.Equal(0, rt.Angle, 6);  // 中点 → 正上方
        });
    }
    [Fact]
    public void Gauge_Render_NeedleRootIsAtCenter()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget { Width = 260, Height = 180, Min = 0, Max = 100, Value = 50 };
            var fe = renderer.Render(w, designMode: false);

            var needle = FindTagged<Polygon>(fe, "GaugeNeedle");
            Assert.NotNull(needle);

            // 【实证结论】Polygon 的 Points 坐标是字面量：几何点 (px,py) 渲染在 Canvas (SetLeft+px, SetTop+py)。
            // 根部 (0,0) 要落在圆心 (cx, cy)：SetLeft = cx，SetTop = cy。
            // （此前曾错锁 cx-halfW / cy-len 契约——那是 bbox 理论的错误推导，已被
            //   Gauge_Render_NeedleRootVisualPosition 的渲染管线实测推翻。）
            var g = GaugeGeometry.Compute(w.Width, w.Height, w.ArcAngle);
            Assert.Equal(g.Cx, Canvas.GetLeft(needle), 4);
            Assert.Equal(g.Cy, Canvas.GetTop(needle), 4);

            // 旋转中心 (CenterX, CenterY) 必须是 (0,0)（局部原点=圆心）；旋转角 = 0°（中值 → 12 点钟）
            var rt = needle.RenderTransform as RotateTransform;
            Assert.NotNull(rt);
            Assert.Equal(0, rt.CenterX, 6);
            Assert.Equal(0, rt.CenterY, 6);
            Assert.Equal(0, rt.Angle, 6);
        });
    }

    /// <summary>属性面板必须暴露量程/单位/报警配置，否则用户无法调整仪表显示范围。</summary>
    [Fact]
    public void Gauge_Schema_ExposesMinMaxUnitAndAlarmProps()
    {
        RuntimeHelpers.RunClassConstructor(typeof(WidgetTypeRegistration).TypeHandle);
        var schema = WidgetRegistry.CreateDefault().GetSchema(nameof(WidgetType.Gauge));
        Assert.NotNull(schema);

        foreach (var name in new[] { "Min", "Max", "Value", "ArcAngle", "Unit", "CenterTitle",
                                     "DecimalPlaces", "AlarmHigh", "AlarmLow",
                                     "WarningStart", "WarningEnd" })
        {
            Assert.Contains(schema.Properties, p => p.Name == name);
        }

        // 量程三属性必须是数值编辑器且可写，否则面板上改不动
        foreach (var name in new[] { "Min", "Max", "Value" })
        {
            var prop = schema.Properties.First(p => p.Name == name);
            Assert.Equal("Numeric", prop.Editor);
            Assert.Equal(typeof(double), prop.PropertyType);
        }
    }

    /// <summary>量程首尾必须有刻度数字标注。majorStep 未必整除到 Max
    /// （实测 Max=240 → majorStep=50，主刻度只到 200；Max=150 → majorStep=20，只到 140），
    /// 若不强制补首尾，用户设了最大值却在表盘上看不到量程上限。</summary>
    [Theory]
    [InlineData(0, 240)]
    [InlineData(0, 150)]
    [InlineData(0, 100)]
    [InlineData(20, 260)]
    public void Gauge_Render_LabelsRangeEndpoints(double min, double max)
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget
            {
                Width = 260, Height = 180,
                Min = min, Max = max, Value = min
            };
            var fe = renderer.Render(w, designMode: false);

            var labels = CollectAllText(fe);
            Assert.Contains(min.ToString("F0"), labels);
            Assert.Contains(max.ToString("F0"), labels);
        });
    }

    /// <summary>温度计与仪表盘共用同一套 ComputeMajorTick 刻度口径，量程首尾同样必须补标注。
    /// 否则 Max 非步长整数倍时刻度不打满，用户设了最大值却看不到量程上限。</summary>
    [Theory]
    [InlineData(0, 240)]
    [InlineData(0, 150)]
    [InlineData(0, 100)]
    [InlineData(20, 260)]
    public void Thermometer_Render_LabelsRangeEndpoints(double min, double max)
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ThermometerWidget { Min = min, Max = max, Value = min };
            var fe = renderer.Render(w, designMode: false);

            var labels = CollectAllText(fe);
            Assert.Contains(min.ToString("F0"), labels);
            Assert.Contains(max.ToString("F0"), labels);
        });
    }

    /// <summary>DFS 收集子树中所有 TextBlock 的文本</summary>
    private static List<string> CollectAllText(FrameworkElement root)
    {
        var result = new List<string>();
        void Walk(FrameworkElement fe)
        {
            if (fe is TextBlock tb && !string.IsNullOrEmpty(tb.Text))
                result.Add(tb.Text);
            foreach (var child in LogicalChildren(fe))
                Walk(child);
        }
        Walk(root);
        return result;
    }

    /// <summary>实证诊断：强制布局后用 TransformToVisual 查询指针根部 (0,0) 与尖端 (0,-len)
    /// 在控件根上的真实渲染位置。几何契约：根部必须落在圆心 (cx, cy)。
    /// 此前两次纯理论推导都翻车，本测试用渲染管线的实际输出作最终裁决。</summary>
    [Fact]
    public void Gauge_Render_NeedleRootVisualPosition()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new GaugeWidget { Width = 260, Height = 180, Min = 0, Max = 100, Value = 50 };
            var fe = renderer.Render(w, designMode: false);

            // 强制布局，让 Canvas.SetLeft/Top 与 RenderTransform 生效
            fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            fe.Arrange(new Rect(0, 0, w.Width, w.Height));
            fe.UpdateLayout();

            var needle = FindTagged<Polygon>(fe, "GaugeNeedle")!;
            Assert.NotNull(needle);

            var g = GaugeGeometry.Compute(w.Width, w.Height, w.ArcAngle);
            var t = needle.TransformToVisual(fe);
            var rootPt = t.Transform(new Point(0, 0));          // 期望 = 圆心 (cx, cy)
            var tipPt = t.Transform(new Point(0, -g.NeedleLen)); // 值=中值→角度0°→期望 = (cx, cy-len)

            Assert.True(
                Math.Abs(rootPt.X - g.Cx) < 1.5 && Math.Abs(rootPt.Y - g.Cy) < 1.5,
                $"指针根部实际渲染于 ({rootPt.X:F1}, {rootPt.Y:F1})，期望圆心 ({g.Cx:F1}, {g.Cy:F1})；" +
                $"尖端实际 ({tipPt.X:F1}, {tipPt.Y:F1})，期望 ({g.Cx:F1}, {g.Cy - g.NeedleLen:F1})");

            // ── 旋转中心验证：角度非 0 时才暴露旋转轴错误 ──
            // 值=Min → angle=-90° → 尖端 (0,-len) 绕圆心逆时针转 90° 后落在圆心正左方 (cx-len, cy)，根部不动。
            var wMin = new GaugeWidget { Width = 260, Height = 180, Min = 0, Max = 100, Value = 0 };
            var feMin = renderer.Render(wMin, designMode: false);
            feMin.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            feMin.Arrange(new Rect(0, 0, wMin.Width, wMin.Height));
            feMin.UpdateLayout();

            var needleMin = FindTagged<Polygon>(feMin, "GaugeNeedle")!;
            var gMin = GaugeGeometry.Compute(wMin.Width, wMin.Height, wMin.ArcAngle);
            var tMin = needleMin.TransformToVisual(feMin);
            var rootMin = tMin.Transform(new Point(0, 0));
            var tipMin = tMin.Transform(new Point(0, -gMin.NeedleLen));

            Assert.True(
                Math.Abs(rootMin.X - gMin.Cx) < 1.5 && Math.Abs(rootMin.Y - gMin.Cy) < 1.5,
                $"值=Min 时根部实际 ({rootMin.X:F1}, {rootMin.Y:F1})，期望圆心 ({gMin.Cx:F1}, {gMin.Cy:F1})");
            Assert.True(
                Math.Abs(tipMin.X - (gMin.Cx - gMin.NeedleLen)) < 1.5 && Math.Abs(tipMin.Y - gMin.Cy) < 1.5,
                $"值=Min 时尖端实际 ({tipMin.X:F1}, {tipMin.Y:F1})，期望圆心正左方 " +
                $"({gMin.Cx - gMin.NeedleLen:F1}, {gMin.Cy:F1}) —— 旋转中心若不在圆心，此断言必失败");
        });
    }

    // ─── 几何计算契约（渲染与运行时共用的角度映射）───

    [Fact]
    public void GaugeGeometry_MapsValueToExpectedAngle()
    {
        // 半圆：起始 -90°、扫过 180° → 最小值 -90°、中值 0°（12 点钟）、最大值 +90°
        var half = GaugeGeometry.Compute(260, 180, GaugeArcAngle.Half);
        Assert.Equal(-90, half.StartDeg, 6);
        Assert.Equal(180, half.SweepDeg, 6);
        Assert.Equal(-90, half.AngleFor(0, 0, 240), 6);
        Assert.Equal(0, half.AngleFor(120, 0, 240), 6);
        Assert.Equal(90, half.AngleFor(240, 0, 240), 6);
        // 越界值必须 clamp，否则指针会转出刻度带之外
        Assert.Equal(-90, half.AngleFor(-50, 0, 240), 6);
        Assert.Equal(90, half.AngleFor(999, 0, 240), 6);

        // 3/4 圆：起始 -135°、扫过 270°
        var tq = GaugeGeometry.Compute(260, 180, GaugeArcAngle.ThreeQuarter);
        Assert.Equal(-135, tq.StartDeg, 6);
        Assert.Equal(270, tq.SweepDeg, 6);
        Assert.Equal(-135, tq.AngleFor(0, 0, 240), 6);
        Assert.Equal(0, tq.AngleFor(120, 0, 240), 6);
        Assert.Equal(135, tq.AngleFor(240, 0, 240), 6);
    }

    [Fact]
    public void GaugeGeometry_KeepsNumeralOutsideNeedle()
    {
        // 刻度数字环必须排在指针尖端之外，否则指针扫过时会压住读数
        foreach (var arc in new[] { GaugeArcAngle.Half, GaugeArcAngle.ThreeQuarter })
        {
            var g = GaugeGeometry.Compute(260, 180, arc);
            Assert.True(g.NumeralR > g.NeedleLen);
            Assert.True(g.TickMajorInnerR < g.TickOuterR);
            Assert.True(g.TickMinorInnerR > g.TickMajorInnerR);
            Assert.True(g.NeedleLen < g.R);
        }
    }

    [Fact]
    public void Thermometer_Render_HasColumnAndTextTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ThermometerWidget { ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100, Value = 30 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<Border>(fe, "ThermometerColumn"));
            Assert.NotNull(FindTagged<TextBlock>(fe, "ThermometerText"));
        });
    }

    [Fact]
    public void Thermometer_Render_LiquidColumn_MatchesSharedGeometry()
    {
        // 验证渲染液柱的高度/位置严格等于 ThermometerGeometry 的共享计算，
        // 防止设计态与运行态几何漂移（P0 修复的回归护栏）。
        StaRun(() =>
        {
            const double width = 60, height = 160;
            var w = new ThermometerWidget { ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100, Value = 30 };
            var renderer = new ScreenRenderer();
            var fe = renderer.Render(w, designMode: false);

            var g = ThermometerGeometry.Compute(width, height, w.Min, w.Max);
            var level = Math.Clamp((w.Value - w.Min) / Math.Max(w.Max - w.Min, double.Epsilon), 0, 1);
            var liquidH = Math.Max(0, g.TubeAvailH * level);
            var expectedTop = g.TubeBottom - liquidH;

            var column = FindTagged<Border>(fe, "ThermometerColumn");
            Assert.NotNull(column);
            Assert.Equal(liquidH, column!.Height, 3);
            Assert.Equal(expectedTop, Canvas.GetTop(column), 3);
        });
    }

    [Fact]
    public void Thermometer_Render_DecimalPlaces_AppliedToText()
    {
        // 验证小数位属性生效：Value=30.5 + DecimalPlaces=1 应渲染为 "30.5℃"（P1-3）
        StaRun(() =>
        {
            var w = new ThermometerWidget { ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100, Value = 30.5, DecimalPlaces = 1 };
            var renderer = new ScreenRenderer();
            var fe = renderer.Render(w, designMode: false);

            var text = FindTagged<TextBlock>(fe, "ThermometerText");
            Assert.NotNull(text);
            Assert.Equal("30.5℃", text!.Text);
        });
    }

    [Fact]
    public void Thermometer_Render_AlarmHighColor_WhenOverThreshold()
    {
        // 验证越过高报警阈值时液柱变色为报警色（P2-7）
        StaRun(() =>
        {
            var w = new ThermometerWidget
            {
                ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100,
                Value = 90, AlarmHigh = 80, AlarmLow = null
            };
            var fe = new ScreenRenderer().Render(w, designMode: false);

            var column = FindTagged<Border>(fe, "ThermometerColumn");
            Assert.NotNull(column);
            var brush = Assert.IsType<LinearGradientBrush>(column!.Background);
            // 高报警色默认 (255,200,0,0) → R=200；正常色 MercuryColor 默认 R=220，可区分
            Assert.Equal(200, brush.GradientStops[1].Color.R);
        });
    }

    [Fact]
    public void Thermometer_Render_NormalColor_WhenBelowThreshold()
    {
        // 验证未越界时保持正常液柱色，且球泡内液带可寻址 Tag（P2-7）
        StaRun(() =>
        {
            var w = new ThermometerWidget
            {
                ShowText = true, Width = 60, Height = 160, Min = 0, Max = 100,
                Value = 50, AlarmHigh = 80, AlarmLow = null
            };
            var fe = new ScreenRenderer().Render(w, designMode: false);

            var column = FindTagged<Border>(fe, "ThermometerColumn");
            Assert.NotNull(column);
            var brush = Assert.IsType<LinearGradientBrush>(column!.Background);
            Assert.Equal(220, brush.GradientStops[1].Color.R); // 正常色 MercuryColor 默认 R=220

            Assert.NotNull(FindTagged<Ellipse>(fe, "ThermometerBulbLiquid"));
        });
    }

    [Fact]
    public void Conveyor_Render_HasBeltAndRollersTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ConveyorWidget { Width = 200, Height = 60 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<FrameworkElement>(fe, "ConveyorBelt"));
            Assert.NotNull(FindTagged<Canvas>(fe, "ConveyorPulleyL"));
            Assert.NotNull(FindTagged<Canvas>(fe, "ConveyorPulleyR"));
        });
    }

    [Fact]
    public void Conveyor_Render_HasPulleysDashAndText()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new ConveyorWidget
            {
                Style = ConveyorStyle.Upslope,
                Direction = ConveyorDirection.Reverse,
                ShowText = true,
                Text = "1# 皮带机",
                Width = 220,
                Height = 60
            };
            var fe = renderer.Render(w, designMode: false);

            // 端部滚筒（运行时按线速度转）+ 沿整条环路流动的带筋虚线
            Assert.NotNull(FindTagged<Canvas>(fe, "ConveyorPulleyL"));
            Assert.NotNull(FindTagged<Canvas>(fe, "ConveyorPulleyR"));
            Assert.NotNull(FindTagged<System.Windows.Shapes.Path>(fe, "ConveyorBeltDash"));

            var text = FindTagged<TextBlock>(fe, "ConveyorText");
            Assert.NotNull(text);
            Assert.Equal("1# 皮带机", text!.Text);
        });
    }

    [Fact]
    public void BarChart_Render_HasAxesGridBarsAndValues()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new BarGraphWidget
            {
                Width = 420,
                Height = 240,
                AutoScale = true,
                ShowGrid = true,
                ShowValue = true,
                Bars =
                {
                    new BarItem { Label = "周一", Value = 1.5 },
                    new BarItem { Label = "周二", Value = 2.8 },
                    new BarItem { Label = "周三", Value = 12.4 },
                }
            };
            var fe = renderer.Render(w, designMode: false);

            for (int i = 0; i < w.Bars.Count; i++)
            {
                var bar = FindTagged<Border>(fe, $"Bar{i}");
                Assert.NotNull(bar);
                Assert.True(bar!.Height > 0, $"第 {i} 根柱子应有高度");   // 有值就要画出来
                Assert.NotNull(FindTagged<TextBlock>(fe, $"BarValue{i}"));
                Assert.NotNull(FindTagged<TextBlock>(fe, $"BarLabel{i}"));
            }

            Assert.NotNull(FindTagged<FrameworkElement>(fe, "BarGrid0"));   // 网格线
            Assert.NotNull(FindTagged<TextBlock>(fe, "BarTick4"));           // Y 轴刻度
        });
    }

    [Fact]
    public void BarChart_AutoScale_RoundsToNiceTicks()
    {
        Assert.Equal(2000, BarChartGeometry.NiceCeil(1430), 3);   // 1430 → 2×10³
        Assert.Equal(10000, BarChartGeometry.NiceCeil(10000), 3);
        Assert.Equal(1, BarChartGeometry.NiceCeil(0.8), 3);
        Assert.Equal(5, BarChartGeometry.NiceCeil(3.2), 3);

        var w = new BarGraphWidget { Width = 400, Height = 200, AutoScale = true };
        var g = BarChartGeometry.Compute(w, new[] { 1430d, 900d });
        Assert.Equal(0, g.Lo, 3);
        Assert.Equal(2000, g.Hi, 3);
        Assert.True(g.PlotW > 0 && g.PlotH > 0);
    }

    [Fact]
    public void BarChart_BarsTagsAreCollectedForScan()
    {
        // 扫描侧必须收集 Bars 里绑定的变量，否则运行时读不到值（图表永远停在设计期预览值）
        var screen = new Hmi.Core.Screen
        {
            Widgets =
            {
                new BarGraphWidget
                {
                    Bars =
                    {
                        new BarItem { TagName = "数值.Speed" },
                        new BarItem { TagName = "数值.Count" },
                    }
                }
            }
        };

        var names = Hmi.Core.Screen.GetAllReferencedTagNames(new[] { screen });
        Assert.Contains("数值.Speed", names);
        Assert.Contains("数值.Count", names);
    }

    [Fact]
    public void BarGraph_SingleBar_StillRendersTrackAndFill()
    {
        // 兼容旧用法：Bars 为空时仍是"轨道 + 填充条"，按 Min/Max 归一化
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new BarGraphWidget { Width = 200, Height = 20, Min = 0, Max = 100, Value = 25 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<Border>(fe, "BarTrack"));
            var fill = FindTagged<Border>(fe, "BarFill");
            Assert.NotNull(fill);
            Assert.Equal(50, fill!.Width, 3);   // 25/100 × 200
        });
    }

    [Fact]
    public void Blower_Render_HasBladesTag()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new BlowerWidget { BladeCount = 6, Width = 80, Height = 80 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<Canvas>(fe, "BlowerBlades"));
        });
    }

    [Fact]
    public void Blower_Render_OutletDirectionAndText()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new BlowerWidget { OutletDirection = OutletDirection.Right, ShowText = true, Text = "引风机", Width = 160, Height = 200 };
            var fe = renderer.Render(w, designMode: false);

            Assert.NotNull(FindTagged<Canvas>(fe, "BlowerBlades"));
            var text = FindTagged<TextBlock>(fe, "BlowerText");
            Assert.NotNull(text);
            Assert.Equal("引风机", text!.Text);
        });
    }

    [Fact]
    public void KnifeSwitch_Render_HasDialPointerAndFixedLabels()
    {
        StaRun(() =>
        {
            var renderer = new ScreenRenderer();
            var w = new KnifeSwitchWidget { IsOn = false, ShowText = true, OnText = "合上", OffText = "断开", Width = 120, Height = 120 };
            var fe = renderer.Render(w, designMode: false);

            // 渲染成 Button，运行时才挂得上点击切换
            Assert.IsType<System.Windows.Controls.Button>(fe);
            Assert.NotNull(FindTagged<FrameworkElement>(fe, "KnifePointer"));
            Assert.NotNull(FindTagged<Border>(fe, "KnifeGrip"));

            // 两态文字固定在盘面两侧，不随手柄移动
            Assert.Equal("断开", FindTagged<TextBlock>(fe, "KnifeTextOff")!.Text);
            Assert.Equal("合上", FindTagged<TextBlock>(fe, "KnifeTextOn")!.Text);
        });
    }

    [Fact]
    public void KnifeSwitch_LeverAngle_SwingsBetweenStates()
    {
        var w = new KnifeSwitchWidget { TiltAngle = 45 };
        Assert.Equal(-45, w.LeverAngle(true));      // 合上：闸刀偏右
        Assert.Equal(-135, w.LeverAngle(false));    // 断开：闸刀偏左（两态相差 90°）

        w.TiltAngle = 30;
        Assert.Equal(-30, w.LeverAngle(true));
        Assert.Equal(-150, w.LeverAngle(false));
    }

    [Fact]
    public void Thermometer_ResolveDecimals_UsesTagDataType()
    {
        // 整数族强制 0 位（忽略 DecimalPlaces 配置）
        Assert.Equal(0, ScreenRenderer.ResolveDecimals(DataType.Int16, 3));
        Assert.Equal(0, ScreenRenderer.ResolveDecimals(DataType.Int32, 3));
        Assert.Equal(0, ScreenRenderer.ResolveDecimals(DataType.Byte, 2));
        Assert.Equal(0, ScreenRenderer.ResolveDecimals(DataType.UInt64, 5));
        // 浮点族使用配置的小数位
        Assert.Equal(2, ScreenRenderer.ResolveDecimals(DataType.Float, 2));
        Assert.Equal(1, ScreenRenderer.ResolveDecimals(DataType.Double, 1));
        // 非数值类型回落到配置值
        Assert.Equal(3, ScreenRenderer.ResolveDecimals(DataType.String, 3));
    }

    // ─── 新建控件初始尺寸契约（防止被改回基类默认 100×40）───

    [Fact]
    public void Thermometer_DefaultSize_IsVertical()
    {
        var w = new ThermometerWidget();
        Assert.Equal(90, w.Width);
        Assert.Equal(220, w.Height);
    }

    [Fact]
    public void AnalogClock_DefaultSize_IsSquare()
    {
        var w = new AnalogClockWidget();
        Assert.Equal(180, w.Width);
        Assert.Equal(180, w.Height);
    }
}
