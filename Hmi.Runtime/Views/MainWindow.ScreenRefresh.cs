using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse; // 避免与 System.IO.Path 冲突，仅别名导入所需 Shape 类型
using Polygon = System.Windows.Shapes.Polygon;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;
using Hmi.Scripting;
using Hmi.Storage;

namespace Hmi.Runtime.Views;

public partial class MainWindow
{

    private void RefreshScreen()
    {
        // 仅在导航或首次渲染时重建整个视觉树
        if (_needsFullRender)
        {
            // 重建视觉树前先收起数字键盘/就地编辑框：就地编辑框挂在 ScreenHost 上，
            // 若被 Clear 掉而状态未复位，会残留 _editingWidget 引用导致控件永久隐藏。
            CloseNumericInput();

            var layered = _renderer.RenderLayered(_currentBottomScreen, _currentMainScreen, _currentTopScreen, false);
            ScreenHost.Children.Clear();
            ScreenHost.Width = _currentMainScreen.Width;
            ScreenHost.Height = _currentMainScreen.Height;
            ScreenHost.Children.Add(layered);

            // 注册控件的交互事件（仅重建时执行一次，避免重复注册）
            RegisterWidgetEvents(ScreenHost);

            _needsFullRender = false;
        }

        // 每周期更新数据绑定
        UpdateDisplayValues(ScreenHost, _cache.Snapshot());
    }

    /// <summary>
    /// 穿透 ScreenRenderer.EnsureBorderRadius 产生的圆角包裹 Border，
    /// 获取内部实际交互控件（Button/TextBox/ProgressBar 等）。
    /// 自然 Border（如 TextLabel 外层）不会被误穿透，因为其内部子元素不带 Widget Tag。
    /// </summary>
    private static FrameworkElement UnwrapBorderRadius(FrameworkElement fe)
    {
        if (fe is Border border
            && border.Child is FrameworkElement inner
            && inner.Tag is Widget)
            return inner;
        return fe;
    }

    /// <summary>
    /// DFS 递归遍历渲染树，枚举所有 Tag=Widget 的交互节点。
    /// 仅递归 Panel 子节点，叶元素（TextBlock 等）跳过。
    /// Runtime 用 RenderLayered 把多层画面塞进单个 rootGrid，直接遍历 ScreenHost.Children
    /// 只会命中根节点而漏掉内部控件，因此必须递归到每一层。
    /// </summary>
    private static IEnumerable<(FrameworkElement actual, Widget w)> EnumerateWidgets(FrameworkElement root)
    {
        if (root is not Panel panel) yield break;

        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement fe) continue;

