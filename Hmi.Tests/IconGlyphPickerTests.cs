using System.Reflection;
using System.Threading;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 属性面板「图标字形」选择器与联动校正的回归测试。
/// <para>
/// 守护两点：① 下拉项自带字形预览与样式可用性徽标（选之前就知道能不能画出来）；
/// ② 选中当前字体样式缺失的字形时，模型里的 IconFont 会被自动校正到可用样式，
/// 杜绝「选了图标却画不出」这种只有看图才能发现的失败形态。
/// </para>
/// </summary>
public class IconGlyphPickerTests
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

    /// <summary>样式徽标必须如实反映三套字体的覆盖情况（S=Solid / R=Regular / B=Brands，· 表示缺失）。</summary>
    [Theory]
    [InlineData(nameof(IconGlyph.Play), "S··")]          // 实测仅 Solid 有
    [InlineData(nameof(IconGlyph.Gear), "S··")]          // 实测仅 Solid 有
    [InlineData(nameof(IconGlyph.Image), "SR·")]         // 实测 Solid + Regular 有
    [InlineData(nameof(IconGlyph.Circle), "SR·")]
    public void IconGlyphItem_StylesBadge_ReflectsFontCoverage(string constantName, string expected)
    {
        RunInSta(() =>
        {
            var glyph = (string)typeof(IconGlyph).GetField(constantName)!.GetValue(null)!;
            var item = new IconGlyphItem(constantName, glyph);

            Assert.Equal(expected, item.StylesBadge);
        });
    }

    /// <summary>下拉预览字体必须是随包的 FA 字体（且是存在该字形的样式），否则预览本身就是豆腐块。</summary>
    [Fact]
    public void IconGlyphItem_PreviewFont_IsFontAwesome()
    {
        RunInSta(() =>
        {
            // Play 仅 Solid 有 → 预览字体应解析到 Solid
            var solidOnly = new IconGlyphItem(nameof(IconGlyph.Play), IconGlyph.Play);
            Assert.Contains("Font Awesome", string.Join("/", solidOnly.PreviewFont.FamilyNames.Values));

            // Image 在 Solid/Regular 都有 → 预览取首个可用样式（Solid）
            var multi = new IconGlyphItem(nameof(IconGlyph.Image), IconGlyph.Image);
            Assert.Same(FontAwesomeFonts.Get(FaFontStyle.Solid), multi.PreviewFont);
        });
    }

    /// <summary>选中只在 Solid 存在的字形时，Regular 应被自动校正为 Solid（模型收敛到可渲染状态）。</summary>
    [Fact]
    public void PropertyItem_SettingSolidOnlyGlyph_SwitchesIconFontToUsableStyle()
    {
        RunInSta(() =>
        {
            var widget = new ImageWidget { SourceType = ImageSourceType.Icon, IconFont = FaFontStyle.Regular };
            var item = new PropertyItem(typeof(ImageWidget).GetProperty(nameof(ImageWidget.IconGlyph))!, widget);

            item.Value = nameof(IconGlyph.Play);

            Assert.Equal(nameof(IconGlyph.Play), widget.IconGlyph);
            Assert.Equal(FaFontStyle.Solid, widget.IconFont);
        });
    }

    /// <summary>字形在当前样式里本来就能画出来时，不得擅自改动 IconFont。</summary>
    [Fact]
    public void PropertyItem_SettingGlyphAvailableInCurrentStyle_KeepsIconFont()
    {
        RunInSta(() =>
        {
            var widget = new ImageWidget { SourceType = ImageSourceType.Icon, IconFont = FaFontStyle.Regular };
            var item = new PropertyItem(typeof(ImageWidget).GetProperty(nameof(ImageWidget.IconGlyph))!, widget);

            item.Value = nameof(IconGlyph.Image);   // Image 在 Regular 中存在

            Assert.Equal(FaFontStyle.Regular, widget.IconFont);
        });
    }

    /// <summary>图标字形属性以外的写入不受联动影响（避免误伤其它属性）。</summary>
    [Fact]
    public void PropertyItem_OtherProperty_DoesNotTouchIconFont()
    {
        RunInSta(() =>
        {
            var widget = new ImageWidget { SourceType = ImageSourceType.Icon, IconFont = FaFontStyle.Regular };
            var item = new PropertyItem(typeof(ImageWidget).GetProperty(nameof(ImageWidget.Name))!, widget);

            item.Value = "播放图标";

            Assert.Equal(FaFontStyle.Regular, widget.IconFont);
            Assert.Equal("播放图标", widget.Name);
        });
    }
}
