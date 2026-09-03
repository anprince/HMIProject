using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HslCommunication.BasicFramework;
using HslCommunication.Core;
using HslCommunication.Core.Device;
using HslCommunication.Core.IMessage;
using HslCommunication.ModBus;

namespace HslCommunication.ShModbusPro;

/// <summary>
/// SHModbusPro 客户端：参考信捷 XinJEInternalNet，用扩展功能码 30/31/32/33 + DataCode + 24 位地址
/// 组帧/解帧，读写 X/Y/M/D 数据区。地址格式与 server 一致（X/Y 八进制、M/D 十进制）。
/// </summary>
public sealed class ShModbusProClient : DeviceTcpNet
{
    private readonly SoftIncrementCount _messageId;
    private byte _station;

    /// <summary>获取或设置默认站号（读写时也可在地址前加 "s=站号;" 动态指定）</summary>
    public byte Station
    {
        get => _station;
        set => _station = value;
    }

    /// <summary>获取协议自增的消息号</summary>
    public SoftIncrementCount MessageId => _messageId;

    /// <summary>实例化默认客户端</summary>
    public ShModbusProClient() : base()
    {
        _messageId = new SoftIncrementCount(65535L, 0L);
        _station = 1;
        WordLength = 1;
        ByteTransform = new RegularByteTransform(DataFormat.CDAB);
    }

    /// <summary>指定服务器地址、端口、站号初始化</summary>
    public ShModbusProClient(string ipAddress, int port = 502, byte station = 1) : this()
    {
        IpAddress = ipAddress;
        Port = port;
        _station = station;
    }

    /// <inheritdoc />
    protected override INetMessage GetNewNetMessage() => new ModbusTcpMessage();

    /// <inheritdoc />
    public override byte[] PackCommandWithHeader(byte[] command)
        => ModbusInfo.PackCommandToTcp(command, (ushort)_messageId.GetCurrentValue());

    /// <inheritdoc />
    public override OperateResult<byte[]> UnpackResponseContent(byte[] send, byte[] response)
        => ModbusInfo.ExtractActualData(ModbusInfo.ExplodeTcpCommandToCore(response));

    /// <inheritdoc />
    public override string ToString() => $"ShModbusProClient[{IpAddress}:{Port}]";

    // ───────────── 读取 ─────────────

    /// <summary>读取字数据（D 区）</summary>
    public override OperateResult<byte[]> Read(string address, ushort length)
    {
        var cmd = BuildReadCommand(address, length, isBit: false);
        if (!cmd.IsSuccess)
            return OperateResult.CreateFailedResult<byte[]>(cmd);
        return ReadFromCoreServer(cmd.Content);
    }

    /// <summary>读取位数据（X/Y/M 区）</summary>
    public override OperateResult<bool[]> ReadBool(string address, ushort length)
    {
        var cmd = BuildReadCommand(address, length, isBit: true);
        if (!cmd.IsSuccess)
            return OperateResult.CreateFailedResult<bool[]>(cmd);
        var read = ReadFromCoreServer(cmd.Content);
        if (!read.IsSuccess)
            return OperateResult.CreateFailedResult<bool[]>(read);
        return OperateResult.CreateSuccessResult(read.Content.ToBoolArray().SelectBegin(length));
    }

    /// <summary>读取单个字（D 区），返回 ushort</summary>
    public OperateResult<ushort> ReadWord(string address)
    {
        var bytes = Read(address, 1);
        if (!bytes.IsSuccess)
            return OperateResult.CreateFailedResult<ushort>(bytes);
        return OperateResult.CreateSuccessResult((ushort)((bytes.Content[0] << 8) | bytes.Content[1]));
    }

    /// <summary>读取单个位（X/Y/M 区）</summary>
    public OperateResult<bool> ReadBoolOne(string address)
    {
        var values = ReadBool(address, 1);
        if (!values.IsSuccess)
            return OperateResult.CreateFailedResult<bool>(values);
        return OperateResult.CreateSuccessResult(values.Content[0]);
    }

    // ───────────── 写入 ─────────────

    /// <summary>写入字数据（D 区）</summary>
    public override OperateResult Write(string address, byte[] value)
    {
        var cmd = BuildWriteWordCommand(address, value);
        if (!cmd.IsSuccess)
            return cmd;
        return ReadFromCoreServer(cmd.Content);
    }

    /// <summary>写入位数据（X/Y/M 区）</summary>
    public override OperateResult Write(string address, bool[] value)
    {
        var cmd = BuildWriteBoolCommand(address, value);
        if (!cmd.IsSuccess)
            return cmd;
        return ReadFromCoreServer(cmd.Content);
    }

    /// <summary>写入单个字（D 区）</summary>
    public OperateResult WriteWord(string address, ushort value)
        => Write(address, new[] { (byte)(value >> 8), (byte)value });

    /// <summary>写入单个位（X/Y/M 区）</summary>
    public OperateResult WriteBool(string address, bool value)
        => Write(address, new[] { value });

    // ───────────── 异步 ─────────────

    /// <inheritdoc />
    public override async Task<OperateResult<byte[]>> ReadAsync(string address, ushort length)
    {
        var cmd = BuildReadCommand(address, length, isBit: false);
        if (!cmd.IsSuccess)
            return OperateResult.CreateFailedResult<byte[]>(cmd);
        return await ReadFromCoreServerAsync(cmd.Content);
    }