            var actual = UnwrapBorderRadius(fe);
            if (actual.Tag is Widget w)
            {
                yield return (actual, w);
            }
            else if (actual is Panel inner)
            {
                foreach (var it in EnumerateWidgets(inner))
                    yield return it;
            }
        }
    }

    private void UpdateDisplayValues(Panel root, IReadOnlyDictionary<string, TagValue> values)
    {
        foreach (var child in root.Children)
        {
            if (child is FrameworkElement fe && fe.Tag is Widget w)
            {
                // 编辑中的控件暂停刷新：否则 200ms 轮询会用 PLC 值覆盖用户正在输入的内容
                if (!ReferenceEquals(w, _numericWidget) && !ReferenceEquals(w, _editingWidget))
                {
                    var actual = UnwrapBorderRadius(fe);
                    // 权限灰显：用户安全级别低于控件要求时禁用
                    ApplySecurityLevel(actual, w);
                    UpdateWidgetValue(actual, w, values);
                }
            }
            if (child is Panel panel)
                UpdateDisplayValues(panel, values);
        }
    }

    /// <summary>根据当前用户安全级别灰显/禁用控件</summary>
    private void ApplySecurityLevel(FrameworkElement fe, Widget w)
    {
        if (w.MinSecurityLevel <= 0) return; // 无限制

        bool hasAccess = _auth.HasSecurityLevel(w.MinSecurityLevel);

        if (!hasAccess)
        {
            fe.Opacity = 0.3;
            fe.IsEnabled = false;
            if (fe is Control ctrl)
                ctrl.IsEnabled = false;
        }
        else
        {
            fe.Opacity = w.Opacity;
            fe.IsEnabled = true;
            if (fe is Control ctrl)
                ctrl.IsEnabled = true;
        }
    }

    /// <summary>
    /// 绑定 Key 非空但缓存快照未命中时输出一次性告警（按 控件类型+Key 去重，不刷屏）。
    /// 常见根因：控件的「数据来源/直接地址/目标设备」与画面轮询的虚拟 Tag 不一致——
    /// 例如漏选目标设备（key=D20，实际轮询的是 ModbusPro|D20），或绑定了不存在的变量。
    /// values 为空（冷启动尚无任何轮询结果）时跳过，避免全员误报。
    /// </summary>
    private void WarnIfBindingKeyMissing(Widget w, string? bindingKey, IReadOnlyDictionary<string, TagValue> values)
    {
        if (string.IsNullOrEmpty(bindingKey) || values.Count == 0 || values.ContainsKey(bindingKey)) return;

        if (!_bindingMissWarned.Add((w.GetType(), bindingKey))) return;

        if (w is not IHasDataBinding d) return;
        Logger.Warn("[Bind] 控件绑定未命中缓存快照（运行时将读不到值）: widget={Widget}, key={Key}, dataSource={Source}, directAddress={Addr}, device={Device}。" +
                    "请核对控件的数据来源/直接地址/目标设备与画面轮询虚拟 Tag 是否一致",
            w.GetType().Name, bindingKey, d.DataSource, d.DirectAddress, d.DirectDeviceId);
    }

    private void UpdateWidgetValue(FrameworkElement fe, Widget w,
        IReadOnlyDictionary<string, TagValue> values)
    {
        var bindingKey = (w as IHasDataBinding)?.GetBindingKey();
        WarnIfBindingKeyMissing(w, bindingKey, values);

        switch (w)
        {
            case NumericWidget nw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var ntv):
                // 数值控件：AllowInput=false 渲染为 Border+TextBlock；AllowInput=true 渲染为 Button(Content=TextBlock)
                var numVal = RawValue.ToDouble(ntv.Raw);
                var numText = numVal.ToString($"F{nw.Decimals}");
                numText = string.IsNullOrEmpty(nw.Unit) ? numText : $"{numText} {nw.Unit}";
                if (fe is TextBlock ntb)
                {
                    ntb.Text = numText;
                }
                else if (fe is System.Windows.Controls.Button nbtn && nbtn.Content is TextBlock ntb2)
                {
                    ntb2.Text = numText;
                }
                break;

            case BarGraphWidget bg when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var bv):
                if (fe is ProgressBar pb)
                    pb.Value = Math.Clamp(RawValue.ToDouble(bv.Raw), bg.Min, bg.Max);
                break;

            case LampWidget lw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var lv):
                var lampValue = RawValue.ToBool(lv.Raw);
                if (fe is System.Windows.Shapes.Ellipse ell)
                {
                    var c = lampValue ? lw.OnColor : lw.OffColor;
                    ell.Fill = new SolidColorBrush(new Color { A = c.A, R = c.R, G = c.G, B = c.B });
                }
                break;

            case NumStateLampWidget nsl when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var nslv):
                if (fe is Border { Child: Grid nslGrid })
                {
                    // 无值(Raw 为 null)时按 0 处理，文本显示 0 而非空白
                    var val = RawValue.ToDouble(nslv.Raw);
                    var matchedColor = nsl.DefaultColor;
                    foreach (var (min, max, color) in nsl.Thresholds)
                    {
                        if (val >= min && val <= max)
                        {
                            matchedColor = color;
                            break;
                        }
                    }
                    foreach (var child in nslGrid.Children)
                    {
                        switch (child)
                        {
                            case System.Windows.Shapes.Ellipse nslEll:
                                nslEll.Fill = new SolidColorBrush(new Color { A = matchedColor.A, R = matchedColor.R, G = matchedColor.G, B = matchedColor.B });
                                break;
                            case TextBlock nslTb:
                                nslTb.Text = val.ToString();
                                break;
                        }
                    }
                }
                break;

            case DynamicTextWidget dt when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var dtv):
                if (fe is Border { Child: TextBlock dtTb })
                {
                    var rawVal = RawValue.ToDouble(dtv.Raw);
                    dtTb.Text = string.IsNullOrEmpty(dt.Format)
                        ? rawVal.ToString()
                        : string.Format($"{{0:{dt.Format}}}", rawVal);
                }
                break;

            case ScrollLabelWidget st when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var stv):
                if (fe is Border { Child: TextBlock stTb })
                    stTb.Text = stv.Raw?.ToString() ?? "";
                break;

            case LiquidLevelWidget ll when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var llv):
                if (fe is ProgressBar llPb)
                    llPb.Value = Math.Clamp(RawValue.ToDouble(llv.Raw), ll.Min, ll.Max);
                break;

            case StateImageWidget si when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var siv):
                if (fe is Image siImg)
                {
                    var val = RawValue.ToInt(siv.Raw);
                    var matched = si.States.FirstOrDefault(s => s.Value == val);
                    if (!string.IsNullOrEmpty(matched.Image))
                    {
                        try
                        {
                            var resolvedPath = System.IO.Path.IsPathRooted(matched.Image)
                                ? matched.Image : System.IO.Path.GetFullPath(matched.Image);
                            siImg.Source = ImageCache.GetOrLoad(resolvedPath);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"[StateImageWidget] 加载图片失败: {ex.Message}");
                        }
                    }
                }
                break;

            case ToggleSwitchWidget ts when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var sv):
                var switchOn = RawValue.ToBool(sv.Raw);
                if (fe is Button btn)
                    btn.Content = switchOn ? ts.OnText : ts.OffText;
                break;

            case ClockWidget cw:
                // 时钟渲染为 Border→TextBlock；fe 可能是 Border（非 BorderRadius 包裹时）
                var clockTb = (fe as Border)?.Child as TextBlock ?? fe as TextBlock;
                if (clockTb == null) break;

                if (cw.Mode != ClockMode.System && !string.IsNullOrEmpty(bindingKey)
                    && values.TryGetValue(bindingKey, out var cv))
                {
                    var secs = RawValue.ToDouble(cv.Raw);
                    clockTb.Text = ClockWidget.FormatSeconds(secs, cw.TimeFormat, cw.BlinkColon);
                }
                else
                {
                    clockTb.Text = ClockWidget.GetDisplayText(cw);
                }
                break;

            case AnalogClockWidget acw:
                // 表盘时钟指针与星期/日期随系统时间刷新；仿真/离线无需绑定变量
                ScreenRenderer.ApplyAnalogClockAngles(fe, acw, acw.GetNow());
                break;

            case TextInputWidget ti when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var tv):
                if (fe is TextBox textTb) textTb.Text = tv.Raw?.ToString() ?? "";
                break;

            case SliderWidget sl when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var sv):
                if (fe is System.Windows.Controls.Slider sld)
                    sld.Value = Math.Clamp(RawValue.ToDouble(sv.Raw), sl.Min, sl.Max);
                break;

            case DropdownSelectWidget ds when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var dv):
                if (fe is ComboBox cb)
                {
                    var idx = RawValue.ToInt(dv.Raw);
                    if (idx >= 0 && idx < cb.Items.Count)
                        cb.SelectedIndex = idx;
                }
                break;

            case BitStateSetWidget bss when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var bv):
                if (fe is Button bssBtn)
                {
                    var currentWord = RawValue.ToInt(bv.Raw);
                    var bitOn = (currentWord & (1 << bss.Bit)) != 0;
                    bssBtn.Background = bitOn ? Brushes.LightGreen : Brushes.LightGoldenrodYellow;
                }
                break;

            case ProgressWidget pw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var pv):
                UpdateProgressValue(fe, pw, RawValue.ToDouble(pv.Raw));
                break;

            case LedWidget led when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var ledv):
                UpdateLedValue(fe, led, RawValue.ToDouble(ledv.Raw));
                break;

            case WaveWidget ww when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var wv):
                UpdateWaveValue(fe, ww, bindingKey, RawValue.ToDouble(wv.Raw));
                break;

            case PipeWidget pipe when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var pipev):
                SetPipeFlowing(fe, RawValue.ToBool(pipev.Raw));
                break;

            case ValveWidget valve when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var valvev):
                UpdateValveValue(fe, valve, RawValue.ToBool(valvev.Raw));
                break;

            case BlowerWidget blw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var blwv):
                SetWidgetRunning(fe, blw, RawValue.ToBool(blwv.Raw));
                break;

            case ConveyorWidget cw when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var cwv):
                SetWidgetRunning(fe, cw, RawValue.ToBool(cwv.Raw));
                break;

            case BottleWidget bottle when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var botv):
                UpdateBottleValue(fe, bottle, RawValue.ToDouble(botv.Raw));
                break;

            case ThermometerWidget thermo when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var thv):
                UpdateThermometerValue(fe, thermo, RawValue.ToDouble(thv.Raw), thv.DataType);
                break;

            case GaugeWidget gauge when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var gv):
                UpdateGaugeValue(fe, gauge, RawValue.ToDouble(gv.Raw), gv.DataType);
                break;

            // 以上 case 覆盖全部内置控件；未命中的即第三方插件控件，
            // 回退到 Schema 上登记的 ValueUpdater，使插件无需修改本类即可参与运行时刷新。
            default:
                var updater = _widgetRegistry.GetSchema(w)?.ValueUpdater;
                if (updater != null)
                    updater(fe, w, bindingKey, values);
                break;
        }
    }

    /// <summary>进度条：Bar 形态更新 ProgressBar.Value，Ring 形态重建填充弧，并刷新百分比文本。</summary>
    private void UpdateProgressValue(FrameworkElement fe, ProgressWidget w, double val)
    {
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var percent = Math.Clamp((val - w.Min) / range, 0, 1);
        var percent100 = percent * 100;
        var text = $"{percent100.ToString($"F{w.Decimals}")}%";

        // Bar 形态：无 ShowText 时 fe 直接是 ProgressBar；有 ShowText 时 fe 是 Grid
        if (w.Shape == ProgressShape.Bar)
        {
            var bar = fe as ProgressBar ?? ScreenRenderer.FindTaggedChild<ProgressBar>(fe, "ProgressBar");
            if (bar != null) bar.Value = percent100;

            var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "ProgressText");
            if (textBlock != null) textBlock.Text = text;
            return;
        }

        // Ring 形态：更新填充弧 Path.Data 与文本
        UpdateProgressRing(fe, w, percent, text);
    }

    private void UpdateProgressRing(FrameworkElement fe, ProgressWidget w, double percent, string text)
    {
        var size = Math.Min(w.Width, w.Height);
        if (size <= 0) size = 50;
        var r = size / 2 * 0.8;
        var cx = w.Width / 2;
        var cy = w.Height / 2;

        var arc = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Path>(fe, "ProgressRingArc");
        if (arc != null)
        {
            var startAngle = -90.0;
            var sweep = 360.0 * percent;
            if (sweep > 0.001)
            {
                var fig = new PathFigure { StartPoint = PointOnCircle(cx, cy, r, startAngle) };
                fig.Segments.Add(new ArcSegment(PointOnCircle(cx, cy, r, startAngle + sweep),
                    new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, false));
                var geom = new PathGeometry();
                geom.Figures.Add(fig);
                arc.Data = geom;
                arc.Visibility = Visibility.Visible;
            }
            else
            {
                arc.Visibility = Visibility.Collapsed;
            }
        }

        var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "ProgressText");
        if (textBlock != null) textBlock.Text = text;
    }

    private static Point PointOnCircle(double cx, double cy, double r, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180;
        return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }

    /// <summary>LED 数码管：定位 Tag=LedPanel 的 StackPanel，重绘七段。</summary>
    private void UpdateLedValue(FrameworkElement fe, LedWidget w, double val)
    {
        var panel = ScreenRenderer.FindTaggedChild<StackPanel>(fe, "LedPanel");
        if (panel == null) return;

        var text = ScreenRenderer.FormatLedText(val, w.Digits, w.Decimals);
        var onBrush = new SolidColorBrush(ToMediaColor(w.OnColor));
        var offBrush = new SolidColorBrush(ToMediaColor(w.OffColor));
        ScreenRenderer.PopulateLedPanel(panel, text, w.SegmentRatio, onBrush, offBrush);
    }

    /// <summary>波形图：维护每控件 FIFO 采样缓冲，追加新点并滚动平移 Polyline.Points。</summary>
    private void UpdateWaveValue(FrameworkElement fe, WaveWidget w, string bindingKey, double val)
    {
        var line = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Polyline>(fe, "WaveLine");
        if (line == null) return;

        var count = Math.Max(10, w.SampleCount);
        if (!_waveBuffers.TryGetValue(bindingKey, out var buffer))
        {
            buffer = new Queue<double>(count);
            _waveBuffers[bindingKey] = buffer;
        }

        // 归一化到 0~1
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var norm = Math.Clamp((val - w.Min) / range, 0, 1);

        buffer.Enqueue(norm);
        while (buffer.Count > count) buffer.Dequeue();

        // 用当前缓冲重建 Points（滚动效果）
        var pts = new PointCollection();
        var samples = buffer.ToArray();
        int n = samples.Length;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Math.Max(n - 1, 1);
            double y = w.Height - samples[i] * w.Height;
            pts.Add(new Point(t * w.Width, y));
        }
        line.Points = pts;
    }

    /// <summary>管道：切换 PipeFlow 元素可见性（流动动画由 _animTimer 驱动平移）。</summary>
    private void SetPipeFlowing(FrameworkElement fe, bool flowing)
    {
        var flow = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "PipeFlow");
        if (flow != null) flow.Visibility = flowing ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>阀门：更新手柄角度（开=0°/关=90°）与状态指示环颜色。</summary>
    private void UpdateValveValue(FrameworkElement fe, ValveWidget w, bool isOpen)
    {
        var handle = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "ValveHandle");
        if (handle != null && handle.RenderTransform is RotateTransform rt)
            rt.Angle = isOpen ? 0 : 90;

        var ring = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Ellipse>(fe, "ValveStateRing");
        if (ring != null)
        {
            var c = isOpen ? w.OpenColor : w.ClosedColor;
            ring.Stroke = new SolidColorBrush(ToMediaColor(c));
        }
    }

    /// <summary>鼓风机/传送带：更新控件 Running 状态（动画由 _animTimer 依据 Running 驱动）。</summary>
    private static void SetWidgetRunning(FrameworkElement fe, DataBoundWidget w, bool running)
    {
        // Running 状态直接写入控件模型，动画定时器读取它决定是否运动。
        // 控件模型由 EnumerateWidgets 枚举，与渲染树节点一一对应。
        switch (w)
        {
            case BlowerWidget bw: bw.Running = running; break;
            case ConveyorWidget cw: cw.Running = running; break;
        }
    }

    /// <summary>瓶子：液位 Border 高度按 Min/Max 归一化 + 数值文本刷新。</summary>
    private void UpdateBottleValue(FrameworkElement fe, BottleWidget w, double val)
    {
        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((val - w.Min) / range, 0, 1);

        var liquid = ScreenRenderer.FindTaggedChild<Border>(fe, "BottleLiquid");
        if (liquid != null) liquid.Height = w.Height * level;

        var textBlock = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "BottleText");
        if (textBlock != null) textBlock.Text = val.ToString("F0");
    }

    /// <summary>温度计：液柱 Border 高度按 Min/Max 归一化（从底部向上生长）+ 数值文本刷新。
    /// dataType 为绑定 Tag 的数据类型：整数族强制 0 位小数，浮点族按 DecimalPlaces 显示。</summary>
    private void UpdateThermometerValue(FrameworkElement fe, ThermometerWidget w, double val, DataType dataType)
    {
        const double MIN_W = 40, MIN_H = 80;
        var width = Math.Max(w.Width, MIN_W);
        var height = Math.Max(w.Height, MIN_H);

        var range = Math.Max(w.Max - w.Min, double.Epsilon);
        var level = Math.Clamp((val - w.Min) / range, 0, 1);

        // 与渲染共用同一套几何，保证运行时液柱与设计态玻璃管/球泡对齐
        var g = ThermometerGeometry.Compute(width, height, w.Min, w.Max);
        var liquidH = Math.Max(0, g.TubeAvailH * level);

        // 缓存子元素引用，避免每次刷新都遍历可视化树（P1-5）
        var refs = _thermoRefs.GetValue(fe, f =>
        {
            var r = new ThermoRefs();
            r.Column = ScreenRenderer.FindTaggedChild<Border>(f, "ThermometerColumn");
            r.BulbLiquid = ScreenRenderer.FindTaggedChild<Ellipse>(f, "ThermometerBulbLiquid");
            r.Text = ScreenRenderer.FindTaggedChild<TextBlock>(f, "ThermometerText");
            return r;
        });

        if (refs.Column != null)
        {
            refs.Column.Height = liquidH;
            // Canvas 子元素定位只认 Canvas.Top/Left（Margin 无效）；改用 Canvas.SetTop 让液柱自底向上生长
            Canvas.SetTop(refs.Column, g.TubeBottom - liquidH);
        }

        // 越界变色：仅在颜色变化时重建 Brush（高频刷新下避免无谓分配，P2-7）
        ScreenRenderer.ResolveThermometerMercury(w, val, out var mercury, out var light);
        if (refs.LastMercury != mercury)
        {
            refs.LastMercury = mercury;
            var brush = new LinearGradientBrush(light, mercury, 90.0);
            if (refs.Column != null) refs.Column.Background = brush;
            if (refs.BulbLiquid != null) refs.BulbLiquid.Fill = brush; // Ellipse 继承 Shape，用 Fill 而非 Background
        }

        if (refs.Text != null)
        {
            // 运行时按绑定 Tag 数据类型决定小数位：整数强制 0 位；float/double 用 DecimalPlaces
            var decimals = ScreenRenderer.ResolveDecimals(dataType, w.DecimalPlaces);
            refs.Text.Text = ScreenRenderer.FormatNumericText(val, decimals, w.Unit, string.Empty);
        }
    }

    /// <summary>仪表盘：指针角度按 Min/Max 归一化旋转 + 中央数值文本刷新 + 越限变色。
    /// dataType 为绑定 Tag 的数据类型：整数族强制 0 位小数；float/double 用 DecimalPlaces。
    /// 几何与配色分别取自 GaugeGeometry.Compute / ScreenRenderer.ResolveGaugeValueColor，
    /// 与 RenderGauge 共用同一套计算，保证设计态与运行态完全一致。</summary>
    private void UpdateGaugeValue(FrameworkElement fe, GaugeWidget w, double val, DataType dataType)
    {
        var g = GaugeGeometry.Compute(w.Width, w.Height, w.ArcAngle);

        var refs = _gaugeRefs.GetValue(fe, f => new GaugeRefs
        {
            Needle = ScreenRenderer.FindTaggedChild<Polygon>(f, "GaugeNeedle"),
            CenterCap = ScreenRenderer.FindTaggedChild<Ellipse>(f, "GaugeCenterCap"),
            Value = ScreenRenderer.FindTaggedChild<TextBlock>(f, "GaugeValue"),
        });

        // 指针：只改 Angle，保留渲染时设定的旋转中心（局部坐标 halfW, len），确保绕圆心旋转
        if (refs.Needle?.RenderTransform is RotateTransform rt)
            rt.Angle = g.AngleFor(val, w.Min, w.Max);

        // 越限变色：仅在报警色变化时重建 Brush（高频刷新下避免无谓分配，P2-7）。
        // 报警时指针、中心圆帽、中央数值统一切换为报警色；恢复常态则回到各自配置色。
        var alarm = ScreenRenderer.ResolveGaugeValueColor(w, val);
        if (refs.LastAlarm != alarm)
        {
            refs.LastAlarm = alarm;
            var needleColor = alarm ?? ToMediaColor(w.NeedleColor);
            if (refs.Needle != null) refs.Needle.Fill = new SolidColorBrush(needleColor);
            if (refs.CenterCap != null) refs.CenterCap.Fill = new SolidColorBrush(needleColor);
            if (refs.Value != null)
                refs.Value.Foreground = new SolidColorBrush(alarm ?? ToMediaColor(w.ValueColor));
        }

        if (refs.Value != null)
        {
            var decimals = ScreenRenderer.ResolveDecimals(dataType, w.DecimalPlaces);
            refs.Value.Text = ScreenRenderer.FormatNumericText(val, decimals, null);
        }
    }

    /// <summary>
    /// 每 50ms 依据控件 Running/Flowing 状态做增量动画：
    /// 管道流动（平移 PipeFlow）、鼓风机扇叶旋转（累加 BlowerBlades 角度）、传送带滚轮旋转。
    /// </summary>
    private void UpdateAnimations(double dt)
    {
        foreach (var (actual, w) in EnumerateWidgets(ScreenHost))
        {
            switch (w)
            {
                case PipeWidget pipe when pipe.Flowing:
                    AnimatePipe(actual, pipe, dt);
                    break;
                case BlowerWidget blower when blower.Running:
                    AnimateBlower(actual, blower, dt);
                    break;
                case ConveyorWidget conveyor when conveyor.Running:
                    AnimateConveyor(actual, conveyor, dt);
                    break;
            }
        }
    }

    private void AnimatePipe(FrameworkElement fe, PipeWidget w, double dt)
    {
        var flow = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "PipeFlow");
        if (flow == null) return;

        var delta = w.FlowSpeed * dt;
        // 累计偏移，超出一个周期后回卷，形成连续流动
        var existing = flow.RenderTransform as TranslateTransform;
        var offset = existing?.X ?? 0;
        offset += delta;

        var cycle = w.Direction == PipeDirection.Horizontal ? w.Width : w.Height;
        if (cycle > 0) offset %= cycle;

        flow.RenderTransform = new TranslateTransform(offset, 0);
    }

    private void AnimateBlower(FrameworkElement fe, BlowerWidget w, double dt)
    {
        var blades = ScreenRenderer.FindTaggedChild<Canvas>(fe, "BlowerBlades");
        if (blades == null) return;

        var existing = blades.RenderTransform as RotateTransform;
        var angle = existing?.Angle ?? 0;
        angle = (angle + w.Speed * dt) % 360;

        // 围绕扇叶面板中心旋转
        blades.RenderTransform = new RotateTransform(angle, blades.Width / 2, blades.Height / 2);
        blades.RenderTransformOrigin = new Point(0.5, 0.5);
    }

    private void AnimateConveyor(FrameworkElement fe, ConveyorWidget w, double dt)
    {
        var rollers = ScreenRenderer.FindTaggedChild<Canvas>(fe, "ConveyorRollers");
        if (rollers == null) return;

        var delta = w.Speed * dt;
        // 平移滚轮面板，模拟皮带前进；累计偏移按滚轮间距回卷
        var existing = rollers.RenderTransform as TranslateTransform;
        var offset = existing?.X ?? 0;
        offset += delta;

        var count = Math.Max(2, w.RollerCount);
        var spacing = w.Width * 0.8 / (count - 1);
        if (spacing > 0) offset %= spacing;

        rollers.RenderTransform = new TranslateTransform(offset, 0);
    }

    // 波形缓冲：bindingKey → 采样点队列（供 WaveWidget 滚动刷新）
    private readonly Dictionary<string, Queue<double>> _waveBuffers = new();

    // 绑定 Key 未命中缓存的一次性告警去重（控件类型+Key），防止 200ms 刷新热路径刷屏
    private readonly HashSet<(Type WidgetType, string Key)> _bindingMissWarned = new();

    // 温度计子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找液柱/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, ThermoRefs> _thermoRefs = new();

    // 仪表盘子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找指针/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, GaugeRefs> _gaugeRefs = new();
}
