using System.Windows;
using System.Windows.Media;

namespace Hmi.Controls;

/// <summary>
/// Font Awesome 7 Free 字体的唯一加载入口（渲染器与属性面板共用）。
///
/// <para><b>为什么必须集中在这里：</b>用 <c>new FontFamily("pack://.../xxx.otf#Family")</c> 单参构造加载嵌入字体
/// <b>不会按 URI 解析</b>——WPF 把整串当成「系统已安装的字体族名」去查，查不到就<b>静默回退 Arial</b>
/// （无异常、无日志），于是 Font Awesome 私有区（PUA）码点没有字形，图标变成空白或空心豆腐框。
/// 实测：单参写法 <c>TryGetGlyphTypeface</c> 失败、族名解析为 Arial；双参
/// <c>new FontFamily(new Uri(文件夹), "./文件.otf#族名")</c> 成功，字形数与三套 OTF 的 cmap 完全吻合
/// （Solid 3235 / Regular 1672 / Brands 1873）。文件名含空格，故相对位置必须带 <c>./</c> 前缀。</para>
///
/// <para>新增使用字体图标的地方一律走本入口，不要再手写 pack URI 字符串。</para>
/// </summary>
public static class FontAwesomeFonts
{
    private const string SolidKey = "Font Awesome 7 Free";      // Solid/Regular 的排版族名（nameID16）相同，靠文件路径区分字面
    private const string BrandsKey = "Font Awesome 7 Brands";

    /// <summary>字体文件所在资源文件夹（pack URI，末尾斜杠必需）。</summary>
    public const string FolderUri = "pack://application:,,,/Hmi.Controls;component/assets/fonts/";

    /// <summary>Solid 字体文件名（与 <c>Hmi.Controls.csproj</c> 的 Resource 通配一致）。</summary>
    public const string SolidFileName = "Font Awesome 7 Free-Solid-900.otf";

    /// <summary>Regular 字体文件名。</summary>
    public const string RegularFileName = "Font Awesome 7 Free-Regular-400.otf";

    /// <summary>Brands 字体文件名。</summary>
    public const string BrandsFileName = "Font Awesome 7 Brands-Regular-400.otf";

    /// <summary>
    /// 字体文件夹基地址。<c>pack</c> 方案在无 <c>Application</c> 的宿主（单元测试、无头渲染）里
    /// 不会自动注册，直接 <c>new Uri("pack://…")</c> 会抛 <c>UriFormatException</c>；
    /// 触碰 <see cref="System.IO.Packaging.PackUriHelper.UriSchemePack"/> 即完成注册。
    /// 极端情况下注册失败也不抛异常（渲染不应因字体问题崩掉），退化为系统族名查找并在调试输出留痕。
    /// </summary>
    private static readonly Lazy<Uri?> BaseUri = new(ResolveBaseUri);

    private static readonly Lazy<FontFamily> SolidFamily = new(() => Load(SolidFileName, SolidKey));
    private static readonly Lazy<FontFamily> RegularFamily = new(() => Load(RegularFileName, SolidKey));
    private static readonly Lazy<FontFamily> BrandsFamily = new(() => Load(BrandsFileName, BrandsKey));

    private static readonly Lazy<GlyphTypeface?> SolidFace = new(() => ResolveFace(SolidFamily.Value));
    private static readonly Lazy<GlyphTypeface?> RegularFace = new(() => ResolveFace(RegularFamily.Value));
    private static readonly Lazy<GlyphTypeface?> BrandsFace = new(() => ResolveFace(BrandsFamily.Value));

    /// <summary>字体资源基地址解析失败的原因（null = 正常）；仅在诊断时使用。</summary>
    public static string? LoadError { get; private set; }

    /// <summary>取指定样式的字体族（进程内缓存，每个样式只构造一次）。</summary>
    public static FontFamily Get(FaFontStyle style) => style switch
    {
        FaFontStyle.Regular => RegularFamily.Value,
        FaFontStyle.Brands => BrandsFamily.Value,
        _ => SolidFamily.Value
    };

    /// <summary>字体样式对应的 XAML 资源键（与 Studio/Runtime <c>App.xaml</c> 中的键一致）。</summary>
    public static string ResourceKey(FaFontStyle style) => style switch
    {
        FaFontStyle.Regular => "FARegular",
        FaFontStyle.Brands => "FABrands",
        _ => "FASolid"
    };

