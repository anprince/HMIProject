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

    [Fact]
    public void ToBool_StringLiteral_Works()
    {
        // MCP write_tag 的 value 是裸 string（不是 JsonElement），这条路径要与 JsonElement 分支一致；
        // 少了它时 "true" 会经 ConvertToDouble 落到 0，写入 Bool 变量静默变成 False
        Assert.True(RawValue.ToBool("true"));
        Assert.False(RawValue.ToBool("false"));
        Assert.True(RawValue.ToBool("True"));
        Assert.False(RawValue.ToBool("False"));
        Assert.True(RawValue.ToBool("1"));
        Assert.False(RawValue.ToBool("0"));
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
    public void Coerce_BoolStringLiteral_ReturnsBool()
    {
        // write_tag 走的就是这条：裸字符串 "true"/"false" 必须落到正确的 bool
        Assert.Equal(true, RawValue.Coerce("true", DataType.Bool));
        Assert.Equal(false, RawValue.Coerce("false", DataType.Bool));
        Assert.Equal(true, RawValue.Coerce("1", DataType.Bool));
        Assert.Equal(false, RawValue.Coerce("0", DataType.Bool));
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

    // ─── TryCoerce（写入侧严格解析：解析不了必须报失败，不静默取 0） ───

    [Theory]
    [InlineData("1", DataType.Bool, true)]
    [InlineData("0", DataType.Bool, false)]
    [InlineData("true", DataType.Bool, true)]
    [InlineData("False", DataType.Bool, false)]
    [InlineData("123", DataType.Int16, (short)123)]
    [InlineData("1450.0", DataType.Int16, (short)1450)]  // 无小数部分的数字串收
    [InlineData("3.5", DataType.Double, 3.5)]
    [InlineData("hello", DataType.String, "hello")]
    public void TryCoerce_Parsable_ReturnsTypedValue(string raw, DataType type, object expected)
    {
        Assert.True(RawValue.TryCoerce(raw, type, out var coerced));
        Assert.Equal(expected, coerced);
    }

    [Theory]
    [InlineData("abc", DataType.Bool)]
    [InlineData("abc", DataType.Int16)]
    [InlineData("", DataType.Int32)]
    [InlineData("1450.5", DataType.Int16)]  // 整型族不收小数部分
    [InlineData("99999", DataType.Int16)]   // 超 Int16 范围
    public void TryCoerce_Unparsable_ReturnsFalse(string raw, DataType type)
    {
        Assert.False(RawValue.TryCoerce(raw, type, out var coerced));
        Assert.Null(coerced);
    }
}
