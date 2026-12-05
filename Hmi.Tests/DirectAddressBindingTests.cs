using Hmi.Controls;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 直接地址模式跨设备同名地址绑定回归测试。
/// 修复目标：相同 PLC 地址（如 M0）绑定到不同设备时，GetBindingKey 必须按
/// "deviceId|address" 复合 key 区分，避免所有控件/报警都读到第一个设备的值。
/// </summary>
public class DirectAddressBindingTests
{
    // ─── 控件 GetBindingKey（IHasDataBinding 契约） ───

    [Fact]
    public void GetBindingKey_VariableMode_ReturnsTagName()
    {
        var w = new LampWidget { DataSource = DataSourceType.Variable, TagName = "IO.Start", DirectAddress = "M0" };
        Assert.Equal("IO.Start", w.GetBindingKey());
    }

    [Fact]
    public void GetBindingKey_DirectAddress_NoDevice_ReturnsRawAddress()
    {
        // 未指定设备（默认设备场景）：退化为纯地址，保持旧行为
        var w = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "M0" };
        Assert.Equal("M0", w.GetBindingKey());
    }

    [Fact]
    public void GetBindingKey_DirectAddress_WithDevice_ReturnsCompoundKey()
    {
        var dev1 = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "M0", DirectDeviceId = "Dev1" };
        var hmi = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "M0", DirectDeviceId = "HMIDevice" };

        // 同地址跨设备 → 复合 key 互不相同，各自命中对应设备的虚拟 Tag
        Assert.Equal("Dev1|M0", dev1.GetBindingKey());
        Assert.Equal("HMIDevice|M0", hmi.GetBindingKey());
        Assert.NotEqual(dev1.GetBindingKey(), hmi.GetBindingKey());
    }

    [Fact]
    public void GetBindingKey_DirectAddress_EmptyAddress_ReturnsNull()
    {
        var w = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "", DirectDeviceId = "Dev1" };
        Assert.Null(w.GetBindingKey());
    }

    [Fact]
    public void GetBindingKey_DirectAddress_DifferentAddresses_AreDistinct()
    {
        // 同设备不同地址 → 必须是两个 key（key 漏掉地址段时这条会红）
        var a = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "D100", DirectDeviceId = "PLC1" };
        var b = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "D101", DirectDeviceId = "PLC1" };
        Assert.NotEqual(a.GetBindingKey(), b.GetBindingKey());
    }

    // ─── AlarmDef GetBindingKey（报警直接地址跨设备） ───

    [Fact]
    public void AlarmGetBindingKey_DirectAddress_WithDevice_ReturnsCompoundKey()
    {
        var dev1Alarm = new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "D200", DirectDeviceId = "Dev1" };
        var hmiAlarm = new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "D200", DirectDeviceId = "HMIDevice" };

        Assert.Equal("Dev1|D200", dev1Alarm.GetBindingKey());
        Assert.Equal("HMIDevice|D200", hmiAlarm.GetBindingKey());
        Assert.NotEqual(dev1Alarm.GetBindingKey(), hmiAlarm.GetBindingKey());
    }

    // ─── AddressParser.IsBitArea（位区默认 Bool 的关键判定，修复自复位的根因之一） ───

    [Theory]
    [InlineData("M0", true)]
    [InlineData("M100", true)]
    [InlineData("X5", true)]
    [InlineData("Y10", true)]
    [InlineData("D100", false)]
    [InlineData("D200", false)]
    [InlineData("DB1.DBW0", false)]
    [InlineData("IW256", false)]
    [InlineData("%MW100", false)]
    [InlineData("", false)]
    public void AddressParser_IsBitArea_ClassifiesRegisterType(string address, bool expected)
    {
        Assert.Equal(expected, AddressParser.IsBitArea(address));
    }

    // ─── 地址偏移：有效地址 → 绑定 key / 收集口径 ───

    [Fact]
    public void GetBindingKey_DirectAddress_WithResolvedAddress_UsesResolved()
    {
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectDeviceId = "PLC1",
        };

        Assert.Equal("PLC1|D100", w.GetBindingKey());

        w.SetResolvedDirectAddress("D103");
        Assert.Equal("PLC1|D103", w.GetBindingKey());
        Assert.Equal("D103", w.EffectiveDirectAddress);
    }

    [Fact]
    public void EffectiveDirectAddress_FallsBackToBase_WhenNotResolved()
    {
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectAddressOffset = 4,
            DirectAddressOffsetTag = "参数.索引",
        };

        // 设计期/尚未解析：偏移配置不改变基地址，避免 Studio 预览与保存结果不一致
        Assert.Equal("D100", w.EffectiveDirectAddress);
        Assert.Equal("D100", w.GetBindingKey());
    }

    [Fact]
    public void Clone_KeepsOffsetConfiguration_DropsResolvedAddress()
    {
        var w = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectAddressOffset = 5,
            DirectAddressOffsetTag = "参数.索引",
        };
        w.SetResolvedDirectAddress("D105");

        var clone = (LampWidget)w.DeepClone();

        Assert.Equal(5, clone.DirectAddressOffset);
        Assert.Equal("参数.索引", clone.DirectAddressOffsetTag);
        // 解析结果是运行时状态，不能跟着复制（否则换了索引变量还读旧地址）
        Assert.Equal("D100", clone.EffectiveDirectAddress);
    }

    [Fact]
    public void Screen_GetAllReferencedTagNames_CollectsEffectiveAddressAndIndexTag()
    {
        var widget = new LampWidget
        {
            DataSource = DataSourceType.DirectAddress,
            DirectAddress = "D100",
            DirectAddressOffsetTag = "参数.索引",
        };
        widget.SetResolvedDirectAddress("D105");

        var screen = new Screen { Widgets = { widget } };
        var names = Screen.GetAllReferencedTagNames(new[] { screen });

        Assert.Contains("D105", names);       // 运行时实际轮询的是生效地址
        Assert.DoesNotContain("D100", names);  // 基址不建无用的虚拟 Tag
        Assert.Contains("参数.索引", names);    // 索引变量必须跟着轮询
    }

    [Fact]
    public void Screen_EnumerateWidgets_RecursesGroupChildren()
    {
        var child = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "M1" };
        var group = new Hmi.Controls.GroupContainerWidget();
        group.Children.Add(child);
        var screen = new Screen { Widgets = { group } };

        var widgets = Screen.EnumerateWidgets(new[] { screen }).ToList();

        Assert.Contains(group, widgets);
        Assert.Contains(child, widgets);
    }
}
