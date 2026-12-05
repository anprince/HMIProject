using System.Threading;
using System.Windows.Media;
using Hmi.Controls;

namespace Hmi.Tests;

/// <summary>
/// <see cref="FontAwesomeFonts"/> 字体入口回归测试。
/// <para>
/// 守护的核心事实：嵌入的 FA7 OTF 必须能在<b>任意宿主</b>被解析出来（含无 <c>Application</c> 的测试/无头进程），
/// 且字形数与字体文件实际 cmap 一致。历史缺陷正是这条链路静默失败——单参 <c>FontFamily(pack URI)</c>
/// 不按 URI 解析、回退 Arial，图标于是渲染成空心豆腐框。
/// </para>
/// WPF 字体 API 在 STA 线程上验证（与渲染路径保持一致）。
/// </summary>
public class FontAwesomeFontsTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    /// <summary>
    /// 三套字体都必须从嵌入的 OTF 解析成功。
    /// </summary>
    /// <remarks>
    /// 字形数只做下限守卫，不再按样式钉死具体数字（旧写法 3200/1600/1800 是离线解析 cmap 的实测值，
    /// 字体包一升级那几个数字就过期，与要守的"字体有没有加载成功"无关）。
    /// 「加载失败 → 回退系统字体」由族名断言拦住：回退后拿不到 "Font Awesome" 族名。
    /// </remarks>
    [Theory]
    [InlineData(FaFontStyle.Solid)]
    [InlineData(FaFontStyle.Regular)]
    [InlineData(FaFontStyle.Brands)]
    public void FontFamily_EachStyle_ResolvesFromEmbeddedFile(FaFontStyle style)
    {
        RunInSta(() =>
        {
            Assert.Null(FontAwesomeFonts.LoadError);

            var family = FontAwesomeFonts.Get(style);
            var names = string.Join("/", family.FamilyNames.Values);
            Assert.Contains("Font Awesome", names);

            var count = FontAwesomeFonts.GlyphCount(style);
            Assert.True(count >= MinGlyphs,
                $"{style} 字体只解析出 {count} 个字形（期望 ≥ {MinGlyphs}）——字体未正确加载时会回退系统字体（族名 {names}）。");

            // 同一实例必须被缓存复用（渲染热路径不能每次重建字体对象）
            Assert.Same(family, FontAwesomeFonts.Get(style));
        });
    }

    /// <summary>任何真实的 FA7 字体文件都有数千个字形：低于该值说明解析到的是残缺/替代字体。</summary>
    private const int MinGlyphs = 1_000;

    /// <summary>
    /// 三套样式是三个不同的字体文件，字形表不能撞在一起——撞了说明某个样式被解析到了同一文件
    /// （旧写法按样式写死数字能发现，但字体一升级就误报；这里改成相对关系，升级不影响）。
    /// </summary>
    [Fact]
    public void GlyphCounts_AreDistinctPerStyle()
    {
        RunInSta(() =>
        {
            var counts = Enum.GetValues<FaFontStyle>().Select(FontAwesomeFonts.GlyphCount).ToList();

            Assert.Equal(3, counts.Count);
            Assert.Equal(counts.Count, counts.Distinct().Count());
        });
    }

    /// <summary>常用内置常量在 Solid 字体中必须真实存在（工具箱默认字体就是 Solid）。</summary>
    [Theory]
    [InlineData(nameof(IconGlyph.Image))]
    [InlineData(nameof(IconGlyph.Circle))]
    [InlineData(nameof(IconGlyph.Play))]
    [InlineData(nameof(IconGlyph.Gear))]
    [InlineData(nameof(IconGlyph.WindowMinimize))]
    public void HasGlyph_CommonConstants_ExistInSolid(string constantName)
    {
        RunInSta(() =>
        {
            var field = typeof(IconGlyph).GetField(constantName);
            Assert.NotNull(field);
            var glyph = (string)field!.GetValue(null)!;

            Assert.True(FontAwesomeFonts.HasGlyph(FaFontStyle.Solid, glyph),
                $"IconGlyph.{constantName}（U+{(int)glyph[0]:X4}）在 Solid 字体中不存在，工具箱/默认图标会渲染成豆腐块。");
        });
    }

    /// <summary>「图标字形」既接受单个码点字符，也接受图标名（属性说明承诺两种写法）。</summary>
    [Fact]
    public void Resolve_AcceptsCodepointOrIconName()
    {
        Assert.Equal(IconGlyph.Image, FontAwesomeFonts.Resolve(IconGlyph.Image));
        Assert.Equal(IconGlyph.Image, FontAwesomeFonts.Resolve("Image"));
        Assert.Equal(IconGlyph.Image, FontAwesomeFonts.Resolve("image"));
        Assert.Null(FontAwesomeFonts.Resolve(""));
        Assert.Null(FontAwesomeFonts.Resolve(null));
        Assert.Null(FontAwesomeFonts.Resolve("不存在的图标名"));
    }

    /// <summary>字形可用样式查询：能找到可用样式，且返回的样式确实包含该字形。</summary>
    [Fact]
    public void FirstStyleWith_ReturnsStyleThatContainsGlyph()
    {
        RunInSta(() =>
        {
            var style = FontAwesomeFonts.FirstStyleWith(IconGlyph.Image);
            Assert.NotNull(style);
            Assert.True(FontAwesomeFonts.HasGlyph(style!.Value, IconGlyph.Image));

            var styles = FontAwesomeFonts.StylesWith(IconGlyph.Image);
            Assert.Contains(style.Value, styles);

            Assert.Null(FontAwesomeFonts.FirstStyleWith(null));
            Assert.Empty(FontAwesomeFonts.StylesWith("不存在的图标"));
        });
    }

    /// <summary>样式回退语义：Solid 专属字形切到 Regular 时应能被识别为不可用（供渲染器与下拉框回退）。</summary>
    [Fact]
    public void HasGlyph_SolidOnlyGlyph_IsUnavailableInRegular()
    {
        RunInSta(() =>
        {
            // Gear(U+F013) 实测只存在于 Solid 字体
            Assert.True(FontAwesomeFonts.HasGlyph(FaFontStyle.Solid, IconGlyph.Gear));
            Assert.False(FontAwesomeFonts.HasGlyph(FaFontStyle.Regular, IconGlyph.Gear));

            // 声明为 Regular 但字形只在 Solid → 回退结果必须是 Solid
            Assert.Equal(FaFontStyle.Solid, FontAwesomeFonts.FirstStyleWith(IconGlyph.Gear));
        });
    }
}