    /// <inheritdoc />
    public override async Task<OperateResult<bool[]>> ReadBoolAsync(string address, ushort length)
    {
        var cmd = BuildReadCommand(address, length, isBit: true);
        if (!cmd.IsSuccess)
            return OperateResult.CreateFailedResult<bool[]>(cmd);
        var read = await ReadFromCoreServerAsync(cmd.Content);
        if (!read.IsSuccess)
            return OperateResult.CreateFailedResult<bool[]>(read);
        return OperateResult.CreateSuccessResult(read.Content.ToBoolArray().SelectBegin(length));
    }

    /// <inheritdoc />
    public override async Task<OperateResult> WriteAsync(string address, byte[] value)
    {
        var cmd = BuildWriteWordCommand(address, value);
        if (!cmd.IsSuccess)
            return cmd;
        return await ReadFromCoreServerAsync(cmd.Content);
    }

    /// <inheritdoc />
    public override async Task<OperateResult> WriteAsync(string address, bool[] value)
    {
        var cmd = BuildWriteBoolCommand(address, value);
        if (!cmd.IsSuccess)
            return cmd;
        return await ReadFromCoreServerAsync(cmd.Content);
    }

    // ───────────── 组帧 ─────────────

    /// <summary>构建读取核心报文（无 MBAP 头）：[Station, FuncCode, DataCode, Addr24(3), Length(2)]</summary>
    private OperateResult<byte[]> BuildReadCommand(string address, ushort length, bool isBit)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return new OperateResult<byte[]>($"Unsupported address: {address}");
        var (code, dataCode) = isBit
            ? (ShModbusProConst.ReadBoolCode, ToBoolDataCode(area))
            : (ShModbusProConst.ReadWordCode, ToWordDataCode(area));
        if (dataCode == 0)
            return new OperateResult<byte[]>($"Area {area} does not support {(isBit ? "bool" : "word")} read");

        byte[] frame = new byte[8];
        frame[0] = ResolveStation(address);
        frame[1] = code;
        frame[2] = dataCode;
        frame[3] = (byte)(offset >> 16);
        frame[4] = (byte)(offset >> 8);
        frame[5] = (byte)offset;
        frame[6] = (byte)(length >> 8);
        frame[7] = (byte)length;
        return OperateResult.CreateSuccessResult(frame);
    }

    /// <summary>构建写字核心报文：[Station, 33, DataCode, Addr24(3), Length(2), ByteCount, Data]</summary>
    private OperateResult<byte[]> BuildWriteWordCommand(string address, byte[] value)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return new OperateResult<byte[]>($"Unsupported address: {address}");
        if (area != ShModbusProArea.D)
            return new OperateResult<byte[]>($"Area {area} does not support word write");
        if (value == null || value.Length % 2 != 0)
            return new OperateResult<byte[]>("Word write data length must be even");

        byte[] frame = new byte[9 + value.Length];
        frame[0] = ResolveStation(address);
        frame[1] = ShModbusProConst.WriteWordCode;
        frame[2] = ShModbusProConst.DataCodeD;
        frame[3] = (byte)(offset >> 16);
        frame[4] = (byte)(offset >> 8);
        frame[5] = (byte)offset;
        int words = value.Length / 2;
        frame[6] = (byte)(words >> 8);
        frame[7] = (byte)words;
        frame[8] = (byte)value.Length;
        value.CopyTo(frame, 9);
        return OperateResult.CreateSuccessResult(frame);
    }

    /// <summary>构建写位核心报文：[Station, 31, DataCode, Addr24(3), Length(2), ByteCount, 位打包数据]</summary>
    private OperateResult<byte[]> BuildWriteBoolCommand(string address, bool[] value)
    {
        if (!ShModbusProDataPool.TryParseAddress(address, out var area, out var offset))
            return new OperateResult<byte[]>($"Unsupported address: {address}");
        var dataCode = ToBoolDataCode(area);
        if (dataCode == 0)
            return new OperateResult<byte[]>($"Area {area} does not support bool write");
        if (value == null)
            return new OperateResult<byte[]>("Bool write data cannot be null");

        byte[] packed = value.ToByteArray();
        byte[] frame = new byte[9 + packed.Length];
        frame[0] = ResolveStation(address);
        frame[1] = ShModbusProConst.WriteBoolCode;
        frame[2] = dataCode;
        frame[3] = (byte)(offset >> 16);
        frame[4] = (byte)(offset >> 8);
        frame[5] = (byte)offset;
        frame[6] = (byte)(value.Length >> 8);
        frame[7] = (byte)value.Length;
        frame[8] = (byte)packed.Length;
        packed.CopyTo(frame, 9);
        return OperateResult.CreateSuccessResult(frame);
    }

    private static byte ToBoolDataCode(ShModbusProArea area) => area switch
    {
        ShModbusProArea.X => ShModbusProConst.DataCodeX,
        ShModbusProArea.Y => ShModbusProConst.DataCodeY,
        ShModbusProArea.M => ShModbusProConst.DataCodeM,
        _ => 0,
    };

    private static byte ToWordDataCode(ShModbusProArea area) => area switch
    {
        ShModbusProArea.D => ShModbusProConst.DataCodeD,
        _ => 0,
    };

    /// <summary>解析地址前缀的站号（"s=站号;地址"），无前缀用默认站号</summary>
    private byte ResolveStation(string address)
    {
        int idx = address.IndexOf("s=", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int semi = address.IndexOf(';', idx + 2);
            if (semi > idx)
            {
                if (byte.TryParse(address.Substring(idx + 2, semi - idx - 2), out var st))
                    return st;
            }
        }
        return _station;
    }
}
