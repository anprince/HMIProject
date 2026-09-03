namespace HslCommunication.ShModbusPro;

/// <summary>
/// SHModbusPro 协议常量：扩展功能码、数据区代号与帧格式常量。
/// 参考信捷 INTERNAL 协议：帧格式 MBAP头(6字节) + [Station, FuncCode, DataCode, Addr24(3字节), Length(2字节), ByteCount, Data]。
/// </summary>
public static class ShModbusProConst
{
    /// <summary>读取位（bool）数据的功能码（0x1E）</summary>
    public const byte ReadBoolCode = 30;

    /// <summary>写入位（bool）数据的功能码（0x1F）</summary>
    public const byte WriteBoolCode = 31;

    /// <summary>读取字（word）数据的功能码（0x20）</summary>
    public const byte ReadWordCode = 32;

    /// <summary>写入字（word）数据的功能码（0x21）</summary>
    public const byte WriteWordCode = 33;

    // ─── 数据区代号（DataCode） ───

    /// <summary>X 输入继电器区（位），地址用八进制</summary>
    public const byte DataCodeX = 1;

    /// <summary>Y 输出继电器区（位），地址用八进制</summary>
    public const byte DataCodeY = 2;

    /// <summary>M 中间继电器区（位），地址用十进制</summary>
    public const byte DataCodeM = 3;

    /// <summary>D 数据寄存器区（字），地址用十进制</summary>
    public const byte DataCodeD = 128;

    // ─── 区间量程 ───

    /// <summary>D/M 区 24 位地址满量程（0 ~ 16,777,215）</summary>
    public const int MaxAddress = 0xFFFFFF;

    /// <summary>X/Y 位区量程（0 ~ 1,048,575，即 1M 位）</summary>
    public const int XyCapacity = 0xFFFFF + 1;

    /// <summary>单次读取/写入字数据的最大长度（与信捷 INTERNAL 一致）</summary>
    public const int MaxWordLength = 125;

    /// <summary>单次读取/写入位数据的最大长度（与信捷 INTERNAL 一致）</summary>
    public const int MaxBoolLength = 2000;
}
