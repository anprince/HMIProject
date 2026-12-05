// UseWPF 项目的隐式 using 不含 System.IO，故显式引入
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Automation.Dto;
using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Automation;

/// <summary>
/// 把 <see cref="Screen"/> 渲染成 PNG：离线（无 Studio/Runtime 进程）、设计模式（用控件设计值）。
/// </summary>
/// <remarks>
/// WPF 的 <c>FrameworkElement</c> 只能在 STA 线程创建，故本类内部自建 STA 线程执行渲染，
/// 调用方无需关心线程模型（单画面渲染通常 &lt; 200 ms，同步等待可接受）。
/// </remarks>
public static class ScreenImageRenderer
{
    /// <summary>渲染画面到 PNG 文件，返回落盘绝对路径与像素尺寸。</summary>
    /// <param name="scale">缩放倍数（1.0 = 原尺寸；高清预览可传 2.0）。</param>
    /// <param name="resolveText">
    /// 文本解析器：把 <c>@lang:key</c> 解析成当前语言文字。缺省是恒等函数（键名原样画出），
    /// 正常调用方应传 <see cref="BuildTextResolver"/> 的结果——否则预览图上会出现一串键名
    /// （报警条就是典型：显示 <c>@lang:no_alarm</c> 而不是「无报警」）。
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">缩放倍数非正数。</exception>
    /// <exception cref="ArgumentException">输出路径为空。</exception>
    /// <exception cref="InvalidOperationException">渲染过程失败（异常已包装，Message 含原始原因）。</exception>
    public static RenderResultDto RenderToPng(Screen screen, string outputPath, double scale = 1.0,
        Func<string, string>? resolveText = null, Screen? bottomScreen = null, Screen? topScreen = null,
        Screen? middleScreen = null, Func<string, string?>? resolveScreenName = null)
    {
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale), scale, "缩放倍数必须为正数");
        if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("输出路径为空", nameof(outputPath));

        var fullPath = Path.GetFullPath(outputPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // 注意：RenderResultDto 是引用类型，不能用 `= default`（那是 null，在
        // TreatWarningsAsErrors 下会报 CS8600）；必须声明为可空并在返回处兜底。
        RenderResultDto? result = null;
        Exception? failure = null;

        using var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                result = RenderCore(screen, fullPath, scale, resolveText, bottomScreen, topScreen,
                    middleScreen, resolveScreenName);
            }
            catch (Exception ex) { failure = ex; }
            finally { done.Set(); }
        })
        {
            IsBackground = true,
            Name = "HmiAutomation.Render",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        done.Wait();

        if (failure != null)
            throw new InvalidOperationException($"画面渲染失败: {failure.Message}", failure);

        return result ?? throw new InvalidOperationException("渲染线程未返回结果（不应发生）");
    }

    /// <summary>
    /// 按工程词条表生成预览用文本解析器。
    /// </summary>
    /// <remarks>
    /// 策略与运行端一致：工程给了语言表就用它，否则退到内建中英包。
    /// 这里复用 <c>LocalizationService</c> 而不是自己剥 <c>@lang:</c> 前缀，
    /// 保证该规则只有一处实现。
    /// </remarks>
    public static Func<string, string> BuildTextResolver(Project project, string? language = null)
    {
        var localization = new Hmi.Engine.LocalizationService(new ResourceManager());
        // 内建词条打底 + 工程语言表覆盖：老工程里查不到的新键（如历史报警控件的 history_*）也能正常解析，
        // 否则出图上会直接画出键名。
        localization.Initialize(BuiltInLanguagePack.Merge(project.Languages), project.DefaultLanguage);

        // 显式语种优先；未指定时跟随工程默认语种。语种不存在时保持 Initialize 的结果。
        var target = string.IsNullOrWhiteSpace(language) ? project.DefaultLanguage : language;
        if (!string.IsNullOrWhiteSpace(target)
            && localization.GetLanguages().Contains(target, StringComparer.Ordinal))
        {
            localization.SetLanguage(target);
        }

        return text => localization.GetString(text);
    }

    private static RenderResultDto RenderCore(Screen screen, string fullPath, double scale,
        Func<string, string>? resolveText, Screen? bottomScreen = null, Screen? topScreen = null,
        Screen? middleScreen = null, Func<string, string?>? resolveScreenName = null)
    {
        // 解析器必须透传进来：这里原先是硬编码的恒等函数，于是 @lang:key 被原样画进了预览图
        var renderer = new ScreenRenderer(WidgetRegistry.CreateDefault(), resolveText ?? (s => s))
        {
            // 弹窗元件的占位文案要显示目标画面名（渲染器不持有工程，按 Id 查名由此注入）
            ScreenNameResolver = resolveScreenName,
        };

        // 分层画面：与运行端 / Studio 设计画布走同一个 RenderLayered，
        // 否则"出图看不出导航条"——agent 按图核对会得出错误结论。
        // 设计模式下底层/中层/顶层由渲染器统一降透明（ScreenRenderer.DesignDimmedOpacity），三处视觉一致。
        var element = bottomScreen == null && topScreen == null && middleScreen == null
            ? renderer.Render(screen, designMode: true)
            : renderer.RenderLayered(bottomScreen, middleScreen, screen, topScreen, designMode: true);

        // 导航条的"当前页高亮"：本次出图渲染的是哪张画面就标哪一项，与设计画布/运行端同语义。
        // 缺这一步时出图里的导航条三个入口长得一模一样，看图核对会误判高亮没实现。
        ScreenRenderer.RefreshJumpHighlights(element, screen.Id);

        // 先按逻辑尺寸布局，再用 DPI 缩放输出像素尺寸（WPF 的标准缩放渲染方式）
        element.Measure(new Size(screen.Width, screen.Height));
        element.Arrange(new Rect(0, 0, screen.Width, screen.Height));
        element.UpdateLayout();

        var pixelWidth = Math.Max(1, (int)Math.Round(screen.Width * scale));
        var pixelHeight = Math.Max(1, (int)Math.Round(screen.Height * scale));
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var fs = File.Create(fullPath))
            encoder.Save(fs);

        return new RenderResultDto(fullPath, pixelWidth, pixelHeight);
    }
}
