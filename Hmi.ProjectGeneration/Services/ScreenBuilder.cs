using Hmi.Controls;
using Hmi.Core;
using Hmi.ProjectGeneration;

namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// 按 EBpro 原版参考图（1024×600）重建画面：公共骨架（顶部状态条 + 左侧竖排导航 + 底部故障复位）
/// 由模板方法统一绘制，各页只填内容，保证各屏视觉完全一致。
/// <para>
/// 顶部状态条**不再逐页绘制**：它是一张独立的顶层公共画面（<see cref="CommonStatusBarId"/>，编号 90），
/// 16 张内容页通过 <see cref="Screen.TopScreenId"/> 共用；左侧竖排导航同理走中层（编号 91–93）。
/// </para>
/// <para>
/// 所有绑定都经 <see cref="Resolve"/>：变量表里没有的变量不会建控件（等效于删除绑定），
/// 需要保留版式的位置改用 <see cref="Placeholder"/> 显示「—」或禁用按钮。
/// </para>
/// </summary>
public sealed class ScreenBuilder
{
    // ─── 画面 ID ───
    public const string HomeId = "scr-home";
    public const string HelpId = "scr-help";
    public const string AutoId = "scr-auto";
    public const string IoIn1Id = "scr-io-in1";
    public const string IoIn2Id = "scr-io-in2";
    public const string IoOut1Id = "scr-io-out1";
    public const string IoOut2Id = "scr-io-out2";
    public const string ManualAxisId = "scr-manual-axis";
    public const string ManualLiftId = "scr-manual-lift";
    public const string ManualCylinderId = "scr-manual-cyl";
    public const string ParamAxisId = "scr-param-axis";
    public const string ParamPositionId = "scr-param-pos";
    public const string ParamTimeId = "scr-param-time";
    public const string ParamSystemId = "scr-param-sys";
    public const string ParamTuneId = "scr-param-tune";
    public const string RecipeId = "scr-recipe";
    public const string AlarmId = "scr-alarm";

    // ─── 导航条（中层）ID ───
    public const string NavManualId = "scr-nav-manual";
    public const string NavParamId = "scr-nav-param";
    public const string NavIoId = "scr-nav-io";

    // ─── 公共状态条（顶层）ID ───
    public const string CommonStatusBarId = "scr-status-bar";

    // ─── 版式 ───
    private const double W = 1024;
    private const double H = 600;
    private const double StatusBarH = 40;
    private const double NavW = 78;
    private const double RailContentX = NavW + 8;
    private const double RailContentW = W - RailContentX - 10;
    private const double FullContentX = 10;
    private const double FullContentW = W - 20;
    private const double TitleBarY = 44;
    private const double TitleBarH = 34;
    private const double BodyY = 84;
    private const double FooterY = H - 44;

    private const string UiFont = "思源黑体";

    // ─── 配色（对齐参考图：浅青底 + 青绿块 + 黄表头）───
    private static readonly ColorArgb Bg = new(255, 234, 243, 243);
    private static readonly ColorArgb Panel = new(255, 255, 255, 255);
    private static readonly ColorArgb TitleBar = new(255, 23, 162, 184);
    private static readonly ColorArgb AxisHead = new(255, 46, 158, 143);
    private static readonly ColorArgb TableHead = new(255, 255, 192, 0);
    private static readonly ColorArgb Grid = new(255, 183, 205, 203);
    private static readonly ColorArgb Text = new(255, 31, 45, 43);
    private static readonly ColorArgb Muted = new(255, 94, 124, 120);
    private static readonly ColorArgb Number = new(255, 30, 60, 120);
    private static readonly ColorArgb Btn = new(255, 91, 192, 222);
    private static readonly ColorArgb BtnPress = new(255, 42, 127, 153);
    private static readonly ColorArgb Green = new(255, 82, 196, 26);
    private static readonly ColorArgb Red = new(255, 231, 76, 60);
    private static readonly ColorArgb Yellow = new(255, 255, 192, 0);
    private static readonly ColorArgb DisabledBg = new(255, 201, 214, 213);
    private static readonly ColorArgb DisabledText = new(255, 154, 165, 164);
    private static readonly ColorArgb Orange = new(255, 230, 126, 34);

    private readonly Dictionary<string, string> _tagByName;
    private readonly List<string> _missingTags = new();
    private readonly ImportOptions _options;
    private readonly IReadOnlyList<AxisOptions> _axes;

    public ScreenBuilder(IEnumerable<ImportedTag> tags, ImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _axes = options.EffectiveAxes;
        _tagByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
            _tagByName.TryAdd(tag.Name, $"{tag.Group}.{tag.Name}");
    }

    public IReadOnlyList<string> MissingTags => _missingTags;

    public List<Screen> Build()
    {
        var screens = new List<Screen>
        {
            BuildHome(),
            BuildHelp(),
            BuildAuto(),
            BuildIoPage(IoIn1Id, "输入信号监控", "X", 0, 4, 0),
            BuildIoPage(IoIn2Id, "输入信号监控", "X", 32, 5, 0),
            BuildIoPage(IoOut1Id, "输出信号监控", "Y", 0, 6, 1),
            BuildIoPage(IoOut2Id, "输出信号监控", "Y", 32, 7, 1),
            BuildManualAxis(),
            BuildManualLift(),
            BuildManualCylinder(),
            BuildParamAxis(),
            BuildParamPosition(),
            BuildParamTime(),
            BuildParamSystem(),
            BuildParamTune(),
            BuildRecipe(),
            BuildAlarm()
        };

        // 导航条作为中层：位于主画面背景色之上、主画面控件之下（与 EBPro 的 Middle underlay 对齐）
        screens.AddRange(new[] { BuildManualRail(), BuildParamRail(), BuildIoRail() });

        // 顶部状态条作为顶层公共画面：16 张内容页共用一份，页面里不再各画一条。
        // 只按编号 2..17 接线——1 号首页自带抬头，91–93 只作为中层被引用、不作为主画面显示。
        var statusBar = BuildCommonStatusBar();
        screens.Add(statusBar);
        foreach (var screen in screens)
        {
            if (screen.ScreenNumber is >= 2 and <= 17)
                screen.TopScreenId = CommonStatusBarId;
        }

        return screens;
    }

    // ═══════════════════════════ 首页 ═══════════════════════════

    private Screen BuildHome()
    {
        var s = NewScreen(HomeId, "首页", 1);
        AddRect(s, 0, 0, W, H, Bg, 0);

        AddLabel(s, "云智汇(武汉)科技服务有限公司", 300, 20, 460, 40, 26, TitleBar,
            WidgetFontWeight.Bold, WidgetTextAlignment.Center);
        AddRect(s, 184, 66, 656, 2, TitleBar, 0);

        // 左列：时间 / 日期 / 登录状态 / 语言
        AddClock(s, 24, 96, 240, 62, 44, TitleBar, showDate: false);
        AddClock(s, 24, 164, 240, 34, 20, TitleBar, showDate: true);
        AddLabel(s, "登录状态：", 24, 216, 80, 24, 13, TitleBar);
        var currentUser = new UserLoginWidget
        {
            DisplayMode = UserLoginDisplayMode.CurrentUser,
            BackgroundColor = null,
            BorderBrush = null,
            BorderThickness = 0
        };
        Add(s, currentUser, "登录状态值", 104, 216, 160, 26);

        var lang = new ButtonWidget
        {
            Text = "中文",
            BackColor = Orange,
            PressColor = BtnPress,
            HoverColor = Orange,
            DisabledColor = DisabledBg,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 2,
            WriteMode = ButtonWriteMode.Momentary
        };
        Add(s, lang, "语言切换", 24, 252, 80, 34);

        // 7 个磁贴
        AddTile(s, "自动画面", "可监视设备运行", AutoId, 276, 120, 286, 176, AxisHead);
        AddTile(s, "报警查询", "", AlarmId, 572, 120, 150, 84, Orange);
        AddTile(s, "IO 查询", "", IoIn1Id, 572, 212, 150, 84, AxisHead);
        AddTile(s, "操作说明", "", HelpId, 732, 120, 150, 176, AxisHead);
        AddTile(s, "手动控制", "", ManualAxisId, 276, 306, 180, 140, new ColorArgb(255, 155, 89, 182));
        AddTile(s, "用户登录", "", ParamSystemId, 466, 306, 180, 140, Yellow);
        AddTile(s, "参数设置", "", ParamAxisId, 656, 306, 226, 140, new ColorArgb(255, 41, 128, 185));

        AddLabel(s, "欢迎使用！！", 760, 470, 240, 34, 22, TitleBar, WidgetFontWeight.Bold,
            WidgetTextAlignment.Right);
        return s;
    }

