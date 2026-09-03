namespace Hmi.Controls;

/// <summary>
/// 声明一个 AvalonDock 可停靠功能面板的插件契约。
/// 插件（如报表、MES 对接等）实现此接口，并在宿主启动时通过
/// <c>IPanelRegistry.Register</c> 注册，即可自动挂载为可拖拽停靠面板。
/// </summary>
public interface IDockablePanelPlugin
{
    /// <summary>稳定 ContentId（布局持久化与反查依赖它，发布后不可变）</summary>
    string ContentId { get; }

    /// <summary>面板标题</summary>
    string Title { get; }

    /// <summary>"窗口"下拉菜单里的显示名（null/空 = 不注册菜单入口）</summary>
    string? MenuLabel { get; }

    /// <summary>面板内容控件（UserControl），由插件提供</summary>
    object CreateContent();
}
