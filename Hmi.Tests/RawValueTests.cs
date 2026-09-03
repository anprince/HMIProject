using System.Text.Json;
using Hmi.Core;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// RawValue 统一安全数值转换测试。
/// 核心覆盖：工程 JSON 反序列化把 object 属性还原成 JsonElement 后，
/// Convert.ToInt32/ToDouble(JsonElement) 会抛 InvalidCastException（不实现 IConvertible），
/// RawValue 必须能安全解析 JsonElement 及原生数值，杜绝 Runtime 画面刷新崩溃。
/// </summary>
public class RawValueTests
{
    // ─── ToDouble ───

    [Fact]
    public void ToDouble_Null_ReturnsZero() => Assert.Equal(0, RawValue.ToDouble(null));

    [Fact]
    public void ToDouble_NativeTypes_MapsCorrectly()
    {
        Assert.Equal(1, RawValue.ToDouble(true));
        Assert.Equal(0, RawValue.ToDouble(false));
        Assert.Equal(42.0, RawValue.ToDouble(42));
        Assert.Equal(3.5, RawValue.ToDouble(3.5));
        Assert.Equal(7.0, RawValue.ToDouble((byte)7));
        Assert.Equal(7.0, RawValue.ToDouble((short)7));
        Assert.Equal(7.0, RawValue.ToDouble((long)7));
        Assert.Equal(7.0, RawValue.ToDouble((float)7));
    }

    [Fact]
    public void ToDouble_JsonElementNumber_Parses()
    {
        var je = JsonDocument.Parse("1").RootElement;
        Assert.Equal(1.0, RawValue.ToDouble(je));
    }

    [Fact]
    public void ToDouble_JsonElementDecimal_Parses()
    {
        var je = JsonDocument.Parse("3.5").RootElement;
        Assert.Equal(3.5, RawValue.ToDouble(je));
    }

    [Fact]
    public void ToDouble_JsonElementBool_Maps()
    {
        Assert.Equal(1, RawValue.ToDouble(JsonDocument.Parse("true").RootElement));
        Assert.Equal(0, RawValue.ToDouble(JsonDocument.Parse("false").RootElement));
    }

    [Fact]
    public void ToDouble_JsonElementString_ParsesNumericString()
    {
        var je = JsonDocument.Parse("\"25\"").RootElement;
        Assert.Equal(25.0, RawValue.ToDouble(je));
    }

    [Fact]
    public void ToDouble_JsonElementInvalid_FallsBackToZero()
    {
        var je = JsonDocument.Parse("\"abc\"").RootElement;
        Assert.Equal(0, RawValue.ToDouble(je));
    }

    // ─── ToInt ───

    [Fact]
    public void ToInt_JsonElementNumber_Truncates()
    {
        var je = JsonDocument.Parse("42").RootElement;
        Assert.Equal(42, RawValue.ToInt(je));
    }

    [Fact]
    public void ToInt_NativeInt_Returns()
    {
        Assert.Equal(42, RawValue.ToInt(42));
    }

    // ─── ToBool ───

    [Fact]
    public void ToBool_JsonElement_Works()
    {
        Assert.True(RawValue.ToBool(JsonDocument.Parse("true").RootElement));
        Assert.False(RawValue.ToBool(JsonDocument.Parse("false").RootElement));
        Assert.True(RawValue.ToBool(JsonDocument.Parse("1").RootElement));
        Assert.False(RawValue.ToBool(JsonDocument.Parse("0").RootElement));
    }

    [Fact]
    public void ToBool_Native_Works()
    {
        Assert.True(RawValue.ToBool(1));
        Assert.False(RawValue.ToBool(0));
        Assert.True(RawValue.ToBool(true));
        Assert.False(RawValue.ToBool(false));
        Assert.True(RawValue.ToBool(3.7));
        Assert.False(RawValue.ToBool(null));
    }

    // ─── Coerce（写入侧清洗） ───

    [Theory]
    [InlineData(DataType.Bool, true)]
    [InlineData(DataType.Int16, (short)1)]
    [InlineData(DataType.Int32, 1)]
    [InlineData(DataType.Double, 1.0)]
    public void Coerce_JsonElementNumber_CleansToNative(DataType type, object expected)
    {
        // 模拟控件 object 属性（如旧 ButtonWidget.WriteValue）反序列化成 JsonElement(1) 后写入 Bool 位区
        var jsonVal = JsonDocument.Parse("1").RootElement;
        var result = RawValue.Coerce(jsonVal, type);
        Assert.Equal(expected, result);
        Assert.Equal(expected.GetType(), result!.GetType()); // 必须是真实 CLR 类型，非 JsonElement
    }

    [Fact]
    public void Coerce_BoolJson_ReturnsBool()
    {
        var result = RawValue.Coerce(JsonDocument.Parse("true").RootElement, DataType.Bool);
        Assert.True((bool)result!);
    }

    [Fact]
    public void Coerce_StringType_ReturnsString()
    {
        var result = RawValue.Coerce("hello", DataType.String);
        Assert.Equal("hello", result);
    }

    [Fact]
    public void Coerce_NativeValue_Passthrough()
    {
        // 原生类型不经转换直接透传（类型与目标一致）
        Assert.Equal((short)5, RawValue.Coerce((short)5, DataType.Int16));
    }
}