    private Screen BuildHelp()
    {
        var s = NewScreen(HelpId, "操作说明", 2);
        AddTitleBar(s, "操作说明", FullContentX, FullContentW);
        AddFaultReset(s);

        var lines = new[]
        {
            "1. 开机顺序：确认急停复位 → 设备初始化 → 切换「自动模式」→ 按「自动启动」。",
            "2. 手动调试：切到「手动模式」后进入手动控制页；单轴点动前先确认该轴已使能、无报警、已回原点。",
            "3. 定位动作：先在「位置参数设定」下拉框选点位号，输入/确认定位点位置，再按「定位触发」。",
            "4. 参数修改：轴参数（速度/软限位）、位置参数、调机专用参数写入后立即生效，请确认设备处于停止状态。",
            "5. 报警处理：报警查询页可查历史与当前报警；处理完机构后按「故障复位」，确认无报警再继续。",
            "6. 安全：急停、前/后安全门、光栅任一触发都会立即停止自动流程；请勿屏蔽长期旁路。"
        };

        var y = BodyY + 8;
        for (var i = 0; i < lines.Length; i++)
        {
            AddLabel(s, lines[i], FullContentX + 10, y, FullContentW - 20, 34, 14, Text);
            y += 44;
        }

        AddLabel(s, "本页为 HMI 端操作提示，具体工艺参数以《设备操作手册》与现场调试结果为准。",
            FullContentX + 10, y + 10, FullContentW - 20, 26, 12, Muted);
        return s;
    }

    private void AddTile(Screen s, string title, string subtitle, string targetScreenId,
        double x, double y, double w, double h, ColorArgb color)
    {
        var jump = new ScreenJumpWidget
        {
            Label = title,
            TargetScreenId = targetScreenId,
            FontSize = 22,
            FontColor = ColorArgb.White,
            BackgroundColor = color,
            BorderBrush = color,
            BorderThickness = 1,
            BorderRadius = 4,
            HighlightWhenActive = false
        };
        Add(s, jump, $"磁贴-{title}", x, y, w, h);

        if (!string.IsNullOrWhiteSpace(subtitle))
            AddLabel(s, subtitle, x + 10, y + h - 34, w - 20, 24, 12,
                new ColorArgb(230, 255, 255, 255), WidgetFontWeight.Normal, WidgetTextAlignment.Center);
    }

    // ═══════════════════════════ 自动操作 ═══════════════════════════

    private Screen BuildAuto()
    {
        var s = NewScreen(AutoId, "自动操作", 3);
        AddTitleBar(s, "自动操作界面", FullContentX, FullContentW);

        // 标题条右侧：直通模式 / 蜂鸣器 / 照明
        AddLabel(s, "直通模式", 620, TitleBarY, 66, TitleBarH, 13, ColorArgb.White,
            WidgetFontWeight.Normal, WidgetTextAlignment.Right);
        if (!Switch(s, "ThroughMode_HMI", 690, TitleBarY + 5, 68, 24, "ON", "NO"))
            Placeholder(s, 690, TitleBarY + 5, 68, 24, "NO");

        AddLabel(s, "照明", 790, TitleBarY, 40, TitleBarH, 13, ColorArgb.White,
            WidgetFontWeight.Normal, WidgetTextAlignment.Right);
        if (!Switch(s, "lightUp", 834, TitleBarY + 5, 68, 24, "ON", "NO"))
            Placeholder(s, 834, TitleBarY + 5, 68, 24, "NO");

        AddLabel(s, "蜂鸣", 908, TitleBarY, 40, TitleBarH, 13, ColorArgb.White);
        if (!Lamp(s, "Faulting", 948, TitleBarY + 11, 16, 16, Red))
            Placeholder(s, 948, TitleBarY + 11, 16, 16, "");

        // 左列：模式 + 三个大按钮
        var leftX = FullContentX + 4;
        AddGroupBox(s, leftX, BodyY, 196, 112, "运行模式", AxisHead);

        ModeButton(s, "手动模式", ManualModeTag(), false, leftX + 10, BodyY + 34, 86, 32);
        ModeButton(s, "自动模式", ManualModeTag(), true, leftX + 100, BodyY + 34, 86, 32);

        AddLabel(s, "当前模式", leftX + 10, BodyY + 74, 80, 22, 12, Muted);
        if (!NumLamp(s, ManualModeTag(), leftX + 92, BodyY + 76, 44, 18, Green, 1, 1))
            Placeholder(s, leftX + 92, BodyY + 76, 44, 18, "");
        AddNumeric(s, ManualModeTag(), leftX + 140, BodyY + 74, 44, 22, 13, Number, 0, "");
        AddLabel(s, "0=手动 1=自动", leftX + 10, BodyY + 98, 180, 20, 11, Muted);

        BigButton(s, "StartButton_HMI", "自动启动", leftX + 10, BodyY + 128, 176, 62, Green);
        BigButton(s, "PauseButton_HMI", "设备暂停", leftX + 10, BodyY + 200, 176, 62, Yellow);
        BigButton(s, "ResetButton_HMI", "故障复位", leftX + 10, BodyY + 272, 176, 62, Orange);
        BigButton(s, "StopButton_HMI", "停止", leftX + 10, BodyY + 344, 176, 62, Red);

        // 中部：机器人速度 + 实时报警列表
        var midX = leftX + 206;
        AddGroupBox(s, midX, BodyY, 442, 92, "机器人运行速度", AxisHead);
        AddLabel(s, "速度比例", midX + 12, BodyY + 36, 90, 22, 12, Muted);
        Slider(s, "Speed_A_Ratio[0]", midX + 104, BodyY + 36, 280, 30);
        AddNumeric(s, "Speed_A_Ratio[0]", midX + 390, BodyY + 36, 42, 24, 13, Number, 0, "%");

        AddGroupBox(s, midX, BodyY + 100, 442, 306, "实时报警", AxisHead);
        var display = new AlarmDisplayWidget
        {
            BackgroundColor = Panel,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 0,
            FontFamily = UiFont,
            FontSize = 12,
            RowHeight = 26,
            ShowHeader = true,
            ShowAcked = true,
            ShowAckButtons = true,
            ShowBulkAckButtons = false,
            BlinkUnacked = true,
            MaxRows = 10,
            AutoScrollToNewest = true,
            TargetScreenId = AlarmId
        };
        Add(s, display, "实时报警列表", midX + 8, BodyY + 128, 426, 270);

        // 右栏：产品 / 螺丝 / 数据监控
        var rightX = midX + 452;
        AddGroupBox(s, rightX, BodyY, 322, 176, "生产信息", AxisHead);
        AddLabel(s, "当前产品名", rightX + 10, BodyY + 34, 84, 22, 12, Muted);
        StringValue(s, "当前配方名", rightX + 96, BodyY + 34, 214, 24);
        AddLabel(s, "当前螺丝数", rightX + 10, BodyY + 64, 84, 22, 12, Muted);
        AddNumeric(s, "螺丝数量[5]", rightX + 96, BodyY + 64, 100, 24, 14, Number, 0, "");
        AddLabel(s, "扭力", rightX + 10, BodyY + 94, 84, 22, 12, Muted);
        AddNumeric(s, "电批读值[0]", rightX + 96, BodyY + 94, 100, 24, 14, Number, 2, "");
        AddLabel(s, "转速", rightX + 10, BodyY + 124, 84, 22, 12, Muted);
        AddNumeric(s, "电批读值[1]", rightX + 96, BodyY + 124, 100, 24, 14, Number, 2, "");

        AddGroupBox(s, rightX, BodyY + 184, 322, 222, "数据监控", AxisHead);
        AddLabel(s, "上轮 CT", rightX + 10, BodyY + 218, 84, 22, 12, Muted);
        Placeholder(s, rightX + 96, BodyY + 218, 100, 24, "—");
        AddLabel(s, "当前 CT", rightX + 10, BodyY + 248, 84, 22, 12, Muted);
        Placeholder(s, rightX + 96, BodyY + 248, 100, 24, "—");
        AddLabel(s, "产量", rightX + 10, BodyY + 278, 84, 22, 12, Muted);
        AddNumeric(s, "总颗数", rightX + 96, BodyY + 278, 100, 24, 16, Number, 0, "pcs");
        Button(s, "ResetButton_HMI", "清零", rightX + 206, BodyY + 278, 100, 28, Btn,
            ButtonWriteMode.Momentary);

        AddLabel(s, "A/B/C/D 面颗数", rightX + 10, BodyY + 312, 140, 22, 12, Muted);
        AddNumeric(s, "A颗数", rightX + 10, BodyY + 336, 68, 24, 13, Number, 0, "");
        AddNumeric(s, "B颗数", rightX + 84, BodyY + 336, 68, 24, 13, Number, 0, "");
        AddNumeric(s, "C颗数", rightX + 158, BodyY + 336, 68, 24, 13, Number, 0, "");
        AddNumeric(s, "D颗数", rightX + 232, BodyY + 336, 68, 24, 13, Number, 0, "");

        AddJumpButton(s, "模式 / 配方", RecipeId, rightX + 206, BodyY + 218, 100, 56);
        return s;
    }

