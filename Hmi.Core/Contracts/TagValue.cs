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
public readonly record struct DriverCapabilities(
    bool SupportsBatchRead = true,
    int MaxBatchSize = 256,
    bool SupportsBlockRead = false,
    bool SupportsSubscription = false
);
