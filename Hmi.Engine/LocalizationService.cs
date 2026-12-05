using System;
using System.Collections.Generic;
using System.Linq;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>本地化服务实现——包装 IResourceManager</summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly IResourceManager _resources;

    /// <summary>缺词条/空译文时回退的语种（工程默认语言或第一张语言表）。</summary>
    private string? _fallbackLanguage;

    public LocalizationService(IResourceManager resources)
    {
        _resources = resources;
        _resources.LanguageChanged += _ => LanguageChanged?.Invoke();
    }

    public string CurrentLanguage => _resources.CurrentLanguage;

    public event Action? LanguageChanged;

    public void Initialize(Dictionary<string, string>? languages, string? fallbackLanguage = null)
    {
        if (languages == null || languages.Count == 0) return;

        _resources.Clear();

        foreach (var (langCode, jsonContent) in languages)
        {
            if (!string.IsNullOrEmpty(jsonContent))
                _resources.Load(langCode, jsonContent);
        }

        // 字典顺序即工程声明顺序；ConcurrentDictionary 的键枚举顺序不可依赖，这里以传入表为准
        var loaded = _resources.GetAvailableLanguages().ToHashSet(StringComparer.Ordinal);
        var ordered = languages.Keys.Where(loaded.Contains).ToList();

        _fallbackLanguage = string.IsNullOrWhiteSpace(fallbackLanguage)
            ? ordered.FirstOrDefault()
            : fallbackLanguage;

        // 如果加载了语言包，保持第一个语言作为当前语言
        if (ordered.Count > 0 && !loaded.Contains(_resources.CurrentLanguage))
            _resources.SetLanguage(ordered[0]);
    }

    public void SetLanguage(string lang)
    {
        _resources.SetLanguage(lang);
    }

    public string GetString(string key, string? fallback = null)
    {
        // 支持 @lang:key 格式
        var realKey = key.StartsWith("@lang:", StringComparison.Ordinal) ? key[6..] : key;

        // 当前语言 → 回退语种（默认语言/第一种语言）→ 控件原文（由调用方用 fallback 传入）
        if (TryResolve(realKey, out var value)) return value;
        return fallback ?? realKey;
    }

    /// <summary>按"当前语言 → 回退语种"取非空译文；空译文与缺失同义（都算未翻译）。</summary>
    private bool TryResolve(string key, out string value)
    {
        if (TryResolveIn(_resources.CurrentLanguage, key, out value)) return true;

        if (_fallbackLanguage is { Length: > 0 } fallback
            && !string.Equals(fallback, _resources.CurrentLanguage, StringComparison.OrdinalIgnoreCase)
            && TryResolveIn(fallback, key, out value))
        {
            return true;
        }

        value = "";
        return false;
    }

    private bool TryResolveIn(string lang, string key, out string value)
    {
        value = "";
        if (!_resources.TryGet(lang, key, out var raw)) return false;
        if (string.IsNullOrEmpty(raw)) return false;
        value = raw;
        return true;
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

/// <summary>界面语种选择规则——运行端启动时"上次选择 → 工程默认 → 第一个可用"。</summary>
public static class LanguageResolver
{
    /// <summary>
    /// 解析启动语种；无可用语言时返回 null。
    /// </summary>
    /// <param name="available">已加载的语言代码。</param>
    /// <param name="lastLanguage">运行端上次选择的语种（随 .hproj 保存）。</param>
    /// <param name="defaultLanguage">工程默认语种（Studio 里设置）。</param>
    public static string? Resolve(IReadOnlyList<string> available, string? lastLanguage, string? defaultLanguage)
    {
        if (available == null || available.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(lastLanguage) && available.Contains(lastLanguage))
            return lastLanguage;

        if (!string.IsNullOrWhiteSpace(defaultLanguage) && available.Contains(defaultLanguage))
            return defaultLanguage;

        return available[0];
    }

    /// <summary>
    /// 在可用语言清单里匹配调用方传入的语言代码：去首尾空白、忽略大小写，
    /// 命中时返回清单里的原始写法（规范大小写），未命中返回 false 且 <paramref name="applied"/> 为空串。
    /// </summary>
    /// <remarks>
    /// 供运行端 MCP 的 <c>set_language</c> 使用：语言码来自配置文件/agent，大小写与空白都不可控，
    /// 但清单里的写法是权威的（渲染与下拉都按它比较）。
    /// </remarks>
    public static bool TryMatch(IReadOnlyList<string> available, string? requested, out string applied)
    {
        applied = "";
        if (available == null || available.Count == 0) return false;
        if (string.IsNullOrWhiteSpace(requested)) return false;

        var trimmed = requested.Trim();
        foreach (var lang in available)
        {
            if (!string.Equals(lang, trimmed, StringComparison.OrdinalIgnoreCase)) continue;
            applied = lang;
            return true;
        }

        return false;
    }
}