    private static string ManualModeTag() => "Manu_Auto_HMI";

    private void ModeButton(Screen s, string text, string tag, bool activeValue,
        double x, double y, double w, double h)
    {
        var button = new ButtonWidget
        {
            TagName = Resolve(tag) ?? "",
            DirectDataType = DataType.Int16,
            Text = text,
            BackColor = Btn,
            PressColor = BtnPress,
            HoverColor = BtnPress,
            DisabledColor = DisabledBg,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 2,
            WriteMode = activeValue ? ButtonWriteMode.SetTrue : ButtonWriteMode.SetFalse,
            IsEnabled = _tagByName.ContainsKey(tag)
        };
        if (!_tagByName.ContainsKey(tag))
        {
            _missingTags.Add(tag);
            button.TagName = "";
            button.IsEnabled = false;
        }

        Add(s, button, $"模式-{text}", x, y, w, h);
    }

    // ═══════════════════════════ IO 监控 ═══════════════════════════

    private Screen BuildIoPage(string id, string title, string prefix, int startIndex, int number, int family)
    {
        var count = id is IoIn1Id or IoOut1Id ? 32 : 24;
        var range = $"{prefix}{Oct(startIndex)}-{prefix}{Oct(startIndex + count - 1)}";
        var s = NewScreen(id, $"{title} {range}", number);
        AddTitleBar(s, $"{title}　{range}", RailContentX, RailContentW);
        AddFaultReset(s);
        var perColumn = 16;
        var colX = new[] { RailContentX + 2, RailContentX + 466 };
        var colW = 452.0;
        var headerH = 26.0;
        var rowH = 29.0;

        for (var column = 0; column < 2; column++)
        {
            var x = colX[column];
            var top = BodyY;

            AddRect(s, x, top, colW, headerH, TableHead, 0, Grid);
            AddLabel(s, "地址", x, top, 76, headerH, 13, Text, WidgetFontWeight.Bold,
                WidgetTextAlignment.Center);
            AddLabel(s, "注释", x + 80, top, colW - 84, headerH, 13, Text, WidgetFontWeight.Bold);

            for (var row = 0; row < perColumn; row++)
            {
                var index = startIndex + column * perColumn + row;
                if (index >= startIndex + count)
                {
                    var emptyY = top + headerH + row * rowH;
                    AddRect(s, x, emptyY, colW, rowH, Panel, 0, Grid);
                    continue;
                }

                var address = prefix + Oct(index);
                var y = top + headerH + row * rowH;

                AddRect(s, x, y, colW, rowH, Panel, 0, Grid);
                if (!Lamp(s, address, x + 5, y + 6, 16, 16, Green))
                    AddRect(s, x + 5, y + 6, 16, 16, DisabledBg, 2, Grid);
                AddLabel(s, address, x + 26, y, 52, rowH, 13, Number, WidgetFontWeight.SemiBold,
                    WidgetTextAlignment.Center);
                var comment = CommentOf(address);
                AddLabel(s, comment, x + 82, y, colW - 86, rowH, 12,
                    string.IsNullOrEmpty(comment) ? DisabledText : Text);
            }
        }

        s.MiddleScreenId = NavIoId;
        _ = family;
        return s;
    }

    private string CommentOf(string address)
        => _options.IoComments.TryGetValue(address, out var comment) ? comment : "";

    private static string Oct(int value) => Convert.ToString(value, 8);

    // ═══════════════════════════ 手动 · 轨道轴 ═══════════════════════════

    private Screen BuildManualAxis()
    {
        var s = NewScreen(ManualAxisId, "轨道轴", 8);
        AddTitleBar(s, "产品取放模组操作界面 · 轨道轴", RailContentX, RailContentW);
        AddFaultReset(s);

        var axes = _axes.Take(3).ToList();
        var cardW = (RailContentW - 16) / Math.Max(1, axes.Count);

        for (var index = 0; index < axes.Count; index++)
        {
            var axis = axes[index];
            AddAxisCard(s, RailContentX + index * (cardW + 8), BodyY, cardW,
                FooterY - BodyY - 8, axis, "夹紧", "松开");
        }

        s.MiddleScreenId = NavManualId;
        return s;
    }

    private Screen BuildManualLift()
    {
        var s = NewScreen(ManualLiftId, "顶升轴", 9);
        AddTitleBar(s, "产品取放模组操作界面 · 顶升轴", RailContentX, RailContentW);
        AddFaultReset(s);

        var axis = _axes.Count > 3 ? _axes[3] : _axes[^1];
        AddAxisCard(s, RailContentX, BodyY, 300, FooterY - BodyY - 8, axis, "上升", "下降");

        AddGroupBox(s, RailContentX + 312, BodyY, RailContentW - 312, 150, "轴状态摘要", AxisHead);
        AddLabel(s, "回原点完成", RailContentX + 324, BodyY + 40, 120, 22, 12, Muted);
        if (!Lamp(s, $"axHomeDone[{axis.Index}]", RailContentX + 448, BodyY + 42, 18, 18, Green))
            Placeholder(s, RailContentX + 448, BodyY + 42, 18, 18, "");

        AddLabel(s, "回原中", RailContentX + 324, BodyY + 72, 120, 22, 12, Muted);
        if (!Lamp(s, $"axHoming[{axis.Index}]", RailContentX + 448, BodyY + 74, 18, 18, Yellow))
            Placeholder(s, RailContentX + 448, BodyY + 74, 18, 18, "");

        AddLabel(s, "使能中", RailContentX + 324, BodyY + 104, 120, 22, 12, Muted);
        if (!Lamp(s, $"PowerStatus[{axis.Index}]", RailContentX + 448, BodyY + 106, 18, 18, Green))
            Placeholder(s, RailContentX + 448, BodyY + 106, 18, 18, "");

        AddLabel(s, "当前步序", RailContentX + 520, BodyY + 40, 100, 22, 12, Muted);
        AddNumeric(s, $"AutoStep[{axis.Index}]", RailContentX + 620, BodyY + 38, 90, 24, 14, Number, 0, "");

        AddGroupBox(s, RailContentX + 312, BodyY + 158, RailContentW - 312, FooterY - BodyY - 166,
            "位置参数（R 区点位表）", AxisHead);
        AddPositionTable(s, RailContentX + 320, BodyY + 196, RailContentW - 328, axis);

        s.MiddleScreenId = NavManualId;
        return s;
    }

