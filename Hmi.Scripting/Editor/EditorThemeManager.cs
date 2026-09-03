using Hmi.Controls;
using ICSharpCode.AvalonEdit.Highlighting;

namespace Hmi.Scripting.Editor;

/// <summary>
/// 编辑器主题管理器 —— 监听系统 ThemeManager 的主题切换事件，
/// 动态重建语法高亮定义并注册到 AvalonEdit HighlightingManager。
/// </summary>
public static class EditorThemeManager
{
    private static bool _initialized;

    /// <summary>
    /// 初始化主题监听，应用当前主题的高亮定义。
    /// 应在应用程序启动时调用一次。
    /// </summary>
    public static void Initialize()
    {
        if (_initialized) return;

        // 应用当前主题
        string currentTheme = ThemeManager.GetCurrentTheme();
        ApplyTheme(currentTheme);

        // 监听主题切换
        ThemeManager.ThemeChanged += OnThemeChanged;

        _initialized = true;
    }

    /// <summary>手动应用指定主题</summary>
    public static void ApplyTheme(string theme)
    {
        // 移除旧定义
        RemoveDefinitions();

        // 构建并注册新定义
        var definition = EditorSyntaxColors.BuildDefinition(theme);
        string defName = theme == "Light"
            ? EditorSyntaxColors.HmiLightCSharpDefName
            : EditorSyntaxColors.HmiDarkCSharpDefName;

        // 注册到全局 HighlightingManager
        HighlightingManager.Instance.RegisterHighlighting(
            defName,
            new[] { ".cs" },
            definition);
    }

    /// <summary>获取当前激活的高亮定义名称</summary>
    public static string GetCurrentDefinitionName()
    {
        string theme = ThemeManager.GetCurrentTheme();
        return theme == "Light"
            ? EditorSyntaxColors.HmiLightCSharpDefName
            : EditorSyntaxColors.HmiDarkCSharpDefName;
    }

    private static void RemoveDefinitions()
    {
        // HighlightingManager 没有公开的 Remove 方法，通过反射清除缓存
        var field = typeof(ICSharpCode.AvalonEdit.Highlighting.HighlightingManager)
            .GetField("highlightingDefs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? typeof(ICSharpCode.AvalonEdit.Highlighting.HighlightingManager)
                .GetField("_highlightingDefs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        if (field?.GetValue(HighlightingManager.Instance) is System.Collections.IDictionary dict)
        {
            dict.Remove(EditorSyntaxColors.HmiDarkCSharpDefName);
            dict.Remove(EditorSyntaxColors.HmiLightCSharpDefName);
        }
    }

    private static void OnThemeChanged(string theme)
    {
        ApplyTheme(theme);
        // 通知已配置的编辑器刷新高亮
        EditorHighlightRefreshed?.Invoke(theme);
    }

    /// <summary>编辑器高亮刷新事件（主题切换时触发，编辑器需重新设置 SyntaxHighlighting）</summary>
    public static event Action<string>? EditorHighlightRefreshed;
}
