using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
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
    // ─── 图表类控件的运行期状态（历史趋势 / 饼图） ───

    /// <summary>历史趋势控件 → 查询节流与样本缓存（按控件实例挂在弱表上，控件移除即回收）。</summary>
    private readonly ConditionalWeakTable<HistoricalTrendWidget, HistoryChartState> _historyStates = new();

    /// <summary>
    /// 饼图控件 → 上次套用的扇区数值。
    /// 值没变就不重绘：图例与占比文字要走 <c>FormattedText</c> 排版，5Hz 无脑重排是无谓开销。
    /// </summary>
    private readonly ConditionalWeakTable<PieChartWidget, double?[]> _pieAppliedValues = new();

    /// <summary>
    /// 用户填写的变量名 → 缓存键（引擎推送的 TagId，即变量全名）解析缓存。
    /// 工程加载时清空（见 <c>LoadProjectAsync</c> 里的 <c>_cacheKeyByTypedName.Clear()</c>），因为变量表换了。
    /// </summary>
    private readonly Dictionary<string, string?> _cacheKeyByTypedName = new(StringComparer.Ordinal);

    private void RefreshScreen()
    {
        // 仅在导航或首次渲染时重建整个视觉树
        if (_needsFullRender)
        {
            // 重建视觉树前先收起数字键盘/就地编辑框：就地编辑框挂在 ScreenHost 上，
            // 若被 Clear 掉而状态未复位，会残留编辑会话引用导致控件永久隐藏。
            CloseNumericInput();

            var layered = _renderer.RenderLayered(_currentBottomScreen, _currentMiddleScreen,
                _currentMainScreen, _currentTopScreen, false);
            ScreenHost.Children.Clear();
            ScreenHost.Width = _currentMainScreen.Width;
            ScreenHost.Height = _currentMainScreen.Height;
            // Viewbox 按 DesignRoot 的尺寸算缩放比例：逐画面覆盖分辨率时这里必须跟着变。
            DesignRoot.Width = _currentMainScreen.Width;
            DesignRoot.Height = _currentMainScreen.Height;
            ScreenHost.Children.Add(layered);

            // 画面重建 = 旧画面的音频元件随之消失（没有"停止"入口可点），先把全部播放停掉。
            // 放在这里而不是 RegisterWidgetEvents 里：弹窗打开也复用后者，不该掐断主画面背景音。
            StopAllSoundPlayback();

            // 注册控件的交互事件（仅重建时执行一次，避免重复注册）
            RegisterWidgetEvents(ScreenHost);

            // 底部导航条等"画面跳转"控件按当前画面刷新高亮（标出"你在这里"）
            RefreshScreenJumpHighlights();

            _needsFullRender = false;
        }

        // 每周期更新数据绑定：直接传缓存（只读字典视图）按需查值。
        // 此前每帧 _cache.Snapshot() 会整表拷贝一次（5000 变量 × 5 次/秒），纯 GC 开销。
        UpdateDisplayValues(ScreenHost, _cache);

        // 弹窗：内容数值回填 + 自动关闭 + 位触发（同一 200ms 节拍）
        RefreshPopups();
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
    /// <summary>
    /// 刷新画面跳转按钮的当前页高亮（底部导航条标出"你在这里"）。
    /// </summary>
    /// <remarks>
    /// 在视觉树重建后调用一次，不做定时轮询：层里按钮数量有限，遍历成本可忽略；
    /// 高亮只在切画面时变化，放进 200ms tick 是纯浪费。
    /// </remarks>
    private void RefreshScreenJumpHighlights()
    {
        ScreenRenderer.RefreshJumpHighlights(ScreenHost, _currentMainScreen?.Id);

        // 弹窗里的导航按钮同样标出"你在这里"（弹窗内容也是画面）
        foreach (var popup in _popups)
            ScreenRenderer.RefreshJumpHighlights(popup.Content, _currentMainScreen?.Id);
    }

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
                if (!_keypad.IsEditing(w))
                {
                    var actual = UnwrapBorderRadius(fe);
                    // 权限灰显：用户安全级别低于控件要求时禁用
                    ApplySecurityLevel(actual, w);
                    // 回填期间抑制控件事件：Slider/ComboBox 的变更事件是"用户操作 → 写 PLC"的入口，
                    // 不抑制就会把刚轮询读到的值当成用户操作再写回 PLC（自激写 + 抑制窗口被反复重置 → 数值冻结）
                    using (_updateGuard.BeginScope())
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
        Logger.Warn("[Bind] 控件绑定未命中缓存快照（运行时将读不到值）: widget={Widget}, key={Key}, dataSource={Source}, " +
                    "directAddress={Addr}, offset={Offset}, indexTag={IndexTag}, device={Device}。" +
                    "请核对控件的数据来源/直接地址/地址偏移/目标设备与画面轮询虚拟 Tag 是否一致",
            w.GetType().Name, bindingKey, d.DataSource, d.EffectiveDirectAddress,
            d.DirectAddressOffset, d.DirectAddressOffsetTag, d.DirectDeviceId);
    }

    /// <summary>
    /// 把 <see cref="Widget.Bindings"/> 声明的变量写回控件属性（Read/ReadWrite；Write 模式尚未实现）。
    /// </summary>
    /// <remarks>
    /// 用途：让"速度/方向"这类由 PLC 数值直接驱动的动画参数可以绑变量，而不必给每种控件发明专用绑定字段
    /// （如把 数值.Speed 绑到传送带/鼓风机的 Speed：正=正向、负=反向、0=停）。
    /// 取值口径与控件主绑定一致（当前画面的扫描快照），无值/坏值/类型不符时跳过——保持上一次有效值，
    /// 避免通信抖动把动画参数打回默认。
    /// </remarks>
    private void ApplyPropertyBindings(Widget w, IReadOnlyDictionary<string, TagValue> values)
    {
        if (w.Bindings.Count == 0) return;

        foreach (var b in w.Bindings)
        {
            if (b.Mode == BindingMode.Write || string.IsNullOrEmpty(b.Property) || string.IsNullOrEmpty(b.TagName))
                continue;
            if (!values.TryGetValue(b.TagName, out var tv) || tv.Raw is null || tv.Quality != Quality.Good)
                continue;

            var prop = w.GetType().GetProperty(b.Property, BindingFlags.Public | BindingFlags.Instance);
            if (prop is null || !prop.CanWrite) continue;

            try
            {
                var target = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                object value = target == typeof(double) ? RawValue.ToDouble(tv.Raw)
                    : target == typeof(int) ? RawValue.ToInt(tv.Raw)
                    : target == typeof(bool) ? RawValue.ToBool(tv.Raw)
                    : target == typeof(string) ? tv.Raw.ToString() ?? ""
                    : Convert.ChangeType(tv.Raw, target, CultureInfo.InvariantCulture);
                prop.SetValue(w, value);
            }
            catch (Exception ex)
            {
                if (_bindingApplyWarned.Add((w.GetType(), b.Property)))
                    Logger.Warn(ex, "[Bind] 属性绑定失败（已跳过）: widget={Widget}, property={Prop}, tag={Tag}",
                        w.GetType().Name, b.Property, b.TagName);
            }
        }
    }

    private void UpdateWidgetValue(FrameworkElement fe, Widget w,
        IReadOnlyDictionary<string, TagValue> values)
    {        var bindingKey = (w as IHasDataBinding)?.GetBindingKey();
        WarnIfBindingKeyMissing(w, bindingKey, values);

        // 属性绑定：把 Bindings 声明的变量写回控件属性（如把"速度变量"绑到传送带/鼓风机的 Speed）
        ApplyPropertyBindings(w, values);

        switch (w)
        {
            case NumericWidget nw:
                // 数值控件：AllowInput=false 渲染为 Border+TextBlock；AllowInput=true 渲染为 Button(Content=TextBlock)
                double? numVal = null;
                if (!string.IsNullOrEmpty(bindingKey) && values.TryGetValue(bindingKey, out var ntv))
                    numVal = RawValue.ToDouble(ntv.Raw);
                else if (string.IsNullOrEmpty(bindingKey))
                    // 未绑定变量的数值控件没有缓存可读：显示本地确认值（没有则显示控件默认值）。
                    // 否则运行端永远是个空框，与设计态（显示默认值）不一致，输入确认后也看不到结果。
                    numVal = _localNumericValues.TryGetValue(nw.Id, out var localValue)
                        ? localValue
                        : nw.DefaultValue;
                if (numVal is null) break;

                var numText = numVal.Value.ToString($"F{nw.Decimals}");
                var unit = _renderer.ResolveWidgetText(nw.Unit, nw.UnitKey);
                numText = string.IsNullOrEmpty(unit) ? numText : $"{numText} {unit}";
                // AllowInput=false 时渲染成 Border + TextBlock（见 ScreenRenderer.RenderNumeric）：
                // 这个 Border 不是圆角包裹层、不带 Widget Tag，UnwrapBorderRadius 不会穿透它，
                // 所以必须在这里认它的 Child。历史实现只判 TextBlock / Button，
                // 导致**只读数值控件在运行端永远是空白**（真机实测：read_tag 读到 1040，界面却空着）。
                if (fe is TextBlock ntb)
                {
                    ntb.Text = numText;
                }
                else if (fe is Border { Child: TextBlock ntbBorder })
                {
                    ntbBorder.Text = numText;
                }
                else if (fe is System.Windows.Controls.Button nbtn && nbtn.Content is TextBlock ntb2)
                {
                    ntb2.Text = numText;
                }
                break;

            case BarGraphWidget bg when bg.Bars.Count > 0:
                ApplyBarChartValues(fe, bg, values);
                break;

            case BarGraphWidget bg when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var bv):
                ApplyBarValue(fe, bg, RawValue.ToDouble(bv.Raw));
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

            case KnifeSwitchWidget ks when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var kv):
                ApplyKnifeSwitchState(fe, ks, RawValue.ToBool(kv.Raw));
                break;

            case ToggleSwitchWidget ts when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var sv):
                // 视觉状态（轨道色/圆钮侧/文字）与设计态共用同一函数（ScreenRenderer.ApplyToggleState）；
                // 解析器必须一起传，否则 OnText/OffText 用 Key 时值一变就退回显示键名
                ScreenRenderer.ApplyToggleState(fe, ts, RawValue.ToBool(sv.Raw), _renderer.Translate);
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
                // 拖动/键盘调整中不回填：否则滑块会被 PLC 旧值拉回，抢掉操作员正在进行的手势
                if (fe is System.Windows.Controls.Slider sld && !sld.IsMouseCaptureWithin)
                    sld.Value = Math.Clamp(RawValue.ToDouble(sv.Raw), sl.Min, sl.Max);
                break;

            case DropdownSelectWidget ds when !string.IsNullOrEmpty(bindingKey)
                && values.TryGetValue(bindingKey, out var dv):
                // 下拉展开时回填会打断操作员正在做的选择
                if (fe is ComboBox cb && !cb.IsDropDownOpen)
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

            // 实时趋势：多变量控件，没有单一 bindingKey，所以不参与"按 key 取值"的那套守卫；
            // 每帧从趋势缓冲取回窗口内样本推给图表（增量去重与裁剪都在 TrendChart 里）。
            case RealtimeTrendWidget trend:
                UpdateTrendValue(fe, trend);
                break;

            // 历史趋势：同样是多变量控件，但取数是"固定时间窗 + 低频整段重查"（节流与缓存见 UpdateHistoryValue）
            case HistoricalTrendWidget history:
                UpdateHistoryValue(fe, history);
                break;

            // 饼图：每个扇区一个变量，值直接来自本轮缓存快照（不查历史、不发请求）
            case PieChartWidget pie:
                UpdatePieChartValue(fe, pie, values);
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

    /// <summary>
    /// 实时趋势：从趋势缓冲取每个变量窗口内的样本，交给图表增量推点。
    /// </summary>
    /// <remarks>
    /// 缓冲未启动（工程里没有趋势控件时不会启动）也要能安全走完：<c>GetRecent</c> 对未追踪变量返回空，
    /// 图表会显示"等待采样…"，不会抛异常。
    /// </remarks>
    private void UpdateTrendValue(FrameworkElement fe, RealtimeTrendWidget trend)
    {
        var chart = ScreenRenderer.FindTaggedChild<TrendPlot>(fe, TrendChart.ChartTag);
        if (chart == null) return;

        var tags = TrendChart.CleanTags(trend.TagNames);
        if (tags.Count == 0) return;   // 提示由渲染层负责（"未绑定变量：…"）

        var cap = TrendChart.WindowPointCap(trend.TimeWindowSec);
        var samples = new List<IReadOnlyList<TrendSample>>(tags.Count);
        foreach (var tag in tags)
            samples.Add(_trendBuffer.GetRecent(tag, cap));

        // 缓冲的键是解析后的变量全名，用户填的可能是短名：先取一次快照做差集，让提示能指出"名字不对"
        var tracked = _trendBuffer.TrackedTags;
        var untracked = tags.Where(t => !tracked.Contains(t)).ToList();

        TrendChart.Apply(chart, trend, samples, DateTime.Now, untracked);
    }

    /// <summary>
    /// 历史趋势：按控件的固定起止时间从**落盘采样**里取数（SQL 侧降采样），套用到图表。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与实时趋势的关键差别是"不每帧查库"：查询按控件节流（窗口 ≤1 小时的每秒复查一次、更长的每 5 秒），
    /// 且同一控件同时只允许一个查询在途；tick 里只负责把**已缓存的样本**套上去，查询完成后再刷新一次。
    /// </para>
    /// <para>
    /// 查库一律走 <c>Task.Run</c>：Microsoft.Data.Sqlite 的异步 API 实际是同步执行（SQLite 本身没有异步 I/O），
    /// 直接在 UI 线程 await 会把整个界面卡住一次查询的时长。
    /// </para>
    /// </remarks>
    private void UpdateHistoryValue(FrameworkElement fe, HistoricalTrendWidget widget)
    {
        var state = _historyStates.GetValue(widget, _ => new HistoryChartState());
        var tags = TrendChart.CleanTags(widget.TagNames);

        var resolvedKeys = new List<string>(tags.Count);
        var unresolved = new List<string>();
        foreach (var tag in tags)
        {
            var key = ResolveCacheKey(tag);
            if (key == null) unresolved.Add(tag);
            else if (!resolvedKeys.Contains(key)) resolvedKeys.Add(key);
        }

        var maxPoints = HistoryChart.ResolveMaxPointCount(widget);
        if (state.TryBeginRefresh(widget, resolvedKeys, maxPoints, DateTime.Now))
            _ = RefreshHistoryAsync(widget, state, resolvedKeys, maxPoints);

        var samples = new List<IReadOnlyList<TrendSample>>(tags.Count);
        foreach (var tag in tags)
        {
            var key = ResolveCacheKey(tag);
            samples.Add(key != null && state.TryGetSamples(key, out var s) ? s : Array.Empty<TrendSample>());
        }

        string? status = null;
        if (unresolved.Count > 0)
            status = $"变量未被识别：{string.Join("、", unresolved)}（写法需与其它控件一致，通常是「分组.变量名」）";
        else if (state.Error != null)
            status = $"历史查询失败：{state.Error}";
        else if (!state.HasResult)
            status = "正在读取历史…";

        HistoryChart.Apply(fe, widget, samples, status);
    }

    /// <summary>后台查一轮历史样本（按控件同序），完成后更新缓存并触发一次重绘。</summary>
    private async Task RefreshHistoryAsync(HistoricalTrendWidget widget, HistoryChartState state,
        IReadOnlyList<string> keys, int maxPoints)
    {
        var from = widget.From;
        var to = widget.To;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var tasks = keys
                .Select(key => Task.Run(() => _trendBuffer.QueryHistoryDownsampledAsync(key, from, to, maxPoints)))
                .ToArray();
            var results = await Task.WhenAll(tasks).ConfigureAwait(true);

            var snapshot = new Dictionary<string, IReadOnlyList<TrendSample>>(StringComparer.Ordinal);
            for (var i = 0; i < keys.Count; i++)
                snapshot[keys[i]] = results[i];

            state.Complete(snapshot, error: null);
            stopwatch.Stop();
            Logger.Info("[History] 历史查询完成：变量 {Count} 个，区间 {From:yyyy-MM-dd HH:mm:ss} ~ {To:yyyy-MM-dd HH:mm:ss}，点数上限 {Max}，用时 {Ms} ms（点数 {Points}）",
                keys.Count, from, to, maxPoints, stopwatch.ElapsedMilliseconds,
                snapshot.Values.Sum(v => v.Count));
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            state.Complete(samples: null, error: ex.Message);
            Logger.Warn(ex, "[History] 历史查询失败：区间 {From:yyyy-MM-dd HH:mm:ss} ~ {To:yyyy-MM-dd HH:mm:ss}（界面显示上一次成功结果）", from, to);
        }
    }

    /// <summary>
    /// 饼图：把每个扇区绑定的变量当前值交给图表（不绑变量或取值失败时用静态值兜底）。
    /// </summary>
    /// <remarks>
    /// 质量位非 Good 的值按"没有值"处理而不是当 0：CommError 的变量当 0 参与占比会得到一张"看起来正常但完全错"的图。
    /// </remarks>
    private void UpdatePieChartValue(FrameworkElement fe, PieChartWidget widget,
        IReadOnlyDictionary<string, TagValue> values)
    {
        var resolved = new List<double?>(widget.Slices.Count);
        foreach (var slice in widget.Slices)
        {
            if (string.IsNullOrWhiteSpace(slice.TagName))
            {
                resolved.Add(null);   // 纯静态值扇区：由渲染层用 slice.Value
                continue;
            }

            var key = ResolveCacheKey(slice.TagName);
            if (key != null && values.TryGetValue(key, out var value) && value.Quality == Quality.Good)
                resolved.Add(RawValue.ToDouble(value.Raw));
            else
                resolved.Add(null);
        }

        // 值没变就不重绘（图例与占比文字要排版，比画扇形贵）
        var previous = _pieAppliedValues.GetValue(widget, _ => Array.Empty<double?>());
        if (previous.Length == resolved.Count && previous.SequenceEqual(resolved)) return;
        _pieAppliedValues.AddOrUpdate(widget, resolved.ToArray());

        PieChart.Apply(fe, widget, resolved);
    }

    /// <summary>
    /// 用户填写的变量名 → 缓存键（引擎推送的 TagId = 变量全名）。
    /// </summary>
    /// <remarks>
    /// 控件里填裸名（"Speed"）而工程变量全名是"分组.Speed"是最常见的错法：直接拿字面名查缓存永远查不到，
    /// 表现为"曲线一直等待采样 / 扇区一直没值"。这里先在名称或全名上各试一次（结果缓存在
    /// <c>_cacheKeyByTypedName</c>），解析失败返回 null，由调用方给出"变量未被识别"的明确提示。
    /// </remarks>
    private string? ResolveCacheKey(string typedName)
    {
        if (string.IsNullOrWhiteSpace(typedName)) return null;
        var name = typedName.Trim();
        if (_cacheKeyByTypedName.TryGetValue(name, out var cached)) return cached;

        var tags = _project?.AllTags ?? (IEnumerable<Tag>)Array.Empty<Tag>();
        var match = tags.FirstOrDefault(t => string.Equals(t.FullName, name, StringComparison.Ordinal))
                    ?? tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

        var key = string.IsNullOrEmpty(match?.FullName) ? match?.Name : match.FullName;
        _cacheKeyByTypedName[name] = key;
        return key;
    }

    /// <summary>
    /// 采样保留期清理：删除 <see cref="RuntimeSettings.SampleRetentionDays"/> 之前的采样记录（只动采样表）。
    /// </summary>
    /// <remarks>
    /// 由工程加载流程调用一次。采样每 5 秒一批、按追踪变量数增长，长期不清理数据库会无上限膨胀；
    /// 清理失败只记日志（不阻断启动），保留期 ≤0 表示不清理。
    /// </remarks>
    private async Task CleanupSampleRetentionAsync()
    {
        var days = _project?.Runtime.SampleRetentionDays ?? 0;
        if (days <= 0)
        {
            Logger.Info("[History] 采样保留期为 {Days} 天（≤0 表示不清理），跳过保留期清理", days);
            return;
        }

        try
        {
            var cutoff = DateTime.Now.AddDays(-days);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var deleted = await Task.Run(() => _auditRepo.DeleteSamplesBeforeAsync(cutoff)).ConfigureAwait(true);
            stopwatch.Stop();

            Logger.Info("[History] 采样保留期清理完成：删除 {Deleted} 条（{Cutoff:yyyy-MM-dd HH:mm:ss} 之前，保留 {Days} 天，用时 {Ms} ms）",
                deleted, cutoff, days, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "[History] 采样保留期清理失败（不影响运行）");
        }
    }

    /// <summary>
    /// 历史趋势的查询节流与结果缓存（按控件实例）。
    /// </summary>
    /// <remarks>
    /// 节流规则：配置（变量集合/起止时间/点数上限）一变立刻重查；此外当时间窗覆盖到"现在"时，
    /// 新样本仍在产生，需要低频复查（窗口 ≤1 小时每秒一次，更长每 5 秒一次）；
    /// 纯历史区间（结束时间在过去）查一次就够，不会反复扫库。
    /// </remarks>
    private sealed class HistoryChartState
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, IReadOnlyList<TrendSample>> _samples = new(StringComparer.Ordinal);

        private DateTime _lastQueryLocal = DateTime.MinValue;
        private DateTime _lastFrom;
        private DateTime _lastTo;
        private string _lastKeys = "";
        private int _lastMaxPoints;
        private bool _inFlight;

        /// <summary>最近一次查询是否已有结果（用来区分"正在读取"与"确实没数据"）。</summary>
        public bool HasResult { get; private set; }

        /// <summary>最近一次查询的失败原因（成功后清空）。</summary>
        public string? Error { get; private set; }

        public bool TryGetSamples(string key, out IReadOnlyList<TrendSample> samples)
        {
            lock (_gate) return _samples.TryGetValue(key, out samples!);
        }

        /// <summary>判断是否需要发起新一轮查询；返回 true 时同时把"在途"标志置上（防止重复发起）。</summary>
        public bool TryBeginRefresh(HistoricalTrendWidget widget, IReadOnlyList<string> keys, int maxPoints, DateTime now)
        {
            lock (_gate)
            {
                if (_inFlight) return false;

                var signature = string.Join('\u0001', keys);
                var configChanged = widget.From != _lastFrom || widget.To != _lastTo
                                    || maxPoints != _lastMaxPoints || signature != _lastKeys;

                // 时间窗盖住"现在" → 新样本会持续落盘，需要复查；否则这是纯历史区间，查一次即可
                var touchesNow = widget.To >= now.AddSeconds(-1);
                var interval = (widget.To - widget.From) <= TimeSpan.FromHours(1)
                    ? TimeSpan.FromSeconds(1)
                    : TimeSpan.FromSeconds(5);
                var due = touchesNow && now - _lastQueryLocal >= interval;

                if (!configChanged && !due) return false;

                _lastFrom = widget.From;
                _lastTo = widget.To;
                _lastMaxPoints = maxPoints;
                _lastKeys = signature;
                _inFlight = true;
                return true;
            }
        }

        /// <summary>查询结束（成功给样本、失败给原因）：无论成败都推进节流时钟。</summary>
        public void Complete(Dictionary<string, IReadOnlyList<TrendSample>>? samples, string? error)
        {
            lock (_gate)
            {
                _inFlight = false;
                _lastQueryLocal = DateTime.Now;
                Error = error;

                if (samples == null) return;

                _samples.Clear();
                foreach (var (key, value) in samples)
                    _samples[key] = value;
                HasResult = true;
            }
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

    /// <summary>柱状图：按 Min/Max 归一化设置填充条长度（单柱模式：横排改宽、竖排改高）。</summary>
    private static void ApplyBarValue(FrameworkElement fe, BarGraphWidget w, double value)
    {
        var fill = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "BarFill");
        if (fill == null) return;

        var ratio = BarGraphWidget.FillRatio(w, value);
        if (w.Vertical) fill.Height = Math.Max(0, w.Height * ratio);
        else fill.Width = Math.Max(0, w.Width * ratio);
    }

    /// <summary>柱状图（图表模式）：按每柱绑定变量刷新柱高与柱顶数值；自动量程下同步网格线与刻度。</summary>
    private void ApplyBarChartValues(FrameworkElement fe, BarGraphWidget w, IReadOnlyDictionary<string, TagValue> values)
    {
        var vals = new double[w.Bars.Count];
        for (int i = 0; i < w.Bars.Count; i++)
        {
            var tag = w.Bars[i].TagName;
            // 未绑定 / 无值 / 坏值：沿用设计期预览值，避免图表抖动到 0
            vals[i] = !string.IsNullOrEmpty(tag) && values.TryGetValue(tag, out var tv) && tv.Raw is not null
                ? RawValue.ToDouble(tv.Raw)
                : w.Bars[i].Value;
        }

        var g = BarChartGeometry.Compute(w, vals);
        for (int i = 0; i < w.Bars.Count; i++)
        {
            var barH = Math.Max(0, g.PlotH * Math.Clamp((vals[i] - g.Lo) / (g.Hi - g.Lo), 0, 1));

            if (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, $"Bar{i}") is FrameworkElement bar)
            {
                bar.Height = barH;
                Canvas.SetTop(bar, g.Top + g.PlotH - barH);
            }

            if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, $"BarValue{i}") is TextBlock valueText)
            {
                valueText.Text = vals[i].ToString($"F{w.Decimals}");
                Canvas.SetTop(valueText, g.Top + g.PlotH - barH - g.FontSize * 1.45);
            }
        }

        if (!w.AutoScale) return;

        const int GridCount = 4;
        for (int i = 0; i <= GridCount; i++)
        {
            var v = g.Lo + (g.Hi - g.Lo) * i / GridCount;
            var y = g.Y(v);
            if (ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, $"BarGrid{i}") is System.Windows.Shapes.Line line)
            {
                line.Y1 = y;
                line.Y2 = y;
            }
            if (ScreenRenderer.FindTaggedChild<TextBlock>(fe, $"BarTick{i}") is TextBlock tick)
            {
                tick.Text = v.ToString($"F{w.Decimals}");
                Canvas.SetTop(tick, y - g.FontSize * 0.72);
            }
        }
    }

    /// <summary>切换开关：闸刀转到当前位、手柄与两侧文字按状态换色（点击切换见 Write 侧挂接）。</summary>
    private void ApplyKnifeSwitchState(FrameworkElement fe, KnifeSwitchWidget w, bool isOn)
    {
        w.IsOn = isOn;   // 点击切换时读"当前值"用

        var blade = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "KnifePointer");
        if (blade?.RenderTransform is RotateTransform brt)
            brt.Angle = w.LeverAngle(isOn);

        var grip = ScreenRenderer.FindTaggedChild<Border>(fe, "KnifeGrip");
        if (grip != null)
            grip.Background = new SolidColorBrush(ToMediaColor(isOn ? w.OnColor : w.OffColor));

        var onLabel = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "KnifeTextOn");
        if (onLabel != null)
        {
            onLabel.Text = w.OnText;
            onLabel.Foreground = isOn ? new SolidColorBrush(ToMediaColor(w.OnColor)) : DimDialLabelBrush;
            onLabel.FontWeight = isOn ? FontWeights.Bold : FontWeights.Normal;
        }

        var offLabel = ScreenRenderer.FindTaggedChild<TextBlock>(fe, "KnifeTextOff");
        if (offLabel != null)
        {
            offLabel.Text = w.OffText;
            offLabel.Foreground = isOn ? DimDialLabelBrush : new SolidColorBrush(ToMediaColor(w.OffColor));
            offLabel.FontWeight = isOn ? FontWeights.Normal : FontWeights.Bold;
        }
    }

    private static readonly Brush DimDialLabelBrush = new SolidColorBrush(Color.FromArgb(255, 158, 158, 158));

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
    /// 鼓风机扇叶旋转（累加 BlowerBlades 角度）、传送带滚筒与皮带虚线、切换开关闸刀转动。
    /// </summary>
    private void UpdateAnimations(double dt)
    {
        foreach (var root in VisibleRenderRoots())
        {
            foreach (var (actual, w) in EnumerateWidgets(root))
            {
                switch (w)
                {
                    case BlowerWidget blower when ShouldRun(blower.Running, blower.Speed * blower.SpeedScale):
                        AnimateBlower(actual, blower, dt);
                        break;
                    case ConveyorWidget conveyor when ShouldRun(conveyor.Running, conveyor.Speed * conveyor.SpeedScale):
                        AnimateConveyor(actual, conveyor, dt);
                        break;
                }
            }
        }
    }

    private void AnimateBlower(FrameworkElement fe, BlowerWidget w, double dt)
    {
        var blades = ScreenRenderer.FindTaggedChild<Canvas>(fe, "BlowerBlades");
        if (blades == null) return;

        var existing = blades.RenderTransform as RotateTransform;
        var angle = existing?.Angle ?? 0;
        // 带符号转速：正=正转、负=反转、0=静止；速度系数把变量量纲（如 rpm）换算成度/秒
        angle = (angle + w.Speed * w.SpeedScale * dt) % 360;

        // 围绕扇叶面板中心旋转：轴心只在这里给（渲染侧也不再设 RenderTransformOrigin，避免双重定心甩偏）
        blades.RenderTransform = new RotateTransform(angle, blades.Width / 2, blades.Height / 2);
    }

    /// <summary>传送带：端部滚筒按线速度转动 + 皮带虚线沿带面流动（方向由 Direction 决定）。</summary>
    /// <summary>
    /// 是否该动：布尔运行位为真，或速度（已含系数）非 0。
    /// 速度绑变量（Bindings 把数值变量写进 Speed）时也能转起来，不必再绑布尔位。
    /// </summary>
    private static bool ShouldRun(bool running, double speed) => running || speed != 0;

    private void AnimateConveyor(FrameworkElement fe, ConveyorWidget w, double dt)
    {
        // 带符号速度：正=正向、负=反向、0=静止；Direction 是设计期基准方向（反向时整体取反）
        var speed = w.Speed * w.SpeedScale * (w.Direction == ConveyorDirection.Reverse ? -1 : 1);
        if (speed == 0) return;

        // 滚筒转动：角速度 = 线速度 / 半径（半径取渲染出的滚筒尺寸，与实际几何一致）
        var pulley = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, "ConveyorPulleyL");
        var radius = pulley != null ? pulley.Width / 2 : 0;
        if (radius > 1)
        {
            var deg = speed * dt * 180 / (Math.PI * radius);
            RotatePulley(fe, "ConveyorPulleyL", deg);
            RotatePulley(fe, "ConveyorPulleyR", deg);
        }

        // 带筋虚线：StrokeDashOffset 以线宽为单位；偏移减小 = 图案向终点方向前进
        var dash = ScreenRenderer.FindTaggedChild<System.Windows.Shapes.Shape>(fe, "ConveyorBeltDash");
        if (dash == null || dash.StrokeThickness <= 0) return;

        var units = speed * dt / dash.StrokeThickness;
        var span = dash.StrokeDashArray.Count > 0 ? dash.StrokeDashArray.Sum() : 3;
        if (span > 0) dash.StrokeDashOffset = (dash.StrokeDashOffset - units) % span;
    }

    private static void RotatePulley(FrameworkElement fe, string tag, double deg)
    {
        var pulley = ScreenRenderer.FindTaggedChild<FrameworkElement>(fe, tag);
        if (pulley?.RenderTransform is RotateTransform rt)
            rt.Angle = (rt.Angle + deg) % 360;
    }

    // 波形缓冲：bindingKey → 采样点队列（供 WaveWidget 滚动刷新）
    private readonly Dictionary<string, Queue<double>> _waveBuffers = new();

    // 绑定 Key 未命中缓存的一次性告警去重（控件类型+Key），防止 200ms 刷新热路径刷屏
    private readonly HashSet<(Type WidgetType, string Key)> _bindingMissWarned = new();

    // 属性绑定转换/设值失败的一次性告警去重（控件类型+属性名）
    private readonly HashSet<(Type WidgetType, string Property)> _bindingApplyWarned = new();

    // 温度计子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找液柱/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, ThermoRefs> _thermoRefs = new();

    // 仪表盘子元素引用缓存：键为渲染出的 FrameworkElement（ConditionalWeakTable 弱引用，画面重渲染生成新 fe 后自动失效），
    // 避免每次数值刷新都遍历可视化树查找指针/文本（高频 Tag 下减负，对应 P1-5）。
    private static readonly ConditionalWeakTable<FrameworkElement, GaugeRefs> _gaugeRefs = new();
}