    private void AddAxisCard(Screen s, double x, double y, double w, double h, AxisOptions axis,
        string jogForwardText, string jogBackwardText)
    {
        var i = axis.Index;
        AddGroupBox(s, x, y, w, h, axis.Name, AxisHead);

        var cx = x + 8;
        var cw = w - 16;
        var rowY = y + 32;
        const double rowStep = 24;

        // 状态四行：使能 / 报警 / 报警代码 / 回零
        AddStateRow(s, cx, rowY, cw, "使能状态", $"PowerStatus[{i}]", Green);
        AddLabel(s, "报警状态", cx, rowY + rowStep, 62, 20, 11, Muted);
        if (!NumLamp(s, $"adiErrorID_AxisFB[{i}]", cx + 64, rowY + rowStep + 3, 34, 16, Red, 1, 999999))
            Placeholder(s, cx + 64, rowY + rowStep + 3, 34, 16, "");

        AddLabel(s, "报警代码", cx, rowY + rowStep * 2, 62, 20, 11, Muted);
        AddNumeric(s, $"adiErrorID_AxisFB[{i}]", cx + 64, rowY + rowStep * 2 + 1, cw - 64, 20, 12,
            Number, 0, "");

        AddStateRow(s, cx, rowY + rowStep * 3, cw, "回零状态", $"axHomeDone[{i}]", Green);
        Button(s, $"axManuHomeExecute[{i}]", "回原点", cx + cw - 78, rowY + rowStep * 3 - 1, 78, 22,
            Btn, ButtonWriteMode.Momentary);

        var valueY = rowY + rowStep * 4 + 4;
        AddValueRow(s, cx, valueY, cw, "当前位置", $"afactPosition[{i}]", "mm", 2, false, Red);
        AddValueRow(s, cx, valueY + rowStep, cw, "当前速度", $"afactVelocity[{i}]", "mm/s", 2, false, Red);
        AddValueRow(s, cx, valueY + rowStep * 2, cw, "手动速度", $"afJogVelocity[{i}]", "mm/s", 2, true,
            Number);

        var btnY = valueY + rowStep * 3 + 6;
        var half = (cw - 6) / 2;
        Button(s, $"axJogForward[{i}]", jogForwardText, cx, btnY, half, 28, Btn,
            ButtonWriteMode.Momentary);
        Button(s, $"axJogBackward[{i}]", jogBackwardText, cx + half + 6, btnY, half, 28, Btn,
            ButtonWriteMode.Momentary);
        Button(s, $"axJogForward[{i}]", "连续运动", cx, btnY + 32, half, 28, Btn,
            ButtonWriteMode.Toggle);
        Button(s, $"axSavePosition[{i}]", "位置保存", cx + half + 6, btnY + 32, half, 28, Btn,
            ButtonWriteMode.Momentary);

        var posY = btnY + 68;
        AddLabel(s, "位置参数设定", cx, posY, cw, 18, 12, TitleBar, WidgetFontWeight.SemiBold);
        AddDropdown(s, $"aiPosNumber[{i}]", cx, posY + 20, cw, 24, axis.PositionNames);

        AddPositionTable(s, cx, posY + 48, cw, axis, rowHeight: 20);
    }

    /// <summary>点位表：<c>A{轴}_SetPos[点位号]</c>，名称来自配置。</summary>
    private void AddPositionTable(Screen s, double x, double y, double w, AxisOptions axis,
        double rowHeight = 24)
    {
        var rows = Math.Min(axis.PositionNames.Count, 5);
        if (rows <= 0) rows = 3;

        for (var point = 0; point < rows; point++)
        {
            var name = point < axis.PositionNames.Count ? axis.PositionNames[point] : $"点位{point}";
            var rowY = y + point * rowHeight;
            AddLabel(s, name, x, rowY, w * 0.5, rowHeight, 11, Muted);
            AddNumeric(s, $"A{axis.Index}_SetPos[{point}]", x + w * 0.5, rowY - 1, w * 0.5, rowHeight, 12,
                Number, 2, "mm", allowInput: true);
        }

        Button(s, $"axManualGoPos[{axis.Index}]", "定位触发", x, y + rows * rowHeight + 4, w, 26, Green,
            ButtonWriteMode.Momentary);
    }

    // ═══════════════════════════ 手动 · 气缸 ═══════════════════════════

    private Screen BuildManualCylinder()
    {
        var s = NewScreen(ManualCylinderId, "气缸操作", 10);
        AddTitleBar(s, "轨道输送模组操作界面 · 气缸操作", RailContentX, RailContentW);
        AddFaultReset(s);

        var cardW = (RailContentW - 24) / 4;
        var cardH = 150.0;
        var firstY = BodyY;

        AddCylinderCard(s, RailContentX, firstY, cardW, cardH, "一段阻挡气缸", "X24", "一段阻挡上位",
            "X25", "一段阻挡下位", "下降", "上升");
        AddCylinderCard(s, RailContentX + cardW + 8, firstY, cardW, cardH, "二段1#侧推气缸", "X31",
            "二段侧推1#原位", "X32", "二段侧推1#工位", "缩回", "伸出");
        AddCylinderCard(s, RailContentX + (cardW + 8) * 2, firstY, cardW, cardH, "三段阻挡气缸", "X42",
            "三段阻挡下位", "X41", "三段阻挡上位", "下降", "上升");
        AddCylinderCard(s, RailContentX + (cardW + 8) * 3, firstY, cardW, cardH, "二段2#侧推气缸", "X33",
            "二段侧推2#原位", "X34", "二段侧推2#工位", "缩回", "伸出");

        var secondY = firstY + cardH + 12;
        AddCylinderCard(s, RailContentX, secondY, cardW, cardH, "电批升降", "X50", "电批升降气缸上位",
            "X51", "电批升降气缸下位", "上升", "下降");
        AddCylinderCard(s, RailContentX + cardW + 8, secondY, cardW, cardH, "取螺丝真空", "X52",
            "取螺丝真空感应", "X53", "螺丝供料器报警", "真空", "真空破");

        AddGroupBox(s, RailContentX + (cardW + 8) * 2, secondY, cardW * 2 + 8, cardH, "模组动作", AxisHead);
        var bx = RailContentX + (cardW + 8) * 2 + 10;
        var by = secondY + 34;
        var bw = (cardW * 2 - 28) / 3;
        PlaceholderButton(s, "对接轨道", bx, by, bw, 30);
        PlaceholderButton(s, "一段轨道", bx + bw + 6, by, bw, 30);
        PlaceholderButton(s, "三段轨道", bx + (bw + 6) * 2, by, bw, 30);
        PlaceholderButton(s, "皮带轨道", bx, by + 36, bw, 30);
        PlaceholderButton(s, "正转", bx + bw + 6, by + 36, bw, 30);
        PlaceholderButton(s, "反转", bx + (bw + 6) * 2, by + 36, bw, 30);
        Button(s, "PC光源触发", "光源打开", bx, by + 72, bw, 30, Btn, ButtonWriteMode.Momentary);
        PlaceholderButton(s, "电批拧紧", bx + bw + 6, by + 72, bw, 30);
        PlaceholderButton(s, "电批自由旋转", bx + (bw + 6) * 2, by + 72, bw, 30);

        AddLabel(s, "气缸动作指令位于 PLC 的 FB 实例数据区（Modbus 不可寻址），灰显按钮需 PLC 侧把触发位镜像到 M/D 区后才可用；感应点状态已按 X 点实时显示。",
            RailContentX, FooterY - 22, RailContentW, 20, 11, Muted);

        s.MiddleScreenId = NavManualId;
        return s;
    }

    private void AddCylinderCard(Screen s, double x, double y, double w, double h, string title,
        string sensorA, string labelA, string sensorB, string labelB, string actionA, string actionB)
    {
        AddGroupBox(s, x, y, w, h, title, AxisHead);

        var cx = x + 8;
        var cw = w - 16;

        AddLabel(s, sensorA, cx, y + 32, 40, 20, 12, Number, WidgetFontWeight.SemiBold);
        AddLabel(s, labelA, cx + 42, y + 32, cw - 42, 20, 11, Muted);
        if (!Lamp(s, sensorA, cx + cw - 20, y + 36, 14, 14, Green))
            AddRect(s, cx + cw - 20, y + 36, 14, 14, DisabledBg, 2, Grid);

        AddLabel(s, sensorB, cx, y + 56, 40, 20, 12, Number, WidgetFontWeight.SemiBold);
        AddLabel(s, labelB, cx + 42, y + 56, cw - 42, 20, 11, Muted);
        if (!Lamp(s, sensorB, cx + cw - 20, y + 60, 14, 14, Green))
            AddRect(s, cx + cw - 20, y + 60, 14, 14, DisabledBg, 2, Grid);

        PlaceholderButton(s, actionA, cx, y + 88, (cw - 6) / 2, 30);
        PlaceholderButton(s, actionB, cx + (cw - 6) / 2 + 6, y + 88, (cw - 6) / 2, 30);
    }

    // ═══════════════════════════ 参数 · 轴 ═══════════════════════════

