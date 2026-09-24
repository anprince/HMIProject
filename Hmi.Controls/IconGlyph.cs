namespace Hmi.Controls;

/// <summary>
/// Font Awesome 7 Free 图标 Unicode 码点常量。
/// 在 XAML 中使用: Text="&#xXXXX;" 配合 FontFamily="{StaticResource FASolid/Regular/Brands}"
/// 在 C# 中使用: IconGlyph.Play 等常量
/// </summary>
public static class IconGlyph
{
    // ==================== 窗口控制 ====================
    public const string WindowMinimize = "\uf2d1";
    public const string WindowMaximize = "\uf2d0";
    public const string WindowRestore = "\uf2d2";
    public const string Close = "\uf00d";
    public const string Xmark = Close;                  // 关闭/退出（别名，同 Close）

    // ==================== 导航 ====================
    public const string Play = "\uf04b";
    public const string Stop = "\uf04d";
    public const string Camera = "\uf030";
    public const string FileLines = "\uf15c";
    public const string Keyboard = "\uf11c";
    public const string Gear = "\uf013";
    public const string Gears = "\uf085";
    public const string Eye = "\uf06e";
    public const string Language = "\uf2f2";   // 注意：与 Stopwatch 码点巧合相同（语义不同，勿合并为别名）
    public const string User = "\uf007";
    public const string ChevronDown = "\uf078";

    // ==================== 状态栏 ====================
    public const string Clock = "\uf017";
    public const string Calendar = "\uf133";           // 日期/时间选择按钮（属性面板的历史趋势起止时间）
    public const string CircleCheck = "\uf058";
    public const string CircleXmark = "\uf057";
    public const string CircleExclamation = "\uf06a";
    public const string ExclamationCircle = CircleExclamation; // 报警条（别名，同 CircleExclamation）
    public const string ChartSimple = "\ue473";       // 性能图表（FA6.1+ 的 chart-simple 码点为 U+E473；旧的 U+F473 在 FA7 免费字体中不存在）
    public const string ClipboardList = "\uf46d";     // 日志列表
    public const string History = "\uf1da";           // 历史报警（FA clock-rotate-left，受 IconGlyphCoverageTests 守护）

    // ==================== 视图标题 ====================
    public const string Lightbulb = "\uf0eb";
    public const string Server = "\uf233";
    public const string Crosshair = "\uf140";
    public const string TemperatureHalf = "\uf2dc";
    public const string Cube = "\uf1b2";
    public const string TableCells = "\uf00a";

    // ==================== Widget 图标 ====================
    // 基础图元
    public const string Minus = "\uf068";              // 直线
    public const string Square = "\uf0c8";             // 矩形
    public const string Circle = "\uf111";             // 椭圆
    public const string CircleOutline = Circle;        // 圆(轮廓) — 用于弧线（别名，同 Circle）
    public const string Table = "\uf0ce";              // 表格
    public const string ChartLine = "\uf201";          // 折线
    public const string Shapes = "\uf61f";             // 多边形（FA7 免费版没有 draw-polygon，用 shapes 表达）
    public const string DrawPolygon = Shapes;          // 多边形（旧名别名；旧码点 U+F44A 在 FA7 免费字体中不存在）
    // 指示类 + 通用
    public const string TrafficLight = "\uf637";       // 多态灯
    public const string Text = "\uf031";               // 动态文本 / 滚动标签
    public const string Font = Text;                   // 文本标签（别名，同 Text；工具箱 IconKey="Font" 需要此常量名，否则静默兜底成实心圆）
    // 输入类
    public const string CheckSquare = "\uf14a";        // 按钮
    public const string Edit = "\uf044";               // 文本输入
    public const string ToggleOn = "\uf205";           // 开关
    public const string List = "\uf03a";               // 下拉选择 / 事件列表
    public const string Sliders = "\uf1de";            // 滑动条 / 位状态设置
    // 数据显示
    public const string Hashtag = "\uf292";            // 数值显示
    public const string ChartBar = "\uf080";           // 柱状图
    // 图表
    public const string ChartArea = "\uf1fe";          // 历史曲线
    public const string Gauge = "\uf624";              // 仪表盘
    public const string Flask = "\uf0c3";              // 液位图
    public const string ChartPie = "\uf200";           // 饼图
    // 系统
    public const string ArrowRight = "\uf061";         // 画面跳转
    public const string ExclamationTriangle = "\uf071"; // 报警列表
    // 多媒体 & 其他
    public const string VolumeUp = "\uf028";           // 音频播放
    public const string Video = "\uf03d";              // 视频播放
    public const string Globe = "\uf0ac";              // 浏览器
    public const string Book = "\uf02d";               // 配方调用
    // 样式美化类
    public const string Spinner = "\uf110";            // 进度条(圆环)
    public const string ListOl = "\uf0cb";             // 步骤条
    public const string SquareFull = "\uf45c";         // 面板/卡片
    // 数据显示类
    public const string Stopwatch = "\uf2f2";          // 波形图（注意：与 Language 码点巧合相同，语义不同）
    public const string Microchip = "\uf2db";          // LED 数码管
    // 工业设备类
    public const string Water = "\uf773";              // 管道
    public const string FaucetDrip = "\ue006";         // 阀门
    public const string Wind = "\uf72e";               // 鼓风机
    public const string RightLong = "\uf30b";          // 传送带
    public const string WineBottle = "\uf72f";         // 瓶子/液罐
    public const string ThermometerHalf = "\uf2c9";    // 温度计

    // ==================== 操作按钮 ====================
    public const string Save = "\uf0c7";
    public const string Link = "\uf0c1";
    public const string Refresh = "\uf021";
    public const string Check = "\uf00c";
    public const string Plus = "\u002b";
    public const string Wrench = "\uf0ad";
    public const string Search = "\uf002";
    public const string Copy = "\uf0c5";
    public const string Paste = "\uf0ea";
    public const string Trash = "\uf1f8";

    // ==================== 系统/杂项 ====================
    public const string Robot = "\uf544";
    public const string SignIn = "\uf2f6";
    public const string SignOut = "\uf2f5";
    public const string Users = "\uf0c0";
    public const string Lock = "\uf023";
    public const string Sun = "\uf185";
    public const string Moon = "\uf186";
    public const string CircleInfo = "\uf05a";

    // ==================== PropertyGrid ====================
    public const string Folder = "\uf07c";
    public const string FolderOpen = "\uf07b";
    public const string PlusSquare = "\uf0fe";
    public const string MinusSquare = "\uf146";

    // ==================== Widget 占位符 ====================
    public const string Image = "\uf03e";

    // ─── 图标列表工具方法 ───

    /// <summary>反射枚举所有 const 图标常量（名称 → Unicode 码点）</summary>
    public static System.Collections.Generic.Dictionary<string, string> GetAllIcons()
    {
        var icons = new System.Collections.Generic.Dictionary<string, string>();
        foreach (var field in typeof(IconGlyph).GetFields(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (field.FieldType == typeof(string) && field.IsLiteral)
                icons[field.Name] = (string)field.GetValue(null)!;
        }
        return icons;
    }

    /// <summary>所有已命名图标常量名的数组，用于 ComboBox 选项列表</summary>
    public static string[] IconNames => GetAllIcons().Keys.ToArray();
}
