using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AvalonDock;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;
using AvalonDock.Themes;
using Hmi.Controls;
using Hmi.Studio.ViewModels;
using Hmi.Studio.Views;

namespace Hmi.Studio.Services;

/// <summary>窗口布局服务实现 —— 管理 AvalonDock 布局持久化与 AgentPanel 生命周期</summary>
public class WindowLayoutService : IWindowLayoutService
{
    private readonly IPanelRegistry _panelRegistry;
    private DockingManager? _dockManager;
    private MainWindowViewModel? _vm;
    private string? _defaultLayoutXml;

    public WindowLayoutService(IPanelRegistry panelRegistry)
    {
        _panelRegistry = panelRegistry;
    }

    public void Attach(DockingManager dockManager, MainWindowViewModel viewModel)
    {
        _dockManager = dockManager;
        _vm = viewModel;
    }

    public void Detach()
    {
        _dockManager = null;
        _vm = null;
        _defaultLayoutXml = null;
    }

    // ═══════════════════════════════════════════
    //  主题
    // ═══════════════════════════════════════════

    public void ApplyInitialTheme()
    {
        ApplyAvalonDockTheme(Hmi.Controls.ThemeManager.GetCurrentTheme());
        Hmi.Controls.ThemeManager.ThemeChanged += ApplyAvalonDockTheme;
    }

    public void ApplyAvalonDockTheme(string theme)
    {
        if (_dockManager == null) return;
        _dockManager.Theme = theme == "Light"
            ? new Vs2013LightTheme()
            : new Vs2013DarkTheme();
    }

    // ═══════════════════════════════════════════
    //  布局持久化
    // ═══════════════════════════════════════════

    public void SaveDefaultLayoutReference()
    {
        if (_dockManager == null) return;
        try
        {
            using var ms = new MemoryStream();
            var serializer = new XmlLayoutSerializer(_dockManager);
            serializer.Serialize(ms);
            ms.Position = 0;
            using var reader = new StreamReader(ms);
            _defaultLayoutXml = reader.ReadToEnd();
        }
        catch { /* 忽略 */ }
    }

    public void LoadLayout()
    {
        if (_dockManager == null) return;

        string layoutFile = GetLayoutPath();
        if (!File.Exists(layoutFile)) return;

        try
        {
            var serializer = new XmlLayoutSerializer(_dockManager);
            serializer.Deserialize(layoutFile);
        }
        catch (Exception ex)
        {
            _vm?.Log($"加载布局失败，使用默认布局: {ex.Message}");
        }
    }

    public void SaveLayout()
    {
        if (_dockManager == null) return;
        try
        {
            var serializer = new XmlLayoutSerializer(_dockManager);
            serializer.Serialize(GetLayoutPath());
            _vm?.Log("窗口布局已保存");
        }
        catch (Exception ex)
        {
            _vm?.Log($"保存布局失败: {ex.Message}");
        }
    }