    private Screen BuildParamAxis()
    {
        var s = NewScreen(ParamAxisId, "轴参数", 11);
        AddTitleBar(s, "轴运动参数设置界面", RailContentX, RailContentW);
        AddFaultReset(s);

        var rows = new (string Caption, string Unit, Func<int, string> Tag, int Decimals, bool Input)[]
        {
            ("手动速度", "mm/s", i => $"afJogVelocity[{i}]", 2, true),
            ("自动高速 A", "mm/s", i => $"afVelocityA[{i}]", 2, true),
            ("自动中速 B", "mm/s", i => $"afVelocityB[{i}]", 2, true),
            ("自动低速 C", "mm/s", i => $"afVelocityC[{i}]", 2, true),
            ("正软限位", "mm", i => $"PositiveSoftLimit[{i}]", 2, true),
            ("负软限位", "mm", i => $"NegativeSoftLimit[{i}]", 2, true),
        };

        var titleW = 150.0;
        var axes = _axes.Take(4).ToList();
        var colW = (RailContentW - titleW) / Math.Max(1, axes.Count);
        var rowH = 46.0;
        var top = BodyY;

        AddRect(s, RailContentX, top, RailContentW, 34, TableHead, 0, Grid);
        AddLabel(s, "参数 \\ 轴", RailContentX, top, titleW, 34, 13, Text, WidgetFontWeight.Bold,
            WidgetTextAlignment.Center);
        for (var c = 0; c < axes.Count; c++)
        {
            AddLabel(s, axes[c].Name, RailContentX + titleW + c * colW, top, colW, 34, 14, Text,
                WidgetFontWeight.Bold, WidgetTextAlignment.Center);
        }

        for (var r = 0; r < rows.Length; r++)
        {
            var y = top + 34 + r * rowH;
            AddRect(s, RailContentX, y, RailContentW, rowH, Panel, 0, Grid);
            AddLabel(s, rows[r].Caption, RailContentX, y, titleW - 34, rowH, 13, Text,
                WidgetFontWeight.SemiBold);
            AddLabel(s, rows[r].Unit, RailContentX + titleW - 34, y, 32, rowH, 11, Muted);

            for (var c = 0; c < axes.Count; c++)
            {
                var x = RailContentX + titleW + c * colW;
                var tag = rows[r].Tag(axes[c].Index);
                if (!AddNumeric(s, tag, x + 6, y + 8, colW - 12, rowH - 16, 14, Number,
                        rows[r].Decimals, "", rows[r].Input, 0, 100000))
                {
                    Placeholder(s, x + 6, y + 8, colW - 12, rowH - 16);
                }
            }
        }

        // 软限位开关单独一行（ToggleSwitch 显示 ON/OFF）
        var swY = top + 34 + rows.Length * rowH;
        AddRect(s, RailContentX, swY, RailContentW, rowH, Panel, 0, Grid);
        AddLabel(s, "软限位启用", RailContentX, swY, titleW - 34, rowH, 13, Text,
            WidgetFontWeight.SemiBold);
        for (var c = 0; c < axes.Count; c++)
        {
            var x = RailContentX + titleW + c * colW;
            var tag = $"axSoftLimitEnable[{axes[c].Index}]";
            if (!Switch(s, tag, x + (colW - 80) / 2, swY + 9, 80, 28, "YES", "NO"))
                Placeholder(s, x + (colW - 80) / 2, swY + 9, 80, 28, "NO");
        }

        AddLabel(s, "提示：以上参数写入 PLC 后立即生效，修改前请确认设备处于手动/停止状态。",
            RailContentX, swY + rowH + 10, RailContentW, 22, 12, Muted);

        s.MiddleScreenId = NavParamId;
        return s;
    }

    // ═══════════════════════════ 参数 · 位置 ═══════════════════════════

    private Screen BuildParamPosition()
    {
        var s = NewScreen(ParamPositionId, "位置参数", 12);
        AddTitleBar(s, "位置参数设置界面（Unit: mm）", RailContentX, RailContentW);
        AddFaultReset(s);

        var axes = _axes.Take(4).ToList();
        var colW = (RailContentW - 8.0 * Math.Max(0, axes.Count - 1)) / Math.Max(1, axes.Count);
        var top = BodyY;

        for (var c = 0; c < axes.Count; c++)
        {
            var axis = axes[c];
            var x = RailContentX + c * (colW + 8);
            AddGroupBox(s, x, top, colW, FooterY - top - 8, axis.Name, AxisHead);

            var y = top + 34;
            AddLabel(s, "当前位置", x + 8, y, 78, 22, 11, Muted);
            if (!AddNumeric(s, $"afactPosition[{axis.Index}]", x + 88, y, colW - 96, 24, 14, Red, 2, "mm"))
                Placeholder(s, x + 88, y, colW - 96, 24);
            y += 30;

            var rows = Math.Min(Math.Max(axis.PositionNames.Count, 3), 6);
            for (var point = 0; point < rows; point++)
            {
                var name = point < axis.PositionNames.Count ? axis.PositionNames[point] : $"备用 {point}";
                AddLabel(s, name, x + 8, y, colW - 16, 20, 11, Muted);
                if (!AddNumeric(s, $"A{axis.Index}_SetPos[{point}]", x + 8, y + 20, colW - 16, 26, 14,
                        Number, 2, "mm", allowInput: true))
                {
                    Placeholder(s, x + 8, y + 20, colW - 16, 26);
                }

                y += 54;
            }
        }

        s.MiddleScreenId = NavParamId;
        return s;
    }

    // ═══════════════════════════ 参数 · 时间 ═══════════════════════════

    private Screen BuildParamTime()
    {
        var s = NewScreen(ParamTimeId, "时间参数", 13);
        AddTitleBar(s, "时间参数设置界面（单位：S）", RailContentX, RailContentW);
        AddFaultReset(s);

        var names = new[]
        {
            "轨道进料防呆时间", "轨道进料到位时间", "轨道进出料超时",
            "轨道出料延时时间", "安全门关延时"
        };

        var top = BodyY;
        var titleW = 260.0;
        var rowH = 40.0;

        AddRect(s, RailContentX, top, RailContentW, 34, TableHead, 0, Grid);
        AddLabel(s, "延时名称", RailContentX, top, titleW, 34, 13, Text, WidgetFontWeight.Bold,
            WidgetTextAlignment.Center);
        AddLabel(s, "时间设置", RailContentX + titleW, top, RailContentW - titleW, 34, 13, Text,
            WidgetFontWeight.Bold, WidgetTextAlignment.Center);

        for (var i = 0; i < names.Length; i++)
        {
            var y = top + 34 + i * rowH;
            AddRect(s, RailContentX, y, RailContentW, rowH, Panel, 0, Grid);
            AddLabel(s, names[i], RailContentX + 10, y, titleW - 20, rowH, 13, Text);
            Placeholder(s, RailContentX + titleW + 60, y + 7, 120, rowH - 14);
        }

        AddLabel(s, "以上延时参数存放在 PLC 的 FB 实例数据区，Modbus 无法读写（当前显示「—」）。请在 AutoShop 中把对应参数镜像到 D/R 区，再在变量表里改成镜像地址即可恢复。",
            RailContentX, top + 34 + names.Length * rowH + 16, RailContentW, 44, 12, Orange);

        s.MiddleScreenId = NavParamId;
        return s;
    }

    // ═══════════════════════════ 参数 · 系统 ═══════════════════════════

