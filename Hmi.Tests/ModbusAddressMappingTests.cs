using Hmi.Core;
using HslCommunication.Profinet.Inovance;

namespace Hmi.Tests;

/// <summary>
/// AutoShop 绝对地址 → 汇川 Modbus 软元件名 的换算用例。
/// <para>
/// 锚点全部来自真实 PLC 变量表与 PLC 自带资料（见 <see cref="ModbusAddressMap"/> 注释），
/// 末尾再用 HslCommunication 的 <c>InovanceTcpNet.TranslateToModbusAddress</c> 断言最终寄存器号，
/// 保证「生成的地址」与「实际发出的报文」一致，而不是只校验字符串格式。
/// </para>
/// </summary>
public class ModbusAddressMappingTests
{
    [Theory]
    // M 区：abs = 0x100000 + M 号
    [InlineData("0X100000", 1, "M0")]     // StartButton_HMI（HMI启动按钮）
    [InlineData("0X100001", 1, "M1")]     // StopButton_HMI
    [InlineData("0X10000B", 1, "M11")]    // AutoMode（自动模式）
    [InlineData("0X101770", 1, "M6000")]  // Alarm_0[0]
    // D 区：abs = 0x400000 + D 号 * 16
    [InlineData("0X400000", 16, "D0")]    // Manu_Auto_HMI（手自动切换）
    [InlineData("0X405DC0", 32, "D1500")] // 总颗数
    [InlineData("0X405F00", 32, "D1520")] // A颗数
    [InlineData("0X407080", 16, "D1800")] // 下载的配方号
    // R 区：abs = 0x500000 + R 号 * 16
    [InlineData("0X503E80", 32, "R1000")] // A0_SetPos[0]
    [InlineData("0X50BB80", 32, "R3000")] // A10_SetPos[0]
    [InlineData("0X53ACA0", 16, "R15050")]// 配方号
    // X/Y 区：八进制编号
    [InlineData("0X000000", 1, "X0")]
    [InlineData("0X000008", 1, "X10")]
    [InlineData("0X000040", 1, "X100")]
    [InlineData("0X080000", 1, "Y0")]
    [InlineData("0X080020", 1, "Y40")]
    // B 区（待现场确认）：abs = 0x200000 + B 号
    [InlineData("0X2003E8", 1, "B1000")]  // A0_PosOK[0]
    public void TryMap_KnownAnchors_ProducesSoftElementNames(string absolute, int bitWidth, string expected)
    {
        var ok = ModbusAddressMap.TryMap(null, absolute, bitWidth, out var address, out var error);

        Assert.True(ok, error);
        Assert.Equal(expected, address);
    }

    [Fact]
    public void TryMap_WordRegionBitVariable_UsesBitInWordSyntax()
    {
        // 字区里位宽 1 的变量 → D{字}.{位}（HSL 支持 D100.5 形式）
        var ok = ModbusAddressMap.TryMap(null, "0X400005", 1, out var address, out var error);

        Assert.True(ok, error);
        Assert.Equal("D0.5", address);
    }

    [Fact]
    public void TryMap_WordRegionUnalignedWord_ReportsError()
    {
        var ok = ModbusAddressMap.TryMap(null, "0X400003", 16, out _, out var error);

        Assert.False(ok);
        Assert.Contains("对齐", error);
    }

    [Theory]
    [InlineData("0X2105360")] // A0.A.ActPosition：FB 实例数据区
    [InlineData("0X2127700")] // CT记录1
    [InlineData("0X02000800")] // CT记录.AverageTime
    public void TryMap_FbInstanceRegion_IsNotAddressable(string absolute)
    {
        var ok = ModbusAddressMap.TryMap(null, absolute, 32, out _, out var error);

        Assert.False(ok);
        Assert.Equal(ModbusAddressMap.ReasonFbRegion, error);
    }

    [Fact]
    public void TryMap_UnknownRegion_ReportsError()
    {
        var ok = ModbusAddressMap.TryMap(null, "0X180000", 1, out _, out var error);

        Assert.False(ok);
        Assert.Equal(ModbusAddressMap.ReasonUnknownRegion, error);
    }

    [Theory]
    [InlineData("0XZZZZ")]
    [InlineData("UB0100000")]
    [InlineData("UW2101020")]
    public void TryMap_NonAbsoluteAddress_IsMalformed(string address)
    {
        var ok = ModbusAddressMap.TryMap(null, address, 1, out _, out var error);

        Assert.False(ok);
        Assert.Equal(ModbusAddressMap.ReasonMalformed, error);
    }

    [Fact]
    public void ElementStride_WordRegionIsSixteen_BitRegionIsOne()
    {
        Assert.Equal(16, ModbusAddressMap.ElementStride(null, "0X503E80")); // R 区字区
        Assert.Equal(16, ModbusAddressMap.ElementStride(null, "0X405DC0")); // D 区字区
        Assert.Equal(1, ModbusAddressMap.ElementStride(null, "0X100000"));  // M 区位区
    }

    [Fact]
    public void IsBitArea_TrueForCoils_FalseForRegisters()
    {
        Assert.True(ModbusAddressMap.IsBitArea(null, "0X100000"));  // M
        Assert.True(ModbusAddressMap.IsBitArea(null, "0X000000"));  // X
        Assert.False(ModbusAddressMap.IsBitArea(null, "0X400000")); // D
        Assert.False(ModbusAddressMap.IsBitArea(null, "0X500000")); // R
    }

    [Theory]
    [InlineData("M6000", true)]
    [InlineData("D1500", true)]
    [InlineData("R15050", true)]
    [InlineData("D100.5", true)]
    [InlineData("X10", true)]
    [InlineData("UB0100000", false)]
    [InlineData("UW2101020", false)]
    [InlineData("", false)]
    public void IsWellFormed_ChecksSoftElementSyntax(string address, bool expected)
        => Assert.Equal(expected, ModbusAddressMap.IsWellFormed(address));

    [Fact]
    public void CustomRegions_OverrideDefaults()
    {
        // 现场若证实 0x200000 不是 B 区，改配置即可：禁用后该地址变为「未定义分区」
        var regions = ModbusAddressMap.DefaultRegions
            .Where(r => r.Prefix != "B")
            .ToList();

        var ok = ModbusAddressMap.TryMap(regions, "0X2003E8", 1, out _, out var error);

        Assert.False(ok);
        Assert.Equal(ModbusAddressMap.ReasonUnknownRegion, error);
    }

    // ─── 与 HSL 实际报文对齐：地址 → 线圈/保持寄存器号 ───

    [Theory]
    [InlineData("M6000", 1, "6000")]      // M → 线圈 = M 号
    [InlineData("M11", 1, "11")]
    [InlineData("D1500", 3, "1500")]      // D → 保持寄存器 = D 号
    [InlineData("R15050", 3, "27338")]    // R → 12288 + R 号
    [InlineData("B1000", 1, "13288")]     // B → 12288 + B 号（位区）
    [InlineData("X0", 1, "63488")]        // X → 63488 + 八进制编号
    [InlineData("X10", 1, "63496")]       // X10（八进制）= 8
    [InlineData("Y0", 1, "64512")]
    public void HslTranslation_ResolvesToExpectedRegisterNumber(string address, byte modbusCode, string expected)
    {
        var net = new InovanceTcpNet(InovanceSeries.Easy, "127.0.0.1", 502);

        var result = net.TranslateToModbusAddress(address, modbusCode);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(expected, result.Content);
    }
}
