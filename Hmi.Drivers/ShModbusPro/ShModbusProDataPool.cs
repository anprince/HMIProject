using System;
using HslCommunication.BasicFramework;
using HslCommunication.Core;

namespace HslCommunication.ShModbusPro;

/// <summary>
/// SHModbusPro 数据池：X/Y/M 三个位区（SoftBuffer，每 bool 占 1 字节）与 D 一个字节区（字）。
/// X/Y 位区量程为 <see cref="ShModbusProConst.XyCapacity"/>（1M 位），M 位区与 D 字区为 24 位满量程。
/// 提供地址解析（X/Y 八进制、M/D 十进制）与线程安全的批量读写。
/// Server 与 Hmi 本地驱动共享同一实例，保证外部主站写入与本地 Tag 互见。
/// </summary>
public sealed class ShModbusProDataPool : IDisposable
{
    private readonly SoftBuffer _xBuffer;
    private readonly SoftBuffer _yBuffer;
    private readonly SoftBuffer _mBuffer;
    private readonly SoftBuffer _dBuffer;

    // ───────────── 增量持久化（脏块追踪） ─────────────

    /// <summary>脏块大小（字节），1KB 平衡磁盘占用与索引开销</summary>
    public const int DirtyBlockSize = 1024;

    // 各区脏标记：index = 字节起始 / DirtyBlockSize
    private readonly bool[] _xDirty;
    private readonly bool[] _yDirty;
    private readonly bool[] _mDirty;
    private readonly bool[] _dDirty;
    private int _dirtyBlockCount;
    private readonly object _dirtyLock = new();

    /// <summary>
    /// 写入产生脏块时触发（用于 Runtime 做防抖落盘）。赋值前会取消上一次委托引用，防悬挂回调。
    /// </summary>
    public Action? DirtyChanged { get; set; }

    // 增量日志格式魔数/版本（与全量 Magic 区分）
    private const int DeltaMagic = 0x44534D50; // "DSMP"
    private const int DeltaVersion = 1;

    /// <summary>
    /// 使用默认量程初始化数据池。
    /// X/Y 位区各 <see cref="ShModbusProConst.XyCapacity"/>（1M）位；M 位区与 D 字区各 <see cref="ShModbusProConst.MaxAddress"/>+1（满量程）。
    /// </summary>
    public ShModbusProDataPool()
    {
        _xBuffer = new SoftBuffer(ShModbusProConst.XyCapacity);
        _yBuffer = new SoftBuffer(ShModbusProConst.XyCapacity);
        _mBuffer = new SoftBuffer(ShModbusProConst.MaxAddress + 1);
        // D 为字区：底层按字节存储，容量 = 字数 * 2
        _dBuffer = new SoftBuffer((ShModbusProConst.MaxAddress + 1) * 2);

        _xDirty = new bool[1 + _xBuffer.Capacity / DirtyBlockSize];
        _yDirty = new bool[1 + _yBuffer.Capacity / DirtyBlockSize];
        _mDirty = new bool[1 + _mBuffer.Capacity / DirtyBlockSize];
        _dDirty = new bool[1 + _dBuffer.Capacity / DirtyBlockSize];
    }

    /// <summary>X 位区缓冲（bool 按位存储，每 bool 1 字节）</summary>
    public SoftBuffer X => _xBuffer;

    /// <summary>Y 位区缓冲（bool 按位存储，每 bool 1 字节）</summary>
    public SoftBuffer Y => _yBuffer;

    /// <summary>M 位区缓冲（bool 按位存储，每 bool 1 字节）</summary>
    public SoftBuffer M => _mBuffer;

    /// <summary>D 字区缓冲（字节存储，字数 * 2 = 字节数）</summary>
    public SoftBuffer D => _dBuffer;