    private Screen BuildParamSystem()
    {
        var s = NewScreen(ParamSystemId, "系统参数", 14);
        AddTitleBar(s, "系统参数设置界面", RailContentX, RailContentW);
        AddFaultReset(s);

        var top = BodyY;
        var labelW = 200.0;
        var rowH = 46.0;
        var rows = new[] { "权限密码修改", "权限注销时间", "当前日期", "当前时间" };

        AddRect(s, RailContentX, top, RailContentW, rows.Length * rowH + 8, Panel, 0, Grid);
        for (var i = 0; i < rows.Length; i++)
        {
            var y = top + i * rowH;
            AddRect(s, RailContentX, y, RailContentW, rowH, Panel, 0, Grid);
            AddLabel(s, rows[i], RailContentX + 16, y, labelW, rowH, 14, Text, WidgetFontWeight.SemiBold);
        }

        var login = new UserLoginWidget
        {
            DisplayMode = UserLoginDisplayMode.Login,
            BackgroundColor = Btn,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 2
        };
        Add(s, login, "用户登录", RailContentX + labelW + 20, top + 6, 150, 34);

        AddLabel(s, "10 min", RailContentX + labelW + 20, top + rowH, 160, rowH, 14, Number);
        AddClock(s, RailContentX + labelW + 20, top + rowH * 2, 220, rowH, 14, Number, showDate: true);
        AddClock(s, RailContentX + labelW + 20, top + rowH * 3, 220, rowH, 14, Number, showDate: false);

        var infoY = top + rows.Length * rowH + 24;
        AddLabel(s, $"PLC IP 地址：{_options.Device.Host}", RailContentX, infoY, 320, 24, 13, Text);
        AddLabel(s, $"HMI IP 地址：{_options.Project.HmiIp}", RailContentX, infoY + 28, 320, 24, 13, Text);
        AddLabel(s, $"通讯：Modbus TCP / 端口 {_options.Device.Port} / 超时 {_options.Device.TimeoutMs} ms",
            RailContentX, infoY + 56, 520, 24, 13, Text);
        AddLabel(s, "默认账号：admin（管理员）/ eng（工程师）/ operator（操作员）",
            RailContentX, infoY + 92, 620, 24, 12, Muted);

        s.MiddleScreenId = NavParamId;
        return s;
    }

    // ═══════════════════════════ 参数 · 调机专用 ═══════════════════════════

    private Screen BuildParamTune()
    {
        var s = NewScreen(ParamTuneId, "调机专用", 15);
        AddTitleBar(s, "调试参数设置界面", RailContentX, RailContentW);
        AddFaultReset(s);

        var top = BodyY;
        var labelW = 220.0;
        var rowH = 38.0;

        var screwRows = new[]
        {
            ("螺丝设定数量", 0),
            ("第一个面螺丝颗数", 1),
            ("第二个面螺丝颗数", 2),
            ("第三个面螺丝颗数", 3),
            ("正面螺丝颗数", 4),
            ("当前螺丝数", 5)
        };

        AddGroupBox(s, RailContentX, top, 520, screwRows.Length * rowH + 40, "螺丝数量", AxisHead);
        for (var i = 0; i < screwRows.Length; i++)
        {
            var y = top + 34 + i * rowH;
            AddLabel(s, screwRows[i].Item1, RailContentX + 12, y, labelW, rowH, 13, Text);
            if (!AddNumeric(s, $"螺丝数量[{screwRows[i].Item2}]", RailContentX + labelW, y + 6, 120,
                    rowH - 12, 14, Number, 0, "", allowInput: true))
            {
                Placeholder(s, RailContentX + labelW, y + 6, 120, rowH - 12);
            }
        }
        AddLabel(s, "索引 0–5 的语义按 PLC 数组声明顺序推定，需现场核对（见 address-checklist 第 7 节）。",
            RailContentX + 12, top + screwRows.Length * rowH + 46, 480, 20, 11, Muted);

        AddGroupBox(s, RailContentX + 530, top, RailContentW - 530, 200, "屏蔽 / 联机（需 PLC 开放）",
            AxisHead);
        var switches = new[] { "工作前视觉屏蔽", "工作后视觉屏蔽", "上传屏蔽", "机器人扫码屏蔽", "机器人联机" };
        for (var i = 0; i < switches.Length; i++)
        {
            var y = top + 34 + i * 32;
            AddLabel(s, switches[i], RailContentX + 542, y, 160, 26, 12, Text);
            Placeholder(s, RailContentX + 710, y + 1, 80, 24, "NO");
        }

        var offsetTop = top + screwRows.Length * rowH + 82;
        AddGroupBox(s, RailContentX, offsetTop, RailContentW, 130,
            "定位偏差 Offset（X / Y / Z / R）", AxisHead);
        var offsets = new[] { ("Offset-X", "PosDeviationX"), ("Offset-Y", "PosDeviationY"),
            ("Offset-Z", "PosDeviationZ"), ("Offset-R", "PosDeviationR") };
        for (var i = 0; i < offsets.Length; i++)
        {
            var x = RailContentX + 16 + i * 226;
            AddLabel(s, offsets[i].Item1, x, offsetTop + 48, 80, 22, 12, Muted);
            if (!AddNumeric(s, offsets[i].Item2, x + 84, offsetTop + 46, 120, 26, 14, Number, 2, "mm",
                    allowInput: true))
            {
                Placeholder(s, x + 84, offsetTop + 46, 120, 26);
            }
        }

        s.MiddleScreenId = NavParamId;
        return s;
    }

    // ═══════════════════════════ 配方 ═══════════════════════════

    private Screen BuildRecipe()
    {
        var s = NewScreen(RecipeId, "配方", 16);
        AddTitleBar(s, "配方管理界面", FullContentX, FullContentW);
        AddFaultReset(s);

        var top = BodyY;
        AddGroupBox(s, FullContentX, top, 520, 300, "当前配方", AxisHead);

        AddLabel(s, "配方产品名", FullContentX + 16, top + 44, 100, 26, 13, Text);
        StringValue(s, "当前配方名", FullContentX + 120, top + 44, 380, 28);

        AddLabel(s, "配方号", FullContentX + 16, top + 86, 100, 26, 13, Text);
        if (!AddNumeric(s, "配方号", FullContentX + 120, top + 86, 100, 28, 16, Number, 0, "",
                allowInput: true, min: 0, max: 9999))
        {
            Placeholder(s, FullContentX + 120, top + 86, 100, 28);
        }

        AddLabel(s, "已下载配方号", FullContentX + 16, top + 128, 100, 26, 13, Text);
        if (!AddNumeric(s, "下载的配方号", FullContentX + 120, top + 128, 100, 28, 16, Number, 0, ""))
            Placeholder(s, FullContentX + 120, top + 128, 100, 28);

        AddLabel(s, "配方下载/上传触发位位于 PLC 的 FB 实例数据区（Modbus 不可寻址），"
                    + "请在 PLC 侧开放 M/D 触发位后再接线。", FullContentX + 16, top + 176, 480, 44, 12,
            Orange);

        var call = new RecipeCallWidget
        {
            RecipeGroupId = "recipe-product",
            BackgroundColor = Panel,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 0
        };
        Add(s, call, "配方调用", FullContentX + 16, top + 226, 240, 56);

        AddGroupBox(s, FullContentX + 532, top, FullContentW - 532, 300, "说明", AxisHead);
        var notes = new[]
        {
            "1. 配方号写入 PLC 后由 PLC 自行搬运点位表。",
            "2. 当前配方名来自 PLC（R 区字符串），HMI 端只读。",
            "3. 轴点位表在「位置参数」页按轴编辑，属 R 区可读写。",
            "4. 下载前请确认设备处于手动/停止状态。"
        };
        for (var i = 0; i < notes.Length; i++)
            AddLabel(s, notes[i], FullContentX + 546, top + 44 + i * 30, FullContentW - 560, 26, 12, Text);

        return s;
    }

    // ═══════════════════════════ 报警查询 ═══════════════════════════

    private Screen BuildAlarm()
    {
        var s = NewScreen(AlarmId, "报警查询", 17);

        var history = new AlarmHistoryWidget
        {
            BackgroundColor = Panel,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 0,
            FontFamily = UiFont,
            FontSize = 12,
            RowHeight = 26,
            ShowHeader = true,
            ShowFilterBar = true,
            ShowExportButton = true,
            DefaultRange = AlarmHistoryRange.Last7Days,
            PageSize = 14
        };
        Add(s, history, "报警历史", 8, TitleBarY, W - 16, FooterY - TitleBarY - 8);

        AddRect(s, 8, FooterY, W - 16, 36, Panel, 0, Grid);
        AddLabel(s, "● 红色表示当前报警　　● 绿色表示已清除的报警", 18, FooterY, 460, 36, 12, Muted);
        AddLabel(s, "报警信息取自 PLC 报警数组 Alarm_0..3（M6000–M6399）逐位文本",
            W - 470, FooterY, 460, 36, 12, Muted, WidgetFontWeight.Normal, WidgetTextAlignment.Right);
        return s;
    }

    // ═══════════════════════════ 公共状态条（顶层）═══════════════════════════

    /// <summary>
    /// 顶部 40px 状态条只在这里画一次，由 16 张内容页通过 <see cref="Screen.TopScreenId"/> 共用。
    /// 背景必须透明：它是顶层画面，任何底色都会盖住主画面。
    /// </summary>
    private Screen BuildCommonStatusBar()
    {
        var bar = NewTransparentScreen(CommonStatusBarId, "公共状态条", 90);
        AddStatusBar(bar);
        return bar;
    }

