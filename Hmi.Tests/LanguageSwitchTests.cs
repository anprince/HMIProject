using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 运行端 MCP `set_language` 的语言匹配规则：去首尾空白、忽略大小写、
/// 命中后返回语言清单里的原始写法（规范大小写），不抛异常。
/// </summary>
public class LanguageSwitchTests
{
    private static readonly string[] Available = { "en", "zh" };

    [Fact]
    public void TryMatch_Exact_ReturnsCanonicalValue()
    {
        var ok = LanguageResolver.TryMatch(Available, "zh", out var applied);

        Assert.True(ok);
        Assert.Equal("zh", applied);
    }

    [Theory]
    [InlineData("EN")]
    [InlineData(" en ")]
    [InlineData("\tEn\n")]
    public void TryMatch_IgnoresCaseAndSurroundingWhitespace(string requested)
    {
        var ok = LanguageResolver.TryMatch(Available, requested, out var applied);

        Assert.True(ok);
        Assert.Equal("en", applied);
    }

    [Theory]
    [InlineData("xx")]
    [InlineData("zh-CN")]
    public void TryMatch_Unknown_ReturnsFalse(string requested)
    {
        var ok = LanguageResolver.TryMatch(Available, requested, out var applied);

        Assert.False(ok);
        Assert.Equal("", applied);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryMatch_Empty_ReturnsFalse(string? requested)
    {
        var ok = LanguageResolver.TryMatch(Available, requested, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryMatch_NoAvailableLanguages_ReturnsFalse()
    {
        var ok = LanguageResolver.TryMatch(Array.Empty<string>(), "en", out _);

        Assert.False(ok);
    }
}