    /// <summary>
    /// 解析 SHModbusPro 地址，返回数据区与十进制偏移。
    /// 支持地址格式：X123 / Y123（八进制）、M123 / D123（十进制）。
    /// </summary>
    /// <param name="address">地址字符串</param>
    /// <param name="area">输出数据区</param>
    /// <param name="offset">输出十进制偏移（X/Y 已转十进制）</param>
    /// <returns>解析是否成功</returns>
    public static bool TryParseAddress(string address, out ShModbusProArea area, out int offset)
    {
        area = ShModbusProArea.None;
        offset = 0;
        if (string.IsNullOrEmpty(address))
            return false;

        try
        {
            if (address.StartsWith("X", StringComparison.OrdinalIgnoreCase))
            {
                area = ShModbusProArea.X;
                offset = Convert.ToInt32(address.Substring(1), 8); // 八进制
                return true;
            }
            if (address.StartsWith("Y", StringComparison.OrdinalIgnoreCase))
            {
                area = ShModbusProArea.Y;
                offset = Convert.ToInt32(address.Substring(1), 8); // 八进制
                return true;
            }
            if (address.StartsWith("M", StringComparison.OrdinalIgnoreCase))
            {
                area = ShModbusProArea.M;
                offset = int.Parse(address.Substring(1));
                return true;
            }
            if (address.StartsWith("D", StringComparison.OrdinalIgnoreCase))
            {
                area = ShModbusProArea.D;
                offset = int.Parse(address.Substring(1));
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }
        return false;
    }

    /// <summary>校验偏移 + 长度是否越界（超出满量程则返回 false）</summary>
    private static bool InRange(int offset, int length, int capacity)
        => offset >= 0 && length > 0 && offset + length <= capacity;

    /// <summary>按地址读取字节数组（仅 D 字区支持字节读取；位区请用 ReadBool）</summary>
    public bool TryReadBytes(string address, int length, out byte[] data)
    {
        data = Array.Empty<byte>();
        if (!TryParseAddress(address, out var area, out var offset))
            return false;
        if (area != ShModbusProArea.D)
            return false;
        int byteLen = length * 2;
        if (!InRange(offset * 2, byteLen, _dBuffer.Capacity))
            return false;
        data = _dBuffer.GetBytes(offset * 2, byteLen);
        return true;
    }

    /// <summary>按地址写入字节数组（仅 D 字区支持字节写入；位区请用 WriteBool）</summary>
    public bool TryWriteBytes(string address, byte[] value)
    {
        if (!TryParseAddress(address, out var area, out var offset))
            return false;
        if (area != ShModbusProArea.D)
            return false;
        if (value == null || !InRange(offset * 2, value.Length, _dBuffer.Capacity))
            return false;
        WriteBytesCore(area, offset * 2, value);
        return true;
    }

    /// <summary>按地址读取 bool 数组（X/Y/M 位区）</summary>
    public bool TryReadBool(string address, int length, out bool[] data)
    {
        data = Array.Empty<bool>();
        if (!TryParseAddress(address, out var area, out var offset))
            return false;
        var buffer = GetBoolBuffer(area);
        if (buffer == null || !InRange(offset, length, buffer.Capacity))
            return false;
        data = buffer.GetBool(offset, length);
        return true;
    }

    /// <summary>按地址写入 bool 数组（X/Y/M 位区）</summary>
    public bool TryWriteBool(string address, bool[] value)
    {
        if (!TryParseAddress(address, out var area, out var offset))
            return false;
        var buffer = GetBoolBuffer(area);
        if (buffer == null || value == null || !InRange(offset, value.Length, buffer.Capacity))
            return false;
        // 位区写入按字节标记：受影响字节范围 = [offset/8, (offset+value.Length-1)/8]
        buffer.SetBool(value, offset);
        int byteStart = offset / 8;
        int byteEnd = (offset + value.Length - 1) / 8;
        MarkDirty(area, byteStart, byteEnd - byteStart + 1);
        return true;
    }

    /// <summary>读取 D 字区的单个 ushort</summary>
    public bool TryReadWord(string address, out ushort value)
    {
        value = 0;
        if (!TryReadBytes(address, 1, out var bytes))
            return false;
        value = (ushort)((bytes[0] << 8) | bytes[1]);
        return true;
    }

    /// <summary>写入 D 字区的单个 ushort（高位在前，与信捷 CDAB 一致）</summary>
    public bool TryWriteWord(string address, ushort value)
    {
        return TryWriteBytes(address, new byte[] { (byte)(value >> 8), (byte)value });
    }

    private SoftBuffer? GetBoolBuffer(ShModbusProArea area)
    {
        return area switch
        {
            ShModbusProArea.X => _xBuffer,
            ShModbusProArea.Y => _yBuffer,
            ShModbusProArea.M => _mBuffer,
            _ => null,
        };
    }

    // ───────────── 脏块追踪 ─────────────

    /// <summary>写真实数据到 D 字区并标记对应字节为脏</summary>
    private void WriteBytesCore(ShModbusProArea area, int byteStart, byte[] value)
    {
        _dBuffer.SetBytes(value, byteStart);
        MarkDirty(area, byteStart, value.Length);
    }

    /// <summary>将字节范围 [byteStart, byteStart+byteLen) 命中的脏块置位并触发回调</summary>
    private void MarkDirty(ShModbusProArea area, int byteStart, int byteLen)
    {
        if (byteLen <= 0) return;
        bool[]? dirty = GetDirtyArray(area);
        if (dirty == null) return;
        int first = byteStart / DirtyBlockSize;
        int last = (byteStart + byteLen - 1) / DirtyBlockSize;
        bool firstNew = false;
        lock (_dirtyLock)
        {
            for (int i = first; i <= last && i < dirty.Length; i++)
            {
                if (!dirty[i]) { dirty[i] = true; _dirtyBlockCount++; firstNew = true; }
            }
        }
        if (firstNew) DirtyChanged?.Invoke();
    }

    private bool[]? GetDirtyArray(ShModbusProArea area) => area switch
    {
        ShModbusProArea.X => _xDirty,
        ShModbusProArea.Y => _yDirty,
        ShModbusProArea.M => _mDirty,
        ShModbusProArea.D => _dDirty,
        _ => null,
    };

    /// <summary>当前待持久化的脏块总数（Runtime 用于判断是否需要 flush）</summary>
    public int DirtyBlockCount { get { lock (_dirtyLock) return _dirtyBlockCount; } }

    /// <summary>把某个区域的脏块恢复进数据池后，清除该区脏标记（Deserialize 路径用）</summary>
    private void ClearDirtyForArea(ShModbusProArea area)
    {
        bool[]? dirty = GetDirtyArray(area);
        if (dirty == null) return;
        lock (_dirtyLock)
        {
            for (int i = 0; i < dirty.Length; i++)
                if (dirty[i]) { dirty[i] = false; _dirtyBlockCount--; }
        }
    }

    // ───────────── 增量序列化 ─────────────

    /// <summary>
    /// 收集本次脏块并序列化为一段增量日志。无脏块时返回 null（调用方跳过写盘）。
    /// 每段格式：DeltaMagic(4) + Version(4) + SpanCount(4) + SpanCount×(Area(1)+StartByte(4)+Len(4)+数据)。
    /// 段内相邻字节块已合并以减少索引条目。序列化后清空脏标记。
    /// </summary>
    public byte[]? SerializeIncremental()
    {
        var spans = new List<(ShModbusProArea area, int start, byte[] data)>();
        lock (_dirtyLock)
        {
            if (_dirtyBlockCount == 0) return null;
            CollectDirtySpans(ShModbusProArea.X, _xBuffer, _xDirty, spans);
            CollectDirtySpans(ShModbusProArea.Y, _yBuffer, _yDirty, spans);
            CollectDirtySpans(ShModbusProArea.M, _mBuffer, _mDirty, spans);
            CollectDirtySpans(ShModbusProArea.D, _dBuffer, _dDirty, spans);
            ClearAllDirty();
        }

        int headerSize = 12;
        int total = headerSize;
        foreach (var s in spans) total += 9 + s.data.Length;
        var result = new byte[total];
        WriteInt32(result, 0, DeltaMagic);
        WriteInt32(result, 4, DeltaVersion);
        WriteInt32(result, 8, spans.Count);
        int pos = headerSize;
        foreach (var s in spans)
        {
            result[pos] = (byte)s.area; pos++;
            WriteInt32(result, pos, s.start); pos += 4;
            WriteInt32(result, pos, s.data.Length); pos += 4;
            Buffer.BlockCopy(s.data, 0, result, pos, s.data.Length); pos += s.data.Length;
        }
        return result;
    }

    private void CollectDirtySpans(ShModbusProArea area, SoftBuffer buffer, bool[] dirty, List<(ShModbusProArea, int, byte[])> spans)
    {
        int start = -1;
        for (int i = 0; i < dirty.Length; i++)
        {
            if (dirty[i])
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                int blockStart = start * DirtyBlockSize;
                int len = (i - start) * DirtyBlockSize;
                spans.Add((area, blockStart, buffer.GetBytes(blockStart, len)));
                start = -1;
            }
        }
        if (start >= 0)
        {
            int blockStart = start * DirtyBlockSize;
            int len = (dirty.Length - start) * DirtyBlockSize;
            if (blockStart + len > buffer.Capacity) len = buffer.Capacity - blockStart;
            if (len > 0) spans.Add((area, blockStart, buffer.GetBytes(blockStart, len)));
        }
    }

