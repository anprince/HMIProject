using Hmi.Core;
using Hmi.Engine;
using Xunit;

namespace Hmi.Tests;

/// <summary>
/// TagCache 的 IReadOnlyDictionary 视图：运行端 200ms 刷新改走该视图按需查值，
/// 不再每帧 Snapshot() 整表拷贝（5000 变量下每秒 5 次全量字典分配）。
/// 视图必须是"活"的——反映缓存当前内容，而不是快照。
/// </summary>
public class TagCacheViewTests
{
    [Fact]
    public void ReadOnlyDictionaryView_ReflectsCacheWithoutCopy()
    {
        var cache = new TagCache();
        cache.Set("A", (short)1, DataType.Int16);

        IReadOnlyDictionary<string, TagValue> view = cache;
        Assert.Single(view);
        Assert.True(view.TryGetValue("A", out var value));
        Assert.Equal((short)1, value.Raw);
        Assert.True(view.ContainsKey("A"));
        Assert.False(view.TryGetValue("B", out _));
        Assert.False(view.ContainsKey("B"));
        Assert.Contains("A", view.Keys);
        Assert.Equal((short)1, view["A"].Raw);

        // 视图是活的：缓存变化后立即反映
        cache.Set("B", (short)2, DataType.Int16);
        Assert.Equal(2, view.Count);
        Assert.Equal(2, view.Values.Count());
    }

    [Fact]
    public void ReadOnlyDictionaryView_MissingKey_IndexerReturnsBadValue()
    {
        IReadOnlyDictionary<string, TagValue> view = new TagCache();

        var missing = view["NotPolled"];
        Assert.Equal(Quality.Bad, missing.Quality);
    }
}
