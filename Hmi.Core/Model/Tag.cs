using System.Text.Json.Serialization;

namespace Hmi.Core;

/// <summary>变量定义</summary>
public sealed class Tag
{
    /// <summary>所属变量表（分组）名；虚拟 Tag（直接地址模式）为 null。加载时由 Project 反向填充，不序列化持久化。</summary>
    [JsonIgnore]
    public string? GroupName { get; set; }

    /// <summary>运行时全局唯一 Key：分组名.变量名（如 IO.Start）；无分组时退化为纯变量名（虚拟 Tag 场景）。</summary>
    [JsonIgnore]
    public string FullName => string.IsNullOrEmpty(GroupName) ? Name : $"{GroupName}.{Name}";

    public string Name { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string Address { get; set; } = "";
    public DataType DataType { get; set; } = DataType.Int16;
    public AccessMode Access { get; set; } = AccessMode.ReadWrite;
    public ScanClass Scan { get; set; } = ScanClass.Normal;
    public double Scale { get; set; } = 1;
    public double Offset { get; set; } = 0;
    public string? Unit { get; set; }
    public string? Comment { get; set; }
    public object? InitialValue { get; set; }
}
