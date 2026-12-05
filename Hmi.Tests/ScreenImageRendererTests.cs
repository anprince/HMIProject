using Hmi.Automation;
using Hmi.Automation.Dto;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

public class ScreenImageRendererTests
{
    private static Screen SampleScreen()
    {
        var screen = new Screen { Name = "S1", Width = 200, Height = 100, BackgroundColor = ColorArgb.White };
        screen.Widgets.Add(new RectangleWidget
        {
            Name = "块", X = 10, Y = 10, Width = 80, Height = 40, BackgroundColor = ColorArgb.Red
        });
        screen.Widgets.Add(new TextLabelWidget { Name = "标题", Text = "RENDER", X = 10, Y = 60, FontSize = 16 });
        return screen;
    }

    [Fact]
    public void RenderToPng_WritesFileWithExpectedPixelSize()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_render_{Guid.NewGuid():N}.png");
        try
        {
            RenderResultDto result = ScreenImageRenderer.RenderToPng(SampleScreen(), outPath);

            Assert.True(File.Exists(result.Path));
            Assert.Equal(200, result.Width);
            Assert.Equal(100, result.Height);
            // 空白 PNG 只有几百字节；有实际内容的截图应显著更大
            Assert.True(new FileInfo(result.Path).Length > 1000,
                $"PNG 只有 {new FileInfo(result.Path).Length} 字节，疑似空白渲染");
        }
        finally { if (File.Exists(outPath)) File.Delete(outPath); }
    }

    [Fact]
    public void RenderToPng_Scale2_DoublesPixelSize()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_render_{Guid.NewGuid():N}.png");
        try
        {
            var result = ScreenImageRenderer.RenderToPng(SampleScreen(), outPath, scale: 2.0);

            Assert.Equal(400, result.Width);
            Assert.Equal(200, result.Height);
        }
        finally { if (File.Exists(outPath)) File.Delete(outPath); }
    }

    [Fact]
    public void RenderToPng_CreatesMissingOutputDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hmi_render_dir_{Guid.NewGuid():N}", "nested");
        var outPath = Path.Combine(dir, "shot.png");
        try
        {
            ScreenImageRenderer.RenderToPng(SampleScreen(), outPath);
            Assert.True(File.Exists(outPath));
        }
        finally
        {
            var root = Directory.GetParent(dir)!.FullName;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void RenderToPng_InvalidScale_Throws()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"hmi_render_{Guid.NewGuid():N}.png");
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenImageRenderer.RenderToPng(SampleScreen(), outPath, 0));
        Assert.Throws<ArgumentException>(() => ScreenImageRenderer.RenderToPng(SampleScreen(), "  "));
    }

    // ─── 预览用文本解析器（@lang:key → 当前语言文字）───

    [Fact]
    public void BuildTextResolver_NoProjectLanguages_UsesBuiltInPack()
    {
        // 工程没有语言表（探测工程就是这种）：用内建中英包，而不是把键名画出来
        var resolve = ScreenImageRenderer.BuildTextResolver(new Project());

        Assert.Equal("无报警", resolve("@lang:no_alarm"));
    }

    [Fact]
    public void BuildTextResolver_ProjectTableOverridesBuiltIn_AndMissingKeysStillResolve()
    {
        // 内建词条打底 + 工程语言表覆盖：工程表只写了一部分键时，
        // 其余键（老工程里没有的 history_* 等）仍必须解析成文案，而不是把键名画到图上
        var project = new Project();
        project.Languages["zh"] = "{\"no_alarm\":\"设备正常\"}";

        var resolve = ScreenImageRenderer.BuildTextResolver(project);

        Assert.Equal("设备正常", resolve("@lang:no_alarm"));        // 工程表覆盖生效
        Assert.Equal("报警", resolve("@lang:alarm_title"));         // 未覆盖的键回落内建
        Assert.Equal("无历史记录", resolve("@lang:history_empty"));  // 老工程缺的新键也能解析
    }

    [Fact]
    public void BuildTextResolver_LeavesPlainTextUntouched()
    {
        var resolve = ScreenImageRenderer.BuildTextResolver(new Project());

        Assert.Equal("启动按钮", resolve("启动按钮"));
    }

    [Fact]
    public void BuildTextResolver_UsesProjectDefaultLanguage()
    {
        var project = new Project { DefaultLanguage = "en" };
        project.Languages["en"] = "{\"no_alarm\":\"No Alarm\"}";
        project.Languages["zh"] = "{\"no_alarm\":\"无报警\"}";

        var resolve = ScreenImageRenderer.BuildTextResolver(project);

        Assert.Equal("No Alarm", resolve("@lang:no_alarm"));
    }

    [Fact]
    public void BuildTextResolver_ExplicitLanguageOverridesDefault()
    {
        var project = new Project { DefaultLanguage = "zh" };
        project.Languages["en"] = "{\"no_alarm\":\"No Alarm\"}";
        project.Languages["zh"] = "{\"no_alarm\":\"无报警\"}";

        var resolve = ScreenImageRenderer.BuildTextResolver(project, "en");

        Assert.Equal("No Alarm", resolve("@lang:no_alarm"));
    }

    [Fact]
    public void BuildTextResolver_EmptyTranslation_FallsBackToDefaultLanguage()
    {
        // 批量生成只写默认语言原文，其它语言是空条目：出图/预览必须回退默认语言，不能画成空白
        var project = new Project { DefaultLanguage = "zh" };
        project.Languages["zh"] = "{\"主画面.Title.Text\":\"标题\"}";
        project.Languages["en"] = "{\"主画面.Title.Text\":\"\"}";

        var resolve = ScreenImageRenderer.BuildTextResolver(project, "en");

        Assert.Equal("标题", resolve("主画面.Title.Text"));
        Assert.Equal("missing.key", resolve("missing.key"));   // 哪儿都没有 → 返回 Key，渲染层再回退控件原文
    }

    [Fact]
    public void BuildTextResolver_UnknownLanguage_FallsBackToDefault()
    {
        var project = new Project { DefaultLanguage = "zh" };
        project.Languages["zh"] = "{\"no_alarm\":\"设备正常\"}";

        var resolve = ScreenImageRenderer.BuildTextResolver(project, "xx");

        Assert.Equal("设备正常", resolve("@lang:no_alarm"));
    }
}
