using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

public class M3_LocalizationTests
{
    // ─── ResourceManager 核心功能 ───

    [Fact]
    public void ResourceManager_LoadAndRetrieve()
    {
        var rm = new ResourceManager();
        rm.Load("zh", "{\"title\":\"你好\",\"ok\":\"确定\"}");
        rm.Load("en", "{\"title\":\"Hello\",\"ok\":\"OK\"}");

        Assert.Equal("你好", rm.Get("title"));
        rm.SetLanguage("en");
        Assert.Equal("Hello", rm.Get("title"));
    }

    [Fact]
    public void ResourceManager_FallbackReturnsKey()
    {
        var rm = new ResourceManager();
        rm.Load("zh", "{}");
        Assert.Equal("missing", rm.Get("missing"));
        Assert.Equal("custom", rm.Get("missing", "custom"));
    }

    [Fact]
    public void ResourceManager_LanguageChangedEvent()
    {
        var rm = new ResourceManager();
        rm.Load("zh", "{}");
        rm.Load("en", "{}");

        string? received = null;
        rm.LanguageChanged += lang => received = lang;

        rm.SetLanguage("en");
        Assert.Equal("en", received);
    }

    // ─── ILocalizationService ───

    [Fact]
    public void LocalizationService_Initialize_LoadsLanguages()
    {
        var rm = new ResourceManager();
        var svc = new LocalizationService(rm);

        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"title\":\"主机监控\"}",
            ["en"] = "{\"title\":\"HMI Monitor\"}"
        });

        var langs = svc.GetLanguages().ToList();
        Assert.Contains("zh", langs);
        Assert.Contains("en", langs);
        Assert.Equal("主机监控", svc.GetString("title"));
    }

    [Fact]
    public void LocalizationService_SwitchLanguage()
    {
        var rm = new ResourceManager();
        var svc = new LocalizationService(rm);

        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"alarm\":\"报警\"}",
            ["en"] = "{\"alarm\":\"Alarm\"}"
        });

        Assert.Equal("报警", svc.GetString("alarm"));
        svc.SetLanguage("en");
        Assert.Equal("Alarm", svc.GetString("alarm"));
    }

    [Fact]
    public void LocalizationService_LanguageChangedEvent()
    {
        var rm = new ResourceManager();
        var svc = new LocalizationService(rm);

        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{}",
            ["en"] = "{}"
        });

        bool fired = false;
        svc.LanguageChanged += () => fired = true;
        svc.SetLanguage("en");
        Assert.True(fired);
    }

    [Fact]
    public void LocalizationService_AtLangPrefix_Works()
    {
        var rm = new ResourceManager();
        var svc = new LocalizationService(rm);

        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"btn_start\":\"启动\"}",
        });

        Assert.Equal("启动", svc.GetString("@lang:btn_start"));
    }

    [Fact]
    public void LocalizationService_AtLangPrefix_Fallback()
    {
        var rm = new ResourceManager();
        var svc = new LocalizationService(rm);

        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{}",
        });

        Assert.Equal("missing", svc.GetString("@lang:missing"));
    }

    // ─── 缺译文回退：当前语言 → 默认语言 → 原文 ───

    [Fact]
    public void LocalizationService_MissingKey_FallsBackToDefaultLanguage()
    {
        var svc = new LocalizationService(new ResourceManager());
        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"title\":\"主机监控\"}",
            ["en"] = "{}",   // 批量生成只写默认语言原文，其它语言是空表/空条目
        }, fallbackLanguage: "zh");

        svc.SetLanguage("en");

        Assert.Equal("主机监控", svc.GetString("title"));
    }

    [Fact]
    public void LocalizationService_EmptyTranslation_FallsBackToDefaultLanguage()
    {
        var svc = new LocalizationService(new ResourceManager());
        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"title\":\"主机监控\"}",
            ["en"] = "{\"title\":\"\"}",   // 空条目 = 待翻译
        }, fallbackLanguage: "zh");

        svc.SetLanguage("en");

        Assert.Equal("主机监控", svc.GetString("title"));
    }

    [Fact]
    public void LocalizationService_NoFallbackLanguage_UsesFirstLanguageTable()
    {
        var svc = new LocalizationService(new ResourceManager());
        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{\"title\":\"主机监控\",\"only_zh\":\"仅中文\"}",
            ["en"] = "{\"title\":\"HMI Monitor\"}",
        });

        svc.SetLanguage("en");

        // en 有译文时用 en；缺的键回退到第一张表（zh）
        Assert.Equal("HMI Monitor", svc.GetString("title"));
        Assert.Equal("仅中文", svc.GetString("only_zh"));
    }

    [Fact]
    public void LocalizationService_MissingEverywhere_ReturnsKeyOrFallback()
    {
        var svc = new LocalizationService(new ResourceManager());
        svc.Initialize(new Dictionary<string, string>
        {
            ["zh"] = "{}",
            ["en"] = "{}",
        }, fallbackLanguage: "zh");

        svc.SetLanguage("en");

        Assert.Equal("missing", svc.GetString("missing"));
        Assert.Equal("原文", svc.GetString("missing", "原文"));
        Assert.Equal("原文", svc.GetString("@lang:missing", "原文"));
    }

    // ─── Project.Languages 集成 ───

    [Fact]
    public void Project_DefaultLanguage_DefaultsToChinese()
    {
        Assert.Equal("zh", new Project { Name = "Test" }.DefaultLanguage);
    }

    // ─── 启动语种选择规则：上次选择 → 工程默认 → 第一个可用 ───

    [Fact]
    public void LanguageResolver_PrefersLastLanguage()
        => Assert.Equal("vi", LanguageResolver.Resolve(new[] { "zh", "en", "vi" }, "vi", "en"));

    [Fact]
    public void LanguageResolver_FallsBackToDefault_WhenLastNotAvailable()
        => Assert.Equal("en", LanguageResolver.Resolve(new[] { "zh", "en" }, "vi", "en"));

    [Fact]
    public void LanguageResolver_FallsBackToFirst_WhenNothingMatches()
        => Assert.Equal("zh", LanguageResolver.Resolve(new[] { "zh", "en" }, null, null));

    [Fact]
    public void LanguageResolver_NoLanguages_ReturnsNull()
        => Assert.Null(LanguageResolver.Resolve(Array.Empty<string>(), "zh", "zh"));
}
