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
    public void GetBindingKey_DirectAddress_SameDeviceSameAddress_Equals()
    {
        // 同一设备同一地址的两个控件 → key 相同（共享同一虚拟 Tag）
        var a = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "D100", DirectDeviceId = "PLC1" };
        var b = new LampWidget { DataSource = DataSourceType.DirectAddress, DirectAddress = "D100", DirectDeviceId = "PLC1" };
        Assert.Equal(a.GetBindingKey(), b.GetBindingKey());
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

    [Fact]
    public void AlarmGetBindingKey_DirectAddress_NoDevice_ReturnsRawAddress()
    {
        var alarm = new AlarmDef { DataSource = DataSourceType.DirectAddress, DirectAddress = "D200" };
        Assert.Equal("D200", alarm.GetBindingKey());
    }

    [Fact]
    public void AlarmGetBindingKey_VariableMode_ReturnsTagName()
    {
        var alarm = new AlarmDef { DataSource = DataSourceType.Variable, TagName = "IO.Start", DirectAddress = "D200" };
        Assert.Equal("IO.Start", alarm.GetBindingKey());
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
}
