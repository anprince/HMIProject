namespace Hmi.Core;

/// <summary>
/// 单变量读取结果。TagId 为变量全局唯一 Key（分组.变量名，如 IO.Start；虚拟 Tag 为纯变量名）。
/// </summary>
public readonly record struct TagValue(
    string TagId,
    DataType DataType,
    object? Raw,
    Quality Quality,
    DateTime Timestamp
)
{
    public static TagValue Bad(string tagId) => new(tagId, DataType.Int16, null, Quality.Bad, DateTime.UtcNow);
    public static TagValue CommError(string tagId) => new(tagId, DataType.Int16, null, Quality.CommError, DateTime.UtcNow);
}

/// <summary>变量引用（用于批量读请求）。TagId 为分组.变量名（FullName）。</summary>
public readonly record struct TagRef(string TagId, string Address, DataType DataType, int Length = 1);

/// <summary>驱动能力声明（与技术方案 §4.1 对齐）</summary>
/// <param name="SupportsBatchRead">支持批量读</param>
/// <param name="MaxBatchSize">单次批量上限（不带协议细分时的回退值）</param>
/// <param name="SupportsBlockRead">支持块读（可做相邻地址合并）</param>
/// <param name="SupportsSubscription">支持订阅推送</param>
/// <param name="MaxBlockReadWords">单次<b>字</b>块读最大字数（0 = 沿用 <see cref="MaxBatchSize"/>）</param>
/// <param name="MaxBlockReadBits">单次<b>位</b>块读最大点数（0 = 沿用 <see cref="MaxBatchSize"/>）</param>
/// <param name="AddressBlockBoundary">地址分段边界：跨越该数值的地址不并入同一块（0 = 无边界）</param>
/// <param name="WordOrder">原始块读字节的字序（协议口径）：合并块读按它把字节解码成数值</param>
public readonly record struct DriverCapabilities(
    bool SupportsBatchRead = true,
    int MaxBatchSize = 256,
    bool SupportsBlockRead = false,
    bool SupportsSubscription = false,
    int MaxBlockReadWords = 0,
    int MaxBlockReadBits = 0,
    int AddressBlockBoundary = 0,
    WordOrder WordOrder = WordOrder.DCBA
)
{
    /// <summary>单次字块读的有效上限</summary>
    public int EffectiveMaxBlockWords => MaxBlockReadWords > 0 ? MaxBlockReadWords : MaxBatchSize;

    /// <summary>单次位块读的有效上限</summary>
    public int EffectiveMaxBlockBits => MaxBlockReadBits > 0 ? MaxBlockReadBits : MaxBatchSize;
}
