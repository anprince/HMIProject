using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hmi.Controls;

namespace Hmi.Tests;

/// <summary>
/// ScreenRenderer.FindTaggedChild 渲染树查找回归测试。
/// 修复目标：旧 Runtime 私有实现只递归 Panel.Children 与 Border.Child，
/// 导致 RenderLed 的 Border→Viewbox→StackPanel(Tag="LedPanel") 结构查找失败、
/// LED 数码管运行时永不刷新（2026-09-02，用户实测：数值控件写入 D20 后 LED 恒显 0000）。
/// 统一后基于视觉树遍历，须穿透任意单子元素容器（Viewbox/Border/Decorator）。
/// WPF 元素必须在 STA 线程创建，故每个用例经由 RunInSta 执行。
/// </summary>
public class FindTaggedChildTests
{
    private const string LedPanelTag = "LedPanel";

    /// <summary>在专用 STA 线程上执行用例（WPF FrameworkElement 要求 STA），异常回传到测试线程。</summary>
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

    /// <summary>本次 bug 的精确复现场景：Border→Viewbox→StackPanel(Tag=LedPanel)，必须命中。</summary>
    [Fact]
    public void FindThroughViewbox_LedPanelStructure_Hits()
    {
        RunInSta(() =>
        {
            var panel = new StackPanel { Tag = LedPanelTag };
            var root = new Border { Child = new Viewbox { Child = panel } };

            var found = ScreenRenderer.FindTaggedChild<StackPanel>(root, LedPanelTag);

            Assert.Same(panel, found);
        });
    }

    /// <summary>Border 直接包裹目标元素（旧实现唯一支持的 Decorator，统一后也必须继续命中）。</summary>
    [Fact]
    public void FindThroughBorder_StillHits()
    {
        RunInSta(() =>
        {
            var tb = new TextBlock { Tag = "ProgressText" };
            var root = new Border { Child = tb };

            var found = ScreenRenderer.FindTaggedChild<TextBlock>(root, "ProgressText");

            Assert.Same(tb, found);
        });
    }

    /// <summary>Panel 直含目标元素（最常见形态，回归基线）。</summary>
    [Fact]
    public void FindInPanel_StillHits()
    {
        RunInSta(() =>
        {
            var tb = new TextBlock { Tag = "GaugeValue" };
            var root = new Grid();
            root.Children.Add(tb);

            var found = ScreenRenderer.FindTaggedChild<TextBlock>(root, "GaugeValue");

            Assert.Same(tb, found);
        });
    }

    /// <summary>根元素自身命中（Tag 挂在查找起点上）。</summary>
    [Fact]
    public void RootSelfMatch_Hits()
    {
        RunInSta(() =>
        {
            var root = new StackPanel { Tag = LedPanelTag };

            var found = ScreenRenderer.FindTaggedChild<StackPanel>(root, LedPanelTag);

            Assert.Same(root, found);
        });
    }

    /// <summary>类型不匹配（Tag 命中但元素类型不符）→ 不命中。</summary>
    [Fact]
    public void TypeMismatch_DoesNotHit()
    {
        RunInSta(() =>
        {
            var root = new Border { Child = new Viewbox { Child = new StackPanel { Tag = LedPanelTag } } };

            var found = ScreenRenderer.FindTaggedChild<TextBlock>(root, LedPanelTag);

            Assert.Null(found);
        });
    }

    /// <summary>深层嵌套（Border→Viewbox→Grid→Border→目标）也必须穿透。</summary>
    [Fact]
    public void DeepNestedDecorators_Hits()
    {
        RunInSta(() =>
        {
            var target = new TextBlock { Tag = "ThermometerText" };
            var root = new Border
            {
                Child = new Viewbox
                {
                    Child = new Grid(),
                }
            };
            ((Grid)((Viewbox)root.Child!).Child).Children.Add(new Border { Child = target });

            var found = ScreenRenderer.FindTaggedChild<TextBlock>(root, "ThermometerText");

            Assert.Same(target, found);
        });
    }

    /// <summary>未命中返回 null（不抛异常）。</summary>
    [Fact]
    public void NotFound_ReturnsNull()
    {
        RunInSta(() =>
        {
            var root = new Border { Child = new Viewbox { Child = new StackPanel() } };

            var found = ScreenRenderer.FindTaggedChild<StackPanel>(root, LedPanelTag);

            Assert.Null(found);
        });
    }

    /// <summary>null 入参安全返回 null（无需 STA）。</summary>
    [Fact]
    public void NullRoot_ReturnsNull()
    {
        Assert.Null(ScreenRenderer.FindTaggedChild<StackPanel>(null!, LedPanelTag));
    }

    /// <summary>回归护栏：模拟 Runtime UpdateLedValue 的真实调用形态——
    /// 外层 Border（Tag 挂 Widget）→ Viewbox → LedPanel，按字符串 Tag 查找 LedPanel。</summary>
    [Fact]
    public void LedRuntimeRefreshPath_HitsLedPanel()
    {
        RunInSta(() =>
        {
            var ledPanel = new StackPanel { Orientation = Orientation.Horizontal, Tag = LedPanelTag };
            var ledRoot = new Border
            {
                Tag = "LedWidget（模拟运行时外层元素 Tag=Widget，字符串比较不影响目标查找）",
                Child = new Viewbox { Child = ledPanel }
            };

            var found = ScreenRenderer.FindTaggedChild<StackPanel>(ledRoot, LedPanelTag);

            Assert.Same(ledPanel, found);
        });
    }
}
