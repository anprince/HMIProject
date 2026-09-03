using System;
using System.Collections.Generic;
using System.Linq;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>本地化服务实现——包装 IResourceManager</summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly IResourceManager _resources;

    public LocalizationService(IResourceManager resources)
    {
        _resources = resources;
        _resources.LanguageChanged += _ => LanguageChanged?.Invoke();
    }

    public string CurrentLanguage => _resources.CurrentLanguage;

    public event Action? LanguageChanged;

    public void Initialize(Dictionary<string, string>? languages)
    {
        if (languages == null || languages.Count == 0) return;

        _resources.Clear();

        foreach (var (langCode, jsonContent) in languages)
        {
            if (!string.IsNullOrEmpty(jsonContent))
                _resources.Load(langCode, jsonContent);
        }

        // 如果加载了语言包，保持第一个语言作为当前语言
        var available = _resources.GetAvailableLanguages().ToList();
        if (available.Count > 0 && !available.Contains(_resources.CurrentLanguage))
        {
            _resources.SetLanguage(available[0]);
        }
    }

    public void SetLanguage(string lang)
    {
        _resources.SetLanguage(lang);
    }

    public string GetString(string key, string? fallback = null)
    {
        // 支持 @lang:key 格式
        if (key.StartsWith("@lang:"))
        {
            var realKey = key[6..];
            return _resources.Get(realKey, fallback ?? realKey);
        }
        return _resources.Get(key, fallback ?? key);
    }

    public IEnumerable<string> GetLanguages() => _resources.GetAvailableLanguages();

    public void SetEntry(string lang, string key, string value)
    {
        _resources.Set(lang, key, value);
    }

    public Dictionary<string, string> Export(string lang) => _resources.Export(lang);

    public IEnumerable<string> GetAllKeys()
    {
        var allKeys = new HashSet<string>();
        foreach (var lang in _resources.GetAvailableLanguages())
        {
            foreach (var key in _resources.GetAllKeys(lang))
                allKeys.Add(key);
        }
        return allKeys;
    }
}