    public void ResetLayout()
    {
        if (_dockManager == null) return;
        try
        {
            var layoutFile = GetLayoutPath();
            if (File.Exists(layoutFile))
                File.Delete(layoutFile);

            if (!string.IsNullOrEmpty(_defaultLayoutXml))
            {
                using var ms = new MemoryStream();
                using var writer = new StreamWriter(ms);
                writer.Write(_defaultLayoutXml);
                writer.Flush();
                ms.Position = 0;
                var serializer = new XmlLayoutSerializer(_dockManager);
                serializer.Deserialize(ms);
            }

            _vm?.Log("窗口布局已恢复为默认");
        }
        catch (Exception ex)
        {
            _vm?.Log($"恢复默认布局失败: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════
    //  AI Agent 面板管理
    // ═══════════════════════════════════════════

    public void ShowAgentPanel()
    {
        if (_dockManager == null || _vm == null) return;

        EnsureAgentAnchorableExists();
        var anchor = FindAnchorable("AgentPanel");
        if (anchor == null) return;

        ActivateAnchorable(anchor);
    }

    /// <summary>唤出属性面板（右键菜单"属性"入口），任意布局状态下都能激活</summary>
    public void ShowPropertyPanel()
    {
        if (_dockManager == null || _vm == null) return;

        var anchor = FindAnchorable("PropertyPanel");
        if (anchor == null) return;

        ActivateAnchorable(anchor);
    }

    private static void ActivateAnchorable(LayoutAnchorable anchor)
    {
        if (anchor.IsHidden) anchor.Show();
        else if (anchor.IsAutoHidden) anchor.ToggleAutoHide();
        else if (!anchor.IsVisible) anchor.Show();
        else anchor.IsActive = true;

        anchor.IsActive = true;
    }

    private LayoutAnchorable? FindAnchorable(string contentId)
    {
        if (_dockManager == null) return null;

        var anchor = _dockManager.Layout.Descendents()
            .OfType<LayoutAnchorable>()
            .FirstOrDefault(a => a.ContentId == contentId);
        anchor ??= _dockManager.Layout.Hidden
            .FirstOrDefault(a => a.ContentId == contentId);
        anchor ??= _dockManager.Layout.FloatingWindows
            .SelectMany(fw => fw.Descendents())
            .OfType<LayoutAnchorable>()
            .FirstOrDefault(a => a.ContentId == contentId);
        return anchor;
    }

    private void EnsureAgentAnchorableExists()
    {
        if (_dockManager == null || _vm == null) return;
        if (FindAnchorable("AgentPanel") != null) return;

        var outputLog = _dockManager.Layout.Descendents()
            .OfType<LayoutAnchorable>()
            .FirstOrDefault(a => a.ContentId == "OutputLog");
        if (outputLog?.Parent is LayoutAnchorablePane pane)
        {
            var agentAnchor = new LayoutAnchorable
            {
                ContentId = "AgentPanel",
                Title = "AI Agent",
                CanHide = true,
            };

            var view = new AgentPanelView();
            view.SetBinding(UserControl.DataContextProperty,
                new Binding("AgentPanel") { Source = _vm });
            agentAnchor.Content = view;

            pane.Children.Add(agentAnchor);
            _vm.Log("AI Agent 面板已自动创建（布局文件中缺少该面板）");
        }
    }

    // ═══════════════════════════════════════════
    //  插件可停靠面板管理
    // ═══════════════════════════════════════════

    /// <summary>
    /// 将 <see cref="IPanelRegistry"/> 中注册的插件面板插入到右侧属性区。
    /// 已存在的面板（布局文件里已有或已插入）自动跳过，可安全重复调用。
    /// </summary>
    public void EnsurePluginPanelsExist()
    {
        if (_dockManager == null || _vm == null) return;

        var plugins = _panelRegistry.GetAll();
        if (plugins.Count == 0) return;

        // 以属性面板为锚点，定位右侧属性/绑定所在的 pane
        var propAnchor = FindAnchorable("PropertyPanel");
        if (propAnchor?.Parent is not LayoutAnchorablePane pane) return;

        foreach (var plugin in plugins)
        {
            if (string.IsNullOrEmpty(plugin.ContentId)) continue;
            if (FindAnchorable(plugin.ContentId) != null) continue;  // 已存在则跳过

            var anchor = new LayoutAnchorable
            {
                ContentId = plugin.ContentId,
                Title = plugin.Title,
                CanHide = true,
            };
            try
            {
                anchor.Content = plugin.CreateContent();
            }
            catch (Exception ex)
            {
                _vm.Log($"插件面板「{plugin.Title}」内容创建失败: {ex.Message}");
                continue;
            }

            pane.Children.Add(anchor);
            _vm.Log($"插件面板「{plugin.Title}」已插入右侧属性区");
        }
    }

    /// <summary>唤出指定 ContentId 的面板（菜单入口通用调用）</summary>
    public void ShowPanel(string contentId)
    {
        if (_dockManager == null || _vm == null) return;

        EnsurePluginPanelsExist();
        var anchor = FindAnchorable(contentId);
        if (anchor == null) return;

        ActivateAnchorable(anchor);
    }

    private static string GetLayoutPath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HmiStudio");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "layout.xml");
    }
}
