using Hmi.Engine;
using Hmi.Runtime.Views;

namespace Hmi.Tests;

/// <summary>
/// 语言下拉刷新的回归测试：重建 ItemsSource 不能让语种被“旧选中项”改回去。
/// <para>
/// 实测缺陷（2026-12-01，真机验证时发现）：启动默认 en → 调用 RefreshList 重建列表 →
/// ComboBox 记住的旧 SelectedItem（构造期是 zh）在新列表里重新出现，补发一次 SelectionChanged，
/// 把界面语种又切回 zh。表现是"工程默认英文，运行端却显示中文"。
/// </para>
/// </summary>
public class LanguageSelectorTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }

    private sealed class FakeLocalization : ILocalizationService
    {
        public string CurrentLanguage { get; private set; } = "zh";
        public List<string> Languages { get; } = new();
        public int SetLanguageCalls { get; private set; }

        public event Action? LanguageChanged;

        public void Initialize(Dictionary<string, string>? languages, string? fallbackLanguage = null)
        {
            Languages.Clear();
            if (languages != null) Languages.AddRange(languages.Keys);
        }

        public void SetLanguage(string lang)
        {
            if (lang == CurrentLanguage) return;
            CurrentLanguage = lang;
            SetLanguageCalls++;
            LanguageChanged?.Invoke();
        }

        public string GetString(string key, string? fallback = null) => fallback ?? key;
        public IEnumerable<string> GetLanguages() => Languages;
        public void SetEntry(string lang, string key, string value) { }
        public Dictionary<string, string> Export(string lang) => new();
        public IEnumerable<string> GetAllKeys() => Array.Empty<string>();
    }

    [Fact]
    public void RefreshList_DoesNotSwitchLanguage()
    {
        RunInSta(() =>
        {
            var localizer = new FakeLocalization();

            // 构造期：词条还没加载，列表为空（与运行端启动顺序一致）
            localizer.Initialize(null);
            var selector = new LanguageSelector(localizer);

            // 工程加载后：列表就绪，语言已由 ApplyStartupLanguage 设为 en
            localizer.Initialize(new Dictionary<string, string> { ["en"] = "{}", ["zh"] = "{}" });
            localizer.SetLanguage("en");
            var callsBefore = localizer.SetLanguageCalls;

            selector.RefreshList();

            Assert.Equal("en", localizer.CurrentLanguage);
            Assert.Equal(callsBefore, localizer.SetLanguageCalls);
        });
    }
}
