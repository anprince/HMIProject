using System.Windows;
using AvalonDock;
using Hmi.Studio.ViewModels;

namespace Hmi.Studio.Services;

/// <summary>窗口布局服务抽象 —— 封装 AvalonDock 布局持久化、AgentPanel 管理、主题同步</summary>
public interface IWindowLayoutService
{
    /// <summary>附加到 DockingManager</summary>
    void Attach(DockingManager dockManager, MainWindowViewModel viewModel);

    /// <summary>保存当前 XAML 默认布局作为恢复参考</summary>
    void SaveDefaultLayoutReference();

    /// <summary>从文件加载保存的布局</summary>
    void LoadLayout();

    /// <summary>保存当前布局到文件</summary>
    void SaveLayout();

    /// <summary>恢复默认布局（删除布局文件 + 重新应用 XAML 默认）</summary>
    void ResetLayout();

    /// <summary>同步切换 AvalonDock 主题</summary>
    void ApplyAvalonDockTheme(string theme);

    /// <summary>唤出 AI Agent 面板</summary>
    void ShowAgentPanel();

    /// <summary>唤出属性面板</summary>
    void ShowPropertyPanel();

    /// <summary>将注册表中插件面板插入右侧属性区（已存在自动跳过）</summary>
    void EnsurePluginPanelsExist();

    /// <summary>唤出指定 ContentId 的面板</summary>
    void ShowPanel(string contentId);

    /// <summary>应用默认主题（启动时）</summary>
    void ApplyInitialTheme();

    /// <summary>分离并清理资源</summary>
    void Detach();
}
