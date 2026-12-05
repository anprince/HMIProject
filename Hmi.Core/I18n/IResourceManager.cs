using System.Collections.Generic;

namespace Hmi.Core;

/// <summary>多语言资源管理器接口——支持加载/切换/查询</summary>
public interface IResourceManager
{
    /// <summary>当前语言代码（如 "zh", "en", "ja"）</summary>
    string CurrentLanguage { get; }

    /// <summary>切换语言时触发，参数为新语言代码</summary>
    event System.Action<string>? LanguageChanged;

    /// <summary>从 JSON 字符串加载语言包（key→value）</summary>
    void Load(string lang, string jsonContent);

    /// <summary>从文件加载语言包</summary>
    void LoadFile(string lang, string filePath);

    /// <summary>切换当前语言</summary>
    void SetLanguage(string lang);

    /// <summary>获取指定 key 的翻译文本，fallback 默认返回 key 本身</summary>
    string Get(string key, string? fallback = null);

    /// <summary>
    /// 尝试取指定语言下某个 key 的原始译文（不做任何回退）。
    /// 用于"当前语言缺词条/译文为空 → 回退默认语言"的链路，需要区分"缺失"与"值为空"。
    /// </summary>
    bool TryGet(string lang, string key, out string value);

    /// <summary>添加或更新单个翻译条目</summary>
    void Set(string lang, string key, string value);

    /// <summary>获取某个语言的所有键</summary>
    IEnumerable<string> GetAllKeys(string lang);

    /// <summary>获取已加载的语言列表</summary>
    IEnumerable<string> GetAvailableLanguages();

    /// <summary>导出某个语言的所有翻译为 key-value 字典副本</summary>
    Dictionary<string, string> Export(string lang);

    /// <summary>清空已加载的语言（用于重新加载）</summary>
    void Clear();
}