    // ═══════════════════════════ 导航条（中层）═══════════════════════════

    private Screen BuildManualRail()
    {
        var nav = NewTransparentScreen(NavManualId, "导航-手动", 91);
        AddRail(nav, new[]
        {
            ("主画面", HomeId),
            ("轨道轴", ManualAxisId),
            ("顶升轴", ManualLiftId),
            ("气缸操作", ManualCylinderId)
        });
        return nav;
    }

    private Screen BuildParamRail()
    {
        var nav = NewTransparentScreen(NavParamId, "导航-参数", 92);
        AddRail(nav, new[]
        {
            ("主画面", HomeId),
            ("轴参数", ParamAxisId),
            ("位置参数", ParamPositionId),
            ("时间参数", ParamTimeId),
            ("系统参数", ParamSystemId),
            ("调机专用", ParamTuneId)
        });
        return nav;
    }

    private Screen BuildIoRail()
    {
        var nav = NewTransparentScreen(NavIoId, "导航-IO", 93);
        AddRail(nav, new[]
        {
            ("主画面", HomeId),
            ("X0-X37", IoIn1Id),
            ("X40-X67", IoIn2Id),
            ("Y0-Y37", IoOut1Id),
            ("Y40-Y67", IoOut2Id)
        });
        return nav;
    }

    private Screen NewTransparentScreen(string id, string name, int number) => new()
    {
        Id = id,
        Name = name,
        ScreenNumber = number,
        Width = W,
        Height = H,
        BackgroundColor = null
    };

    private void AddRail(Screen nav, IReadOnlyList<(string Label, string TargetId)> items)
    {
        AddRect(nav, 0, StatusBarH, NavW, H - StatusBarH, new ColorArgb(255, 222, 235, 233), 0,
            new ColorArgb(255, 183, 205, 203));

        for (var i = 0; i < items.Count; i++)
        {
            var jump = new ScreenJumpWidget
            {
                Label = items[i].Label,
                TargetScreenId = items[i].TargetId,
                FontSize = 12,
                FontColor = Text,
                BackgroundColor = Panel,
                BorderBrush = Grid,
                BorderThickness = 1,
                BorderRadius = 3,
                HighlightWhenActive = true,
                ActiveColor = AxisHead,
                InactiveColor = Panel,
                ActiveFontColor = ColorArgb.White
            };
            Add(nav, jump, $"导航-{items[i].Label}", 4, StatusBarH + 8 + i * 52, NavW - 8, 44);
        }
    }

    // ═══════════════════════════ 公共骨架 ═══════════════════════════

    private Screen NewScreen(string id, string name, int number) => new()
    {
        Id = id,
        Name = name,
        ScreenNumber = number,
        Width = W,
        Height = H,
        BackgroundColor = Bg
    };

    private void AddStatusBar(Screen s)
    {
        AddRect(s, 0, 0, W, StatusBarH, Panel, 0);
        AddRect(s, 0, StatusBarH - 2, W, 2, AxisHead, 0);

        var home = new ScreenJumpWidget
        {
            Label = "主画面",
            TargetScreenId = HomeId,
            FontSize = 13,
            FontColor = ColorArgb.White,
            BackgroundColor = AxisHead,
            BorderBrush = AxisHead,
            BorderThickness = 1,
            BorderRadius = 2,
            HighlightWhenActive = false
        };
        Add(s, home, "状态条-主画面", 4, 4, 66, 32);

        AddRect(s, 76, 4, 42, 32, AxisHead, 2);
        AddLabel(s, "设备\n状态", 76, 4, 42, 32, 11, ColorArgb.White, WidgetFontWeight.Normal,
            WidgetTextAlignment.Center);

        if (!AddDynamicText(s, "MachineState1", 122, 4, 130, 32, 13, Text, "F0"))
        {
            AddLabel(s, "设备开机中", 122, 4, 130, 32, 13, Text, WidgetFontWeight.Normal,
                WidgetTextAlignment.Center);
        }

        AddRect(s, 258, 4, 42, 32, AxisHead, 2);
        AddLabel(s, "报警\n消息", 258, 4, 42, 32, 11, ColorArgb.White, WidgetFontWeight.Normal,
            WidgetTextAlignment.Center);
        if (!Lamp(s, "Faulting", 304, 12, 16, 16, Red))
            AddRect(s, 304, 12, 16, 16, DisabledBg, 2, Grid);

        var alarm = new ScreenJumpWidget
        {
            Label = "查看",
            TargetScreenId = AlarmId,
            FontSize = 11,
            FontColor = Text,
            BackgroundColor = Panel,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 2,
            HighlightWhenActive = false
        };
        Add(s, alarm, "状态条-报警", 324, 6, 48, 28);

        // 右侧：登录 + 日期时间
        var login = new UserLoginWidget
        {
            DisplayMode = UserLoginDisplayMode.Login,
            BackgroundColor = Orange,
            BorderBrush = Orange,
            BorderThickness = 1,
            BorderRadius = 2
        };
        Add(s, login, "状态条-登录", 740, 4, 100, 32);

        AddClock(s, 846, 2, 172, 36, 12, Text, showDate: true);
    }

    private void AddTitleBar(Screen s, string text, double x, double width)
    {
        AddRect(s, x, TitleBarY, width, TitleBarH, TitleBar, 0);
        AddLabel(s, text, x, TitleBarY, width, TitleBarH, 18, ColorArgb.White, WidgetFontWeight.Bold,
            WidgetTextAlignment.Center);
    }

    private void AddFaultReset(Screen s)
    {
        Button(s, "ResetButton_HMI", "故障复位", 4, FooterY + 4, 68, 34, Yellow,
            ButtonWriteMode.Momentary);
    }

    private void AddGroupBox(Screen s, double x, double y, double w, double h, string title,
        ColorArgb head, double headHeight = 28)
    {
        AddRect(s, x, y, w, h, Panel, 0, Grid);
        AddRect(s, x, y, w, headHeight, head, 0);
        AddLabel(s, title, x, y, w, headHeight, 13, ColorArgb.White, WidgetFontWeight.SemiBold,
            WidgetTextAlignment.Center);
    }

    private void AddStateRow(Screen s, double x, double y, double w, string caption, string tag,
        ColorArgb onColor)
    {
        AddLabel(s, caption, x, y, 62, 20, 11, Muted);
        if (!Lamp(s, tag, x + 64, y + 3, 16, 16, onColor))
            AddRect(s, x + 64, y + 3, 16, 16, DisabledBg, 2, Grid);
    }

    private void AddValueRow(Screen s, double x, double y, double w, string caption, string tag,
        string unit, int decimals, bool allowInput, ColorArgb color)
    {
        AddLabel(s, caption, x, y, 62, 20, 11, Muted);
        if (!AddNumeric(s, tag, x + 64, y + 1, w - 64, 20, 13, color, decimals, unit, allowInput))
            Placeholder(s, x + 64, y + 1, w - 64, 20);
    }

    // ═══════════════════════════ 控件工厂 ═══════════════════════════

    private T Add<T>(Screen s, T widget, string name, double x, double y, double w, double h)
        where T : Widget
    {
        widget.Name = name;
        widget.X = x;
        widget.Y = y;
        widget.Width = w;
        widget.Height = h;
        s.Widgets.Add(widget);
        return widget;
    }

    private void AddRect(Screen s, double x, double y, double w, double h,
        ColorArgb? fill, double radius, ColorArgb? border = null, double borderWidth = 1)
    {
        var rect = new RectangleWidget
        {
            BackgroundColor = fill,
            BorderBrush = border,
            BorderThickness = border.HasValue ? borderWidth : 0,
            BorderRadius = radius
        };
        Add(s, rect, $"rect-{s.Widgets.Count}", x, y, w, h);
    }

    private void AddLabel(Screen s, string text, double x, double y, double w, double h,
        double fontSize, ColorArgb? color = null, WidgetFontWeight weight = WidgetFontWeight.Normal,
        WidgetTextAlignment align = WidgetTextAlignment.Left)
    {
        var label = new TextLabelWidget
        {
            Text = text,
            FontFamily = UiFont,
            FontSize = fontSize,
            FontColor = color ?? Text,
            FontWeight = weight,
            TextAlignment = align,
            VerticalAlignment = WidgetVerticalAlignment.Center
        };
        Add(s, label, $"label-{s.Widgets.Count}", x, y, w, h);
    }

