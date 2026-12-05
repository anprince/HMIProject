using System.Collections.Concurrent;
using System.Text.Json;

namespace Hmi.Core;

/// <summary>多语言资源管理器——JSON key-value，线程安全</summary>
public sealed class ResourceManager : IResourceManager
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _languages = new();
    private string _currentLang = "zh";

    public string CurrentLanguage => _currentLang;

    /// <summary>语言切换事件（新语言代码）</summary>
    public event System.Action<string>? LanguageChanged;

    public void Load(string lang, string jsonContent)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonContent)
                   ?? new Dictionary<string, string>();
        _languages[lang] = new ConcurrentDictionary<string, string>(dict);
    }

    public void LoadFile(string lang, string filePath)
    {
        if (File.Exists(filePath))
            Load(lang, File.ReadAllText(filePath));
    }

    public void SetLanguage(string lang)
    {
        if (_currentLang == lang) return;
        _currentLang = lang;
        LanguageChanged?.Invoke(lang);
    }

    public string Get(string key, string? fallback = null)
    {
        if (_languages.TryGetValue(_currentLang, out var dict) && dict.TryGetValue(key, out var value))
            return value;
        return fallback ?? key;
    }

    public bool TryGet(string lang, string key, out string value)
    {
        if (_languages.TryGetValue(lang, out var dict) && dict.TryGetValue(key, out var raw))
        {
            value = raw;
            return true;
        }

        value = "";
        return false;
    }

    public void Set(string lang, string key, string value)
    {
        var dict = _languages.GetOrAdd(lang, _ => new ConcurrentDictionary<string, string>());
        dict[key] = value;
    }

    public IEnumerable<string> GetAllKeys(string lang)
    {
        if (_languages.TryGetValue(lang, out var dict))
            return dict.Keys;
        return Array.Empty<string>();
    }

    public IEnumerable<string> GetAvailableLanguages() => _languages.Keys;

    public Dictionary<string, string> Export(string lang)
    {
        if (_languages.TryGetValue(lang, out var dict))
            return new Dictionary<string, string>(dict);
        return new Dictionary<string, string>();
    }

    public void Clear()
    {
        _languages.Clear();
    }
}
