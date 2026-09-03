namespace Hmi.Controls;

/// <summary>
/// 可停靠面板注册表契约 —— 插件通过它把 <see cref="IDockablePanelPlugin"/>
/// 注册到宿主，宿主据此自动插入 AvalonDock 布局并生成菜单入口。
/// 放在 Hmi.Controls（插件契约程序集），使插件无需引用宿主（Hmi.Studio）即可依赖。
/// </summary>
public interface IPanelRegistry
{
    void Register(IDockablePanelPlugin plugin);
    IReadOnlyList<IDockablePanelPlugin> GetAll();
}
