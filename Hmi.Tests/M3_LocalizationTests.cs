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

    // ─── Project.Languages 集成 ───

    [Fact]
    public void Project_DefaultLanguage_Property()
    {
        var project = new Project { Name = "Test" };
        Assert.Equal("zh", project.DefaultLanguage);

        project.DefaultLanguage = "en";
        Assert.Equal("en", project.DefaultLanguage);
    }

    [Fact]
    public void Project_Languages_Dictionary()
    {
        var project = new Project { Name = "Test" };
        project.Languages = new Dictionary<string, string>
        {
            ["zh"] = "{\"key\":\"值\"}",
            ["en"] = "{\"key\":\"Value\"}"
        };

        Assert.Equal(2, project.Languages.Count);
        Assert.True(project.Languages.ContainsKey("zh"));
        Assert.True(project.Languages.ContainsKey("en"));
    }
}
