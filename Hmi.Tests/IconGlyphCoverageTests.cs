using System.Reflection;
using System.Threading;
using Hmi.Controls;

namespace Hmi.Tests;

/// <summary>
/// 图标资源表覆盖率测试：保证「表里写着的图标」在随包字体里真的存在、且工具箱引用的名字真的解析得到。
/// <para>
/// 历史缺陷：<c>IconGlyph.ChartSimple</c>(U+F473) 与 <c>IconGlyph.DrawPolygon</c>(U+F44A) 两个码点在
/// FA7 免费字体中根本不存在（离线解析三套 OTF 的 cmap 确认），画出来是豆腐块；
/// 而「文本标签」的 IconKey <c>"Font"</c> 在 <c>IconGlyph</c> 里没有对应常量，
/// 被 <see cref="WidgetSchema.IconGlyphUnicode"/> 静默兜底成实心圆——两种都属于"看图才发现"的缺陷，
/// 这里用断言把它们钉死在 CI 里。
/// </para>
/// </summary>
public class IconGlyphCoverageTests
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

    private static IReadOnlyList<(string Name, string Glyph)> AllConstants()
    {
        var result = new List<(string, string)>();
        foreach (var field in typeof(IconGlyph).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType != typeof(string) || !field.IsLiteral) continue;
            result.Add((field.Name, (string)field.GetValue(null)!));
        }
        return result;
    }

    /// <summary>每个图标常量至少在一种 FA 字体里存在，否则工具箱/图标模式会画出豆腐块。</summary>
    [Fact]
    public void AllIconConstants_ExistInAtLeastOneFont()
    {
        RunInSta(() =>
        {
            var broken = new List<string>();
            foreach (var (name, glyph) in AllConstants())
            {
                if (glyph.Length != 1 || FontAwesomeFonts.FirstStyleWith(glyph) == null)
                    broken.Add($"{name}(U+{(glyph.Length > 0 ? (int)glyph[0] : 0):X4})");
            }

            Assert.True(broken.Count == 0,
                $"以下图标常量在三套 FA 字体中都不存在（会渲染成豆腐块）：{string.Join(", ", broken)}");
        });
    }

    /// <summary>所有工具箱图标键都必须能解析到真实常量，且在默认的 Solid 字体中存在。</summary>
    [Fact]
    public void AllSchemaIconKeys_ResolveToSolidGlyph()
    {
        RunInSta(() =>
        {
            var broken = new List<string>();
            foreach (var schema in WidgetRegistry.CreateDefault().GetAllSchemas())
            {
                var field = typeof(IconGlyph).GetField(schema.IconKey,
                    BindingFlags.Public | BindingFlags.Static);

                if (field == null || field.FieldType != typeof(string) || !field.IsLiteral)
                {
                    broken.Add($"{schema.DisplayName}({schema.Discriminator}) → IconKey=\"{schema.IconKey}\" 无对应常量");
                    continue;
                }

                var glyph = (string)field.GetValue(null)!;
                if (!FontAwesomeFonts.HasGlyph(FaFontStyle.Solid, glyph))
                    broken.Add($"{schema.DisplayName}({schema.Discriminator}) → {schema.IconKey}(U+{(int)glyph[0]:X4}) 不在 Solid 字体中");
            }

            Assert.True(broken.Count == 0,
                $"以下控件工具箱图标会显示异常：{string.Join("；", broken)}");
        });
    }

    /// <summary>
    /// 解析失败时 <see cref="WidgetSchema.IconGlyphUnicode"/> 会静默兜底为实心圆（U+F111）：
    /// 只有当 IconKey 本身确实指向实心圆常量（Circle / 其别名 CircleOutline）时才允许出现它，
    /// 否则说明工具箱图标被悄悄换成了圆点。
    /// </summary>
    [Fact]
    public void SchemaIconGlyphUnicode_IsNotSilentFallback()
    {
        RunInSta(() =>
        {
            foreach (var schema in WidgetRegistry.CreateDefault().GetAllSchemas())
            {
                if (schema.IconGlyphUnicode != IconGlyph.Circle) continue;

                var field = typeof(IconGlyph).GetField(schema.IconKey, BindingFlags.Public | BindingFlags.Static);
                var resolved = field != null && field.IsLiteral ? (string?)field.GetValue(null) : null;

                Assert.True(resolved == IconGlyph.Circle,
                    $"控件 {schema.DisplayName} 的 IconKey=\"{schema.IconKey}\" 解析失败，" +
                    $"已静默兜底为实心圆（IconGlyphUnicode），工具箱图标与预期不符。");
            }
        });
    }
}
