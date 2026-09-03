using System.IO;
using System.Text.Json;
using System.Windows;

namespace Hmi.Controls;

/// <summary>
/// 主题管理器：切换深色/浅色主题并持久化偏好。
/// 在 App.xaml.cs 的 OnStartup 中调用 ApplySavedTheme() 恢复上次主题。
/// </summary>
public static class ThemeManager
{
    public const string Dark = "Dark";
    public const string Light = "Light";

    private const string DarkThemePath = "pack://application:,,,/Hmi.Controls;component/Themes/DarkTheme.xaml";
    private const string LightThemePath = "pack://application:,,,/Hmi.Controls;component/Themes/LightTheme.xaml";

    private static string CurrentTheme { get; set; } = Dark;

    /// <summary>主题切换完成时触发（参数: "Dark" 或 "Light"）</summary>
    public static event Action<string>? ThemeChanged;

    /// <summary>获取当前主题名称（"Dark" 或 "Light"）</summary>
    public static string GetCurrentTheme() => CurrentTheme;

    /// <summary>切换到另一主题（Dark ↔ Light）</summary>
    public static void SwitchTheme()
    {
        string newTheme = CurrentTheme == Dark ? Light : Dark;
        ApplyTheme(newTheme);
        SaveTheme(newTheme);
    }

    /// <summary>从 JSON 配置恢复上次保存的主题</summary>
    public static void ApplySavedTheme()
    {
        var settings = LoadSettings();
        string theme = settings?.Theme ?? Dark;
        ApplyTheme(theme);
    }

    /// <summary>应用指定主题（替换 MergedDictionaries 中的 Hmi.Controls 主题字典）</summary>
    public static void ApplyTheme(string theme)
    {
        CurrentTheme = theme;
        var dicts = Application.Current.Resources.MergedDictionaries;

        // 仅移除 Hmi.Controls 的主题色字典（Dark/Light），
        // 保留共享控件样式字典 CommonControls.xaml 等其他静态字典。
        for (int i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source;
            if (src == null) continue;
            var srcPath = src.OriginalString;
            if (srcPath.Contains("Hmi.Controls;component/Themes/") &&
                (srcPath.EndsWith("DarkTheme.xaml") || srcPath.EndsWith("LightTheme.xaml")))
                dicts.RemoveAt(i);
        }

        // 添加新主题字典
        string path = theme == Light ? LightThemePath : DarkThemePath;
        dicts.Add(new ResourceDictionary { Source = new Uri(path, UriKind.Absolute) });

        // 通知订阅者主题已变更（AvalonDock 主题切换由 MainWindow 响应）
        ThemeChanged?.Invoke(theme);
    }

    private static void SaveTheme(string theme)
    {
        var settings = new ThemeSettings { Theme = theme };
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(GetSettingsPath(), json);
    }

    private static ThemeSettings? LoadSettings()
    {
        try
        {
            string path = GetSettingsPath();
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<ThemeSettings>(json);
            }
        }
        catch { /* 文件损坏或不存在时使用默认深色主题 */ }
        return null;
    }

    private static string GetSettingsPath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HmiStudio");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "theme.json");
    }
}

/// <summary>主题设置模型</summary>
public class ThemeSettings
{
    public string Theme { get; set; } = ThemeManager.Dark;
}
