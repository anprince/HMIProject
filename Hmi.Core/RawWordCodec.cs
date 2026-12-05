namespace Hmi.Core;

/// <summary>
/// 多字节数值在原始字节流里的字序，与 HslCommunication 的 <c>DataFormat</c> 同义
/// （命名沿用 HSL 的 ABCD/CDAB/DCBA，便于对照源码）。
/// </summary>
/// <remarks>
/// 判定依据全部来自 ShLIb 内的 HSL 源码（各 PLC 网类的 <c>ByteTransform</c> 设置）：
/// <list type="bullet">
/// <item><c>XinJEInternalNet</c> / <c>InovanceTcpNet</c> / <c>ModbusTcpNet</c> → <c>DataFormat.CDAB</c></item>
/// <item><c>InovanceEasyNet</c>（Easy 原生协议 12939）→ 小端直读，按 <c>DCBA</c> 处理（待真机复核）</item>
/// <item><c>MelsecA1ENet</c> / <c>MelsecMcNet</c> / <c>PanasonicMewtocolOverTcp</c> → <c>RegularByteTransform()</c>，默认 <c>DCBA</c></item>
/// <item><c>SiemensS7Net</c> → <c>ReverseBytesTransform()</c>，即 <c>DataFormat.ABCD</c></item>
/// </list>
/// 语义（以 <c>RegularByteTransform</c> 的实现为准）：
/// <c>TransInt16</c> = 先按格式重排字节、再 <c>BitConverter</c>（小端）解码；<c>TransByte(short)</c> 反向同理。
/// </remarks>
public enum WordOrder
{
    /// <summary>DCBA：纯小端（等价 <c>BitConverter</c> 口径）。三菱/松下等沿用。</summary>
    DCBA = 0,

    /// <summary>CDAB：字内大端、多字类型低字在前 —— 信捷内部协议、汇川、Modbus TCP。</summary>
    CDAB = 1,

    /// <summary>ABCD：纯大端（整值字节逆序）—— 西门子 S7。</summary>
    ABCD = 2,
}

/// <summary>
/// 按字序在原始字节与数值之间转换。
/// </summary>
/// <remarks>
/// 合并块读（<c>PollEngine</c>）拿到的是一段**协议原始字节**，块内数值类型由变量表声明，
/// 两者口径必须一致：字序搞反会把值解成字节互换的数值（实测：信捷写 1234 读回 -11772）。
/// 引擎、Hmi.PlcBench 的仿真端与端点探针共用本口径，避免各处漂移。
/// </remarks>
public static class RawWordCodec
{
    /// <summary>按字序取 16 位值（调用方保证 offset 起的 2 字节在界内）。</summary>
    public static short ToInt16(byte[] bytes, int offset, WordOrder order)
        => order == WordOrder.DCBA
            ? BitConverter.ToInt16(bytes, offset)
            : (short)Word16(bytes, offset);   // CDAB 与 ABCD 的字内序都是大端

    public static ushort ToUInt16(byte[] bytes, int offset, WordOrder order)
        => order == WordOrder.DCBA
            ? BitConverter.ToUInt16(bytes, offset)
            : (ushort)Word16(bytes, offset);

    public static int ToInt32(byte[] bytes, int offset, WordOrder order) => order switch
    {
        // 纯大端：高字节在前
        WordOrder.ABCD => (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3],
        // CDAB：低字在前，字内大端
        WordOrder.CDAB => Word16(bytes, offset) | (Word16(bytes, offset + 2) << 16),
        _ => BitConverter.ToInt32(bytes, offset),
    };

    public static uint ToUInt32(byte[] bytes, int offset, WordOrder order)
        => order == WordOrder.DCBA ? BitConverter.ToUInt32(bytes, offset) : (uint)ToInt32(bytes, offset, order);

    public static long ToInt64(byte[] bytes, int offset, WordOrder order) => order switch
    {
        WordOrder.ABCD => ((long)(int)((bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3]) << 32)
                          | (uint)((bytes[offset + 4] << 24) | (bytes[offset + 5] << 16) | (bytes[offset + 6] << 8) | bytes[offset + 7]),
        WordOrder.CDAB => (long)Word16(bytes, offset)
                          | ((long)Word16(bytes, offset + 2) << 16)
                          | ((long)Word16(bytes, offset + 4) << 32)
                          | ((long)Word16(bytes, offset + 6) << 48),
        _ => BitConverter.ToInt64(bytes, offset),
    };

    public static ulong ToUInt64(byte[] bytes, int offset, WordOrder order)
        => order == WordOrder.DCBA ? BitConverter.ToUInt64(bytes, offset) : (ulong)ToInt64(bytes, offset, order);

    public static float ToSingle(byte[] bytes, int offset, WordOrder order)
        => BitConverter.Int32BitsToSingle(ToInt32(bytes, offset, order));

    public static double ToDouble(byte[] bytes, int offset, WordOrder order)
        => BitConverter.Int64BitsToDouble(ToInt64(bytes, offset, order));

    /// <summary>按字序把 16 位值编码成 2 字节（仿真端与写入侧共用）。</summary>
    public static byte[] GetBytes(short value, WordOrder order)
        => order == WordOrder.DCBA
            ? BitConverter.GetBytes(value)
            : new[] { (byte)(value >> 8), (byte)value };

    /// <summary>一个字（16 位）按大端读取。</summary>
    private static int Word16(byte[] bytes, int offset) => (bytes[offset] << 8) | bytes[offset + 1];
}