    /// <summary>
    /// 把用户填写的「图标字形」归一化为单个字符：空值返回 null；
    /// 单字符直接返回（支持直接填码点）；多字符按 <see cref="IconGlyph.GetAllIcons"/> 的名称表解析
    /// （兼容属性说明中的「图标名称或 Unicode 码点」两种写法，大小写不敏感）。
    /// </summary>
    public static string? Resolve(string? glyphOrName)
    {
        if (string.IsNullOrEmpty(glyphOrName)) return null;
        if (glyphOrName.Length == 1) return glyphOrName;

        foreach (var kv in IconGlyph.GetAllIcons())
        {
            if (string.Equals(kv.Key, glyphOrName, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }
        return null;
    }

    /// <summary>该样式字体是否包含此字形的字形数据（字典查询，O(1)，不在渲染热路径引入字体枚举）。</summary>
    public static bool HasGlyph(FaFontStyle style, string? glyph)
    {
        if (string.IsNullOrEmpty(glyph) || glyph.Length != 1) return false;
        var face = GetFace(style);
        return face != null && face.CharacterToGlyphMap.ContainsKey(glyph[0]);
    }

    /// <summary>返回第一个能画出该字形的样式（Solid → Regular → Brands）；三套都画不出返回 null。</summary>
    public static FaFontStyle? FirstStyleWith(string? glyph)
    {
        if (string.IsNullOrEmpty(glyph) || glyph.Length != 1) return null;

        foreach (var style in new[] { FaFontStyle.Solid, FaFontStyle.Regular, FaFontStyle.Brands })
        {
            if (HasGlyph(style, glyph)) return style;
        }
        return null;
    }

    /// <summary>该字形可用的样式集合（供图标下拉标注可用性）。</summary>
    public static IReadOnlyList<FaFontStyle> StylesWith(string? glyph)
    {
        var result = new List<FaFontStyle>(3);
        foreach (var style in new[] { FaFontStyle.Solid, FaFontStyle.Regular, FaFontStyle.Brands })
        {
            if (HasGlyph(style, glyph)) result.Add(style);
        }
        return result;
    }

    /// <summary>字体文件内实际可用的字形数量（0 = 字体没解析出来，供测试与诊断使用）。</summary>
    public static int GlyphCount(FaFontStyle style) => GetFace(style)?.CharacterToGlyphMap.Count ?? 0;

    private static Uri? ResolveBaseUri()
    {
        try
        {
            // 1) 触碰 PackUriHelper 注册 pack 方案：否则无 Application 的宿主里 new Uri(pack://…) 直接抛 UriFormatException
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

            var uri = new Uri(FolderUri, UriKind.Absolute);

            // 2) 强制初始化 WPF 的 pack 资源管线（PresentationFramework 侧：pack 方案资源流工厂）。
            //    只注册 UriParser 是不够的——没有它时 pack 资源打不开，字体静默回退系统字体（表现为图标空白/豆腐块）。
            //    真实应用（Studio/Runtime）启动时由 Application 自动完成这一步，无头宿主（单元测试）必须显式触发。
            try
            {
                System.Windows.Application.GetResourceStream(
                    new Uri(uri, SolidFileName));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FontAwesomeFonts] pack 资源管线预热失败（可能仍可用）：{ex.Message}");
            }

            LoadError = null;
            return uri;
        }
        catch (Exception ex)
        {
            // 不抛异常：渲染不应因字体问题崩溃。记录原因供诊断（图标会退化为系统字体查找）。
            LoadError = $"{ex.GetType().Name}: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[FontAwesomeFonts] pack 资源基地址不可用，图标将退化为系统字体查找：{LoadError}");
            return null;
        }
    }

    private static FontFamily Load(string fileName, string familyName)
    {
        // 无 pack 基地址（极端宿主）→ 退化为系统族名查找，不抛异常
        if (BaseUri.Value is not { } baseUri)
            return new FontFamily(familyName);

        // 首选：由 WPF 枚举该字体文件内的字体族（返回的家族已绑定到该文件，不依赖 "#族名" 片段解析是否命中）
        try
        {
            var families = Fonts.GetFontFamilies(baseUri, "./" + fileName);
            foreach (var family in families)
                return family;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[FontAwesomeFonts] {fileName} 枚举字体族失败，退回双参构造：{ex.Message}");
        }

        // 兜底：双参构造 + "./" 相对位置（文件名含空格必须带前缀）；单参构造会把整串当系统族名、静默回退默认字体
        return new FontFamily(baseUri, "./" + fileName + "#" + familyName);
    }

    private static GlyphTypeface? GetFace(FaFontStyle style) => style switch
    {
        FaFontStyle.Regular => RegularFace.Value,
        FaFontStyle.Brands => BrandsFace.Value,
        _ => SolidFace.Value
    };

    private static GlyphTypeface? ResolveFace(FontFamily family)
    {
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        return typeface.TryGetGlyphTypeface(out var face) ? face : null;
    }
}
