using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Hmi.Studio.Views.Dialogs;

public partial class HelpWindow : Window
{
    private static readonly Dictionary<string, string> HelpContent = new()
    {
        ["overview"] = "HMI Studio v1.0\n\nHMI Studio 是一款面向工业自动化的人机界面设计软件。\n\n" +
                       "功能特点:\n• 42 种 WPF 控件，涵盖图元/指示/输入/显示/图表/系统\n• 实时数据绑定与通信\n• 多语言支持（中/英/日等）\n• 用户权限管理与审计\n• 离线模拟调试\n• Kiosk 部署模式\n\n" +
                       "架构: .NET 8 + WPF + Prism MVVM + HslCommunication",

        ["basics"] = "基础操作\n\n打开 HMI Studio 后，左侧显示工具箱（42 种控件分类排列），右侧显示属性面板和绑定面板。\n\n" +
                     "1. 拖拽控件: 从工具箱按住鼠标左键拖拽到画布释放\n" +
                     "2. 选中控件: 在画布单击控件，右侧属性面板显示其属性\n" +
                     "3. 移动控件: 按住鼠标左键拖拽画布上的控件\n" +
                     "4. 删除控件: 选中后按 Delete 键\n" +
                     "5. 撤销/重做: Ctrl+Z / Ctrl+Y\n" +
                     "6. 保存: Ctrl+S",

        ["shapes"] = "基础图元控件 (6种)\n\n1. 直线(Line): 绘制线段，支持颜色/线宽\n" +
                     "2. 矩形(Rectangle): 矩形图元，支持填充色/边框色/边框宽度/圆角(CornerRadius)\n" +
                     "3. 椭圆(Ellipse): 椭圆/圆形\n" +
                     "4. 文本(TextLabel): 静态文本标签\n" +
                     "5. 图片(Image): 显示图片资源\n" +
                     "6. 组容器(GroupContainer): 子控件容器",

        ["indicators"] = "指示类控件 (3种)\n\n1. 指示灯(Lamp): 双色指示灯(ON/OFF)，支持闪烁\n" +
                         "2. 多态灯(NumStateLamp): 多阈值分区着色\n" +
                         "3. 动态文本(DynamicText): 实时显示变量值，支持格式化",

        ["inputs"] = "输入类控件 (4种)\n\n1. 按钮(Button): 触发写值操作\n" +
                     "2. 数值控件(Numeric): 数值显示+输入，允许输入后弹数字键盘\n" +
                     "3. 文本输入(TextInput): 字符串输入\n" +
                     "4. 开关(ToggleSwitch): 双态切换，支持 ON/OFF 文本",

        ["display"] = "数据显示控件 (2种)\n\n1. 进度条(BarGraph): 水平/垂直条状显示\n" +
                      "2. 时钟(Clock): 实时系统时间显示",

        ["charts"] = "图表类控件 (3种)\n\n1. 实时趋势(RealtimeTrend): 绑定变量，按时间窗口滚动显示实时曲线\n" +
                     "2. 历史趋势(HistoricalTrend): 绑定变量 + 起止时间，回看落盘的历史采样（适合班次/事件回放）\n" +
                     "3. 饼图(PieChart): 扇区绑变量取实时值（或填静态值），按占比显示并可配色、排序",

        ["system"] = "系统与其它控件\n\n滚动标签、状态图片、下拉选择、滑块、软键盘、位状态设置、\n" +
                     "仪表盘、液位图、报警列表、报警条、事件显示、声音播放器、\n" +
                     "视频播放器、网页浏览器、用户登录、配方调用、折线、多边形、圆弧、\n" +
                     "画面跳转、软键盘、位状态",

        ["m3m4"] = "M3/M4 新功能\n\nM3 体验:\n• 用户权限: 登录/登出/PBKDF2验证/会话超时/账户锁定\n• 多语言: @lang:key 文本绑定 + 即时切换 + 翻译编辑器\n• 离线模拟: .simscene 场景管理 + 手动置值面板\n• Kiosk部署: Alt+F4/Win键拦截 + 屏保锁定 + 开机自启\n\nM4 打磨:\n• 性能监控: FPS/通信延迟/内存\n• Excel导入导出: 变量表/配方 CSV\n• 工程检查: 静态绑定校验/资源完整性\n• 帮助文档: F1 上下文帮助",

        ["shortcuts"] = "快捷键\n\n全局:\nCtrl+N  新建工程\nCtrl+O  打开工程\nCtrl+S  保存工程\nCtrl+Z  撤销\nCtrl+Y  重做\nDelete  删除选中控件\nF1      打开帮助\n\n画布:\n左键拖动  移动控件\n右键拖拽  平移画布(开发中)\n滚轮      缩放画布(开发中)",

        ["about"] = $"关于\n\nHMI Studio v1.0\n\n技术栈: .NET 8.0 + WPF + Prism + CommunityToolkit.Mvvm\n" +
                    $"编译时间: {DateTime.Now:yyyy-MM-dd HH:mm}\n\n" +
                    $"© 2024-2026 SHTC. All rights reserved."
    };

    public HelpWindow(string? topic = null)
    {
        InitializeComponent();
        Title = "帮助 - HMI Studio";

        // 默认显示概述
        TocList.SelectedIndex = 0;

        if (topic != null && HelpContent.TryGetValue(topic, out var content))
        {
            ContentBlock.Text = content;
            // 选择对应目录项
            foreach (var item in TocList.Items)
            {
                if (item is ListBoxItem lbi && lbi.Tag as string == topic)
                {
                    TocList.SelectedItem = item;
                    break;
                }
            }
        }
    }

    private void TocList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TocList.SelectedItem is ListBoxItem item && item.Tag is string key)
        {
            if (HelpContent.TryGetValue(key, out var content))
                ContentBlock.Text = content;
        }
    }
}