    private void AddClock(Screen s, double x, double y, double w, double h, double fontSize,
        ColorArgb color, bool showDate)
    {
        var clock = new ClockWidget
        {
            Mode = ClockMode.System,
            ShowDate = showDate,
            TimeFormat = ClockTimeFormat.HHMMSS,
            DateFormat = ClockDateFormat.YMD,
            FontFamily = UiFont,
            FontSize = fontSize,
            ForegroundColor = color,
            TextAlignment = displayAlign(w),
            VerticalAlignment = WidgetVerticalAlignment.Center
        };
        Add(s, clock, $"clock-{s.Widgets.Count}", x, y, w, h);

        static WidgetTextAlignment displayAlign(double width)
            => width >= 200 ? WidgetTextAlignment.Center : WidgetTextAlignment.Left;
    }

    /// <summary>数值控件；变量缺失时返回 false（调用方决定是否画占位）。</summary>
    private bool AddNumeric(Screen s, string tagName, double x, double y, double w, double h,
        double fontSize, ColorArgb color, int decimals, string unit, bool allowInput = false,
        double min = 0, double max = 100000)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        _ = fontSize; // NumericWidget 无 FontSize 属性（渲染层统一用默认字号）
        var numeric = new NumericWidget
        {
            TagName = fullName,
            FontFamily = UiFont,
            FontColor = color,
            TextAlignment = WidgetTextAlignment.Left,
            VerticalAlignment = WidgetVerticalAlignment.Center,
            BackgroundColor = ColorArgb.Transparent,
            BorderBrush = ColorArgb.Transparent,
            BorderThickness = 0,
            BorderRadius = 0,
            Decimals = decimals,
            Unit = unit,
            AllowInput = allowInput,
            IsEnabled = true,
            Min = min,
            Max = max
        };
        Add(s, numeric, $"num-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private bool AddDynamicText(Screen s, string tagName, double x, double y, double w, double h,
        double fontSize, ColorArgb color, string format)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        _ = fontSize; // DynamicTextWidget 无 FontSize 属性
        var widget = new DynamicTextWidget
        {
            TagName = fullName,
            FontFamily = UiFont,
            FontColor = color,
            TextAlignment = WidgetTextAlignment.Center,
            VerticalAlignment = WidgetVerticalAlignment.Center,
            BackgroundColor = ColorArgb.Transparent,
            BorderBrush = ColorArgb.Transparent,
            BorderThickness = 0,
            BorderRadius = 0,
            Format = format
        };
        Add(s, widget, $"dyn-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    /// <summary>字符串变量用滚动标签显示。</summary>
    private bool StringValue(Screen s, string tagName, double x, double y, double w, double h)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var widget = new ScrollLabelWidget
        {
            TagName = fullName,
            Text = "—",
            FontFamily = UiFont,
            FontColor = Text,
            TextAlignment = WidgetTextAlignment.Left,
            VerticalAlignment = WidgetVerticalAlignment.Center,
            Direction = ScrollDirection.Left,
            Speed = 1,
            Loop = false,
            PauseMs = 0
        };
        Add(s, widget, $"str-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private bool Lamp(Screen s, string tagName, double x, double y, double w, double h,
        ColorArgb onColor)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var lamp = new LampWidget
        {
            TagName = fullName,
            OnColor = onColor,
            OffColor = new ColorArgb(255, 205, 214, 213),
            Blink = false,
            BackgroundColor = null,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 3
        };
        Add(s, lamp, $"lamp-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    /// <summary>数值型状态灯：默认绿，命中阈值区间变指定色（用于「报警代码 &gt; 0」这类判断）。</summary>
    private bool NumLamp(Screen s, string tagName, double x, double y, double w, double h,
        ColorArgb alarmColor, double min, double max)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var lamp = new NumStateLampWidget
        {
            TagName = fullName,
            Thresholds = new List<(double Min, double Max, ColorArgb Color)> { (min, max, alarmColor) },
            DefaultColor = Green
        };
        Add(s, lamp, $"numlamp-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private bool Button(Screen s, string tagName, string text, double x, double y, double w, double h,
        ColorArgb color, ButtonWriteMode mode)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var button = new ButtonWidget
        {
            TagName = fullName,
            Text = text,
            BackColor = color,
            PressColor = BtnPress,
            HoverColor = BtnPress,
            DisabledColor = DisabledBg,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 3,
            WriteMode = mode,
            IsEnabled = true
        };
        Add(s, button, $"btn-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private void BigButton(Screen s, string tagName, string text, double x, double y, double w, double h,
        ColorArgb color)
    {
        if (Button(s, tagName, text, x, y, w, h, color, ButtonWriteMode.Momentary)) return;

        var button = new ButtonWidget
        {
            Text = text,
            BackColor = DisabledBg,
            PressColor = DisabledBg,
            HoverColor = DisabledBg,
            DisabledColor = DisabledBg,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 3,
            IsEnabled = false,
            WriteMode = ButtonWriteMode.Momentary
        };
        Add(s, button, $"btn-{s.Widgets.Count}", x, y, w, h);
    }

    private void PlaceholderButton(Screen s, string text, double x, double y, double w, double h)
    {
        var button = new ButtonWidget
        {
            Text = text,
            BackColor = DisabledBg,
            PressColor = DisabledBg,
            HoverColor = DisabledBg,
            DisabledColor = DisabledBg,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 3,
            IsEnabled = false,
            WriteMode = ButtonWriteMode.Momentary
        };
        Add(s, button, $"btn-ph-{s.Widgets.Count}", x, y, w, h);
    }

    private void Placeholder(Screen s, double x, double y, double w, double h, string text = "—")
    {
        AddRect(s, x, y, w, h, DisabledBg, 2, Grid);
        AddLabel(s, text, x, y, w, h, 12, DisabledText, WidgetFontWeight.Normal,
            WidgetTextAlignment.Center);
    }

    private bool Switch(Screen s, string tagName, double x, double y, double w, double h,
        string onText, string offText)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var toggle = new ToggleSwitchWidget
        {
            TagName = fullName,
            OnText = onText,
            OffText = offText,
            OnColor = Green,
            OffColor = DisabledBg,
            ThumbColor = ColorArgb.White,
            BackgroundColor = null,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 12,
            IsEnabled = true
        };
        Add(s, toggle, $"toggle-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private bool Slider(Screen s, string tagName, double x, double y, double w, double h)
    {
        var fullName = Resolve(tagName);
        if (fullName == null)
        {
            Placeholder(s, x, y, w, h, "");
            return false;
        }

        var slider = new SliderWidget
        {
            TagName = fullName,
            Min = 0,
            Max = 100,
            Step = 1,
            TrackColor = new ColorArgb(255, 205, 214, 213),
            FillColor = AxisHead,
            ThumbColor = ColorArgb.White,
            BackgroundColor = null,
            BorderBrush = null,
            BorderThickness = 0,
            BorderRadius = 0,
            IsEnabled = true
        };
        Add(s, slider, $"slider-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private bool AddDropdown(Screen s, string tagName, double x, double y, double w, double h,
        IReadOnlyList<string> options)
    {
        var fullName = Resolve(tagName);
        if (fullName == null) return false;

        var dropdown = new DropdownSelectWidget
        {
            TagName = fullName,
            Options = options.Select((text, index) => $"{index}:{text}").ToList(),
            BackgroundColor = Panel,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 2,
            IsEnabled = true
        };
        Add(s, dropdown, $"ddl-{s.Widgets.Count}", x, y, w, h);
        return true;
    }

    private void AddJumpButton(Screen s, string label, string targetScreenId, double x, double y,
        double w, double h)
    {
        var jump = new ScreenJumpWidget
        {
            Label = label,
            TargetScreenId = targetScreenId,
            FontSize = 13,
            FontColor = ColorArgb.White,
            BackgroundColor = TitleBar,
            BorderBrush = Grid,
            BorderThickness = 1,
            BorderRadius = 3,
            HighlightWhenActive = false
        };
        Add(s, jump, $"jump-{s.Widgets.Count}", x, y, w, h);
    }

    private string? Resolve(string name)
    {
        if (_tagByName.TryGetValue(name, out var fullName))
            return fullName;
        _missingTags.Add(name);
        return null;
    }
}
