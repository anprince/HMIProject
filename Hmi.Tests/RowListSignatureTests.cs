using Hmi.Controls;

namespace Hmi.Tests;

/// <summary>
/// 列表行签名测试——报警/事件列表用它判断"本帧内容是否与上帧相同"，
/// 相同则跳过 Clear+重建，否则每 200ms 都会清空重填一次（把选中项也清掉，双击确认因此失效）。
/// </summary>
public class RowListSignatureTests
{
    [Fact]
    public void SameRows_ProduceSameSignature()
    {
        var first = RowListSignature.Build(new[] { "A1|100|5", "A2|200|3" }, "12|24");
        var second = RowListSignature.Build(new[] { "A1|100|5", "A2|200|3" }, "12|24");

        Assert.Equal(first, second);
    }

    [Fact]
    public void ChangedRowContent_ProducesDifferentSignature()
    {
        var before = RowListSignature.Build(new[] { "A1|100|5" }, "12");
        var after = RowListSignature.Build(new[] { "A1|100|3" }, "12"); // 优先级变了

        Assert.NotEqual(before, after);
    }

    [Fact]
    public void ChangedRowOrder_ProducesDifferentSignature()
    {
        var before = RowListSignature.Build(new[] { "A1", "A2" }, "12");
        var after = RowListSignature.Build(new[] { "A2", "A1" }, "12");

        Assert.NotEqual(before, after);
    }

    [Fact]
    public void ChangedRowCount_ProducesDifferentSignature()
    {
        var before = RowListSignature.Build(new[] { "A1" }, "12");
        var after = RowListSignature.Build(new[] { "A1", "A2" }, "12");

        Assert.NotEqual(before, after);
    }

    [Fact]
    public void ChangedExtra_ProducesDifferentSignature()
    {
        var before = RowListSignature.Build(new[] { "A1" }, "12");
        var after = RowListSignature.Build(new[] { "A1" }, "16"); // 字号变了

        Assert.NotEqual(before, after);
    }

    [Fact]
    public void EmptyRows_AreStable()
    {
        Assert.Equal(RowListSignature.Build(Array.Empty<string>(), "12"),
                     RowListSignature.Build(Array.Empty<string>(), "12"));
    }
}
