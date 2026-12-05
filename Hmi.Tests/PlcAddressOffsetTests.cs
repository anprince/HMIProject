using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 地址元素偏移算术：按数据类型宽度把元素序号换算成地址增量。
/// 位移口径错一位就会静默读写到别的寄存器，故这里把每种步长都钉住。
/// </summary>
public class PlcAddressOffsetTests
{
    // ─── 字区：按数据类型宽度 ───

    [Theory]
    [InlineData("D100", 1, DataType.Int16, "D101")]
    [InlineData("D100", 3, DataType.Int16, "D103")]
    [InlineData("D100", 1, DataType.UInt16, "D101")]
    [InlineData("D100", 1, DataType.Int32, "D102")]
    [InlineData("D100", 3, DataType.Float, "D106")]
    [InlineData("D100", 1, DataType.Double, "D104")]
    [InlineData("D100", 2, DataType.Byte, "D102")]
    [InlineData("D100", 2, DataType.String, "D102")] // 长度未知，按 1 字/元素
    [InlineData("D100", 1, DataType.Raw, "D101")]
    [InlineData("R15050", 2, DataType.Int16, "R15052")]
    public void TryApply_WordArea_UsesElementWidth(string address, int shift, DataType type, string expected)
    {
        Assert.True(PlcAddressOffset.TryApply(address, shift, type, PlcType.XinJE, out var result, out var error), error);
        Assert.Equal(expected, result);
    }

    // ─── 位区：步长恒为 1 位，与数据类型无关 ───

    [Theory]
    [InlineData("M0", 1, "M1")]
    [InlineData("M0", 10, "M10")]
    [InlineData("B5", 2, "B7")]
    [InlineData("S3", 1, "S4")]
    public void TryApply_BitArea_StepsOneBit(string address, int shift, string expected)
    {
        // 故意用 Int32：位区不应按字宽换算，否则 M0 会跳到 M2
        Assert.True(PlcAddressOffset.TryApply(address, shift, DataType.Int32, PlcType.XinJE, out var result, out var error), error);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("X7", 1, "X10")]   // 八进制：7 之后是 10
    [InlineData("X17", 1, "X20")]  // 八进制 15 + 1 = 16 → 20
    [InlineData("Y10", 1, "Y11")]  // 八进制 8 + 1 = 9
    [InlineData("X10", 8, "X20")]  // 八进制 8 + 8 = 16 → 20
    public void TryApply_XYArea_UsesOctal(string address, int shift, string expected)
    {
        Assert.True(PlcAddressOffset.TryApply(address, shift, DataType.Bool, PlcType.XinJE, out var result, out var error), error);
        Assert.Equal(expected, result);
    }

    // ─── 西门子：地址数字是字节偏移 ───

    [Theory]
    [InlineData("MW100", 1, DataType.Int16, "MW102")]
    [InlineData("MW100", 2, DataType.Int16, "MW104")]
    [InlineData("MW100", 1, DataType.Byte, "MW101")]
    [InlineData("DB1.DBW0", 1, DataType.Int16, "DB1.DBW2")]
    [InlineData("DB1.DBW0", 1, DataType.Float, "DB1.DBW4")]
    [InlineData("DB1.DBW0", 2, DataType.Double, "DB1.DBW16")]
    [InlineData("IW256", 1, DataType.Int16, "IW258")]
    public void TryApply_Siemens_AddressIsByteOffset(string address, int shift, DataType type, string expected)
    {
        Assert.True(PlcAddressOffset.TryApply(address, shift, type, PlcType.Siemens, out var result, out var error), error);
        Assert.Equal(expected, result);
    }

    // ─── 负偏移 / 零偏移 / 前导零 ───

    [Fact]
    public void TryApply_NegativeShift_WithinRange()
    {
        Assert.True(PlcAddressOffset.TryApply("D100", -2, DataType.Int16, PlcType.XinJE, out var result, out var error), error);
        Assert.Equal("D98", result);
    }

    [Fact]
    public void TryApply_ZeroShift_ReturnsAddressUnchanged()
    {
        // 偏移 0 = 未配置偏移：不校验格式，避免既有工程被新校验误伤
        Assert.True(PlcAddressOffset.TryApply("DB1.DBD", 0, DataType.Int16, PlcType.Siemens, out var result, out var error), error);
        Assert.Equal("DB1.DBD", result);
    }

    [Fact]
    public void TryApply_PreservesLeadingZeroWidth()
    {
        Assert.True(PlcAddressOffset.TryApply("D008", 1, DataType.Int16, PlcType.XinJE, out var result, out var error), error);
        Assert.Equal("D009", result);
    }

    // ─── 失败分支：必须报错，不能静默乱跳 ───

    [Fact]
    public void TryApply_NegativeResult_Fails()
    {
        Assert.False(PlcAddressOffset.TryApply("D10", -11, DataType.Int16, PlcType.XinJE, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("DB1.DBD")]
    [InlineData("")]
    [InlineData("   ")]
    public void TryApply_AddressWithoutNumber_Fails(string address)
    {
        Assert.False(PlcAddressOffset.TryApply(address, 1, DataType.Int16, PlcType.Siemens, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("M0.0", DataType.Bool)]
    [InlineData("D100.5", DataType.Bool)]
    public void TryApply_DotBitAddress_Fails(string address, DataType type)
    {
        // 点位地址的位号不进位（M0.7 + 1 不是 M0.8），本版本明确拒绝
        Assert.False(PlcAddressOffset.TryApply(address, 1, type, PlcType.Siemens, out _, out var error));
        Assert.Contains("点位地址", error);
    }

    [Fact]
    public void TryApply_InvalidOctal_Fails()
    {
        Assert.False(PlcAddressOffset.TryApply("X18", 1, DataType.Bool, PlcType.XinJE, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    // ─── 步长查询 / 默认类型 ───

    [Theory]
    [InlineData(DataType.Int16, 1)]
    [InlineData(DataType.Int32, 2)]
    [InlineData(DataType.Double, 4)]
    public void ElementStep_WordAddressing(DataType type, int expected)
        => Assert.Equal(expected, PlcAddressOffset.ElementStep(type, PlcType.ModbusTcp, isBitArea: false));

    [Fact]
    public void ElementStep_SiemensDoublesWordTypes()
    {
        Assert.Equal(2, PlcAddressOffset.ElementStep(DataType.Int16, PlcType.Siemens, isBitArea: false));
        Assert.Equal(1, PlcAddressOffset.ElementStep(DataType.Byte, PlcType.Siemens, isBitArea: false));
        Assert.Equal(1, PlcAddressOffset.ElementStep(DataType.Int16, PlcType.Siemens, isBitArea: true));
    }

    [Theory]
    [InlineData("M0", DataType.Bool)]
    [InlineData("X10", DataType.Bool)]
    [InlineData("D100", DataType.Int16)]
    [InlineData("DB1.DBW0", DataType.Int16)]
    public void AddressParser_DefaultDataType(string address, DataType expected)
        => Assert.Equal(expected, AddressParser.DefaultDataType(address));
}