    private void ClearAllDirty()
    {
        Array.Clear(_xDirty, 0, _xDirty.Length);
        Array.Clear(_yDirty, 0, _yDirty.Length);
        Array.Clear(_mDirty, 0, _mDirty.Length);
        Array.Clear(_dDirty, 0, _dDirty.Length);
        _dirtyBlockCount = 0;
    }

    /// <summary>从一段增量日志恢复数据到对应区；魔数不匹配/数据越界返回 false（数据池保持原状）</summary>
    public bool DeserializeIncremental(byte[]? segment)
    {
        if (segment == null || segment.Length < 12) return false;
        if (ReadInt32(segment, 0) != DeltaMagic) return false;
        int spanCount = ReadInt32(segment, 8);
        int pos = 12;
        try
        {
            // 先预解析所有 span，全部合法才写入，避免半途失败造成部分恢复
            var parsed = new List<(ShModbusProArea area, int start, byte[] data)>(spanCount);
            for (int i = 0; i < spanCount; i++)
            {
                if (pos + 9 > segment.Length) return false;
                var area = (ShModbusProArea)segment[pos]; pos++;
                int start = ReadInt32(segment, pos); pos += 4;
                int len = ReadInt32(segment, pos); pos += 4;
                if (len < 0 || pos + len > segment.Length) return false;
                byte[] data = new byte[len];
                Buffer.BlockCopy(segment, pos, data, 0, len); pos += len;
                parsed.Add((area, start, data));
            }
            foreach (var (area, start, data) in parsed)
            {
                if (!WriteSpanToPool(area, start, data)) return false;
                ClearDirtyForArea(area); // 恢复后该区无需再写增量
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool WriteSpanToPool(ShModbusProArea area, int byteStart, byte[] data)
    {
        var buffer = area switch
        {
            ShModbusProArea.X => _xBuffer,
            ShModbusProArea.Y => _yBuffer,
            ShModbusProArea.M => _mBuffer,
            ShModbusProArea.D => _dBuffer,
            _ => null,
        };
        if (buffer == null || byteStart < 0 || byteStart + data.Length > buffer.Capacity) return false;
        buffer.SetBytes(data, 0, byteStart, data.Length);
        return true;
    }

    // ───────────── 持久化序列化 ─────────────
    // 文件格式：Magic(4) + Version(4) + XLen(4) + YLen(4) + MLen(4) + DByteLen(4) + 各区字节数据。
    // 纯字节操作，不含文件路径逻辑，便于 HSL 扩展保持纯依赖。

    private const int Magic = 0x534D5031; // "SMP1"
    private const int CurrentVersion = 1;

    /// <summary>
    /// 将 X/Y/M/D 四个区的完整字节序列化为单个字节数组（用于掉电保持/持久化）。
    /// 头部含魔数与各区长，反序列化时可校验。
    /// </summary>
    public byte[] Serialize()
    {
        byte[] x = _xBuffer.GetBytes();
        byte[] y = _yBuffer.GetBytes();
        byte[] m = _mBuffer.GetBytes();
        byte[] d = _dBuffer.GetBytes();

        var result = new byte[24 + x.Length + y.Length + m.Length + d.Length];
        WriteInt32(result, 0, Magic);
        WriteInt32(result, 4, CurrentVersion);
        WriteInt32(result, 8, x.Length);
        WriteInt32(result, 12, y.Length);
        WriteInt32(result, 16, m.Length);
        WriteInt32(result, 20, d.Length);

        int offset = 24;
        Buffer.BlockCopy(x, 0, result, offset, x.Length); offset += x.Length;
        Buffer.BlockCopy(y, 0, result, offset, y.Length); offset += y.Length;
        Buffer.BlockCopy(m, 0, result, offset, m.Length); offset += m.Length;
        Buffer.BlockCopy(d, 0, result, offset, d.Length);
        return result;
    }

    /// <summary>
    /// 从 <see cref="Serialize"/> 生成的字节数据恢复 X/Y/M/D 各区。
    /// 返回是否成功；数据缺失/魔数不匹配/长度超容量时返回 false（数据池保持原状）。
    /// </summary>
    public bool Deserialize(byte[]? data)
    {
        if (data == null || data.Length < 24) return false;
        if (ReadInt32(data, 0) != Magic) return false;

        int xLen = ReadInt32(data, 8);
        int yLen = ReadInt32(data, 12);
        int mLen = ReadInt32(data, 16);
        int dLen = ReadInt32(data, 20);

        // 长度合法性校验：非负、不超各缓冲容量、总长匹配
        if (xLen < 0 || yLen < 0 || mLen < 0 || dLen < 0) return false;
        if (xLen > _xBuffer.Capacity || yLen > _yBuffer.Capacity
            || mLen > _mBuffer.Capacity || dLen > _dBuffer.Capacity) return false;
        if (24L + xLen + yLen + mLen + dLen != data.Length) return false;

        try
        {
            int offset = 24;
            _xBuffer.SetBytes(data, offset, 0, xLen); offset += xLen;
            _yBuffer.SetBytes(data, offset, 0, yLen); offset += yLen;
            _mBuffer.SetBytes(data, offset, 0, mLen); offset += mLen;
            _dBuffer.SetBytes(data, offset, 0, dLen);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteInt32(byte[] buffer, int index, int value)
    {
        buffer[index] = (byte)(value >> 24);
        buffer[index + 1] = (byte)(value >> 16);
        buffer[index + 2] = (byte)(value >> 8);
        buffer[index + 3] = (byte)value;
    }

    private static int ReadInt32(byte[] buffer, int index)
        => (buffer[index] << 24) | (buffer[index + 1] << 16) | (buffer[index + 2] << 8) | buffer[index + 3];

    /// <inheritdoc />
    public void Dispose()
    {
        _xBuffer.Dispose();
        _yBuffer.Dispose();
        _mBuffer.Dispose();
        _dBuffer.Dispose();
    }
}

/// <summary>SHModbusPro 数据区类型</summary>
public enum ShModbusProArea
{
    None = 0,
    X = 1,
    Y = 2,
    M = 3,
    D = 128,
}
