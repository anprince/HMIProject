using Hmi.Controls;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// 组件交互防护测试：
/// 1) 程序化回填（轮询值写回控件）期间必须抑制控件事件，否则 Slider/ComboBox 会反向把轮询值写回 PLC；
/// 2) 滑块写入防抖必须按变量分别暂存 —— 单槽共享会丢掉前一个滑块的写入。
/// </summary>
public class WidgetInteractionGuardTests
{
    [Fact]
    public void ProgrammaticUpdateGuard_SuppressesOnlyInsideScope()
    {
        var guard = new ProgrammaticUpdateGuard();
        Assert.False(guard.IsSuppressed);

        using (guard.BeginScope())
            Assert.True(guard.IsSuppressed);

        Assert.False(guard.IsSuppressed);
    }

    [Fact]
    public void ProgrammaticUpdateGuard_NestedScopes_StaySuppressedUntilOutermostEnds()
    {
        var guard = new ProgrammaticUpdateGuard();

        using (guard.BeginScope())
        {
            using (guard.BeginScope()) { }
            Assert.True(guard.IsSuppressed);
        }

        Assert.False(guard.IsSuppressed);
    }

    [Fact]
    public void SliderWriteDebouncer_KeepsEverySliderStagedInOneWindow()
    {
        var debouncer = new SliderWriteDebouncer();
        var first = new SliderWidget();
        var second = new SliderWidget();

        debouncer.Stage("Tag1", first, 10);
        debouncer.Stage("Tag2", second, 20);

        var pending = debouncer.TakeAll();

        Assert.Equal(2, pending.Count);
        Assert.Contains(pending, p => p.BindingKey == "Tag1" && p.Value == 10);
        Assert.Contains(pending, p => p.BindingKey == "Tag2" && p.Value == 20);
        Assert.False(debouncer.HasPending);
    }

    [Fact]
    public void SliderWriteDebouncer_SameBindingKey_KeepsLatestValueOnly()
    {
        var debouncer = new SliderWriteDebouncer();
        var slider = new SliderWidget();

        debouncer.Stage("Tag1", slider, 10);
        debouncer.Stage("Tag1", slider, 42);

        var pending = debouncer.TakeAll();

        Assert.Single(pending);
        Assert.Equal(42, pending[0].Value);
        Assert.Same(slider, pending[0].Widget);
    }
}
