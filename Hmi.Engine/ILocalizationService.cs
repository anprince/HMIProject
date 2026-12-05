using System;
using System.Collections.Generic;
using Hmi.Core;

namespace Hmi.Engine;

/// <summary>本地化服务接口——包裹 IResourceManager，提供 UI 刷新订阅</summary>
public interface ILocalizationService
{
    /// <summary>当前语言代码</summary>
    string CurrentLanguage { get; }

    /// <summary>
    /// 初始化：从 Project.Languages 加载语言包。
    /// </summary>
    /// <param name="languages">语言代码 → JSON 词条表。</param>
    /// <param name="fallbackLanguage">
    /// 缺词条/空译文时的回退语种（通常传工程 DefaultLanguage）；空则回退到第一张语言表。
    /// </param>
    void Initialize(Dictionary<string, string>? languages, string? fallbackLanguage = null);

    /// <summary>切换语言</summary>
    void SetLanguage(string lang);

    /// <summary>获取翻译文本（@lang:key 格式解析）</summary>
    string GetString(string key, string? fallback = null);

    /// <summary>获取已加载的所有语言列表</summary>
    IEnumerable<string> GetLanguages();

    /// <summary>添加或更新翻译条目</summary>
    void SetEntry(string lang, string key, string value);

    /// <summary>获取某个语言的所有翻译（用于编辑）</summary>
    Dictionary<string, string> Export(string lang);

    /// <summary>获取所有语言的所有键的并集</summary>
    IEnumerable<string> GetAllKeys();

    /// <summary>订阅语言切换事件（用于 UI 刷新）</summary>
    event Action? LanguageChanged;
}
