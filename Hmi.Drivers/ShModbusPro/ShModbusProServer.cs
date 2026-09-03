using System;
using HslCommunication.BasicFramework;
using HslCommunication.Core;
using HslCommunication.Core.Net;
using HslCommunication.Core.Pipe;
using HslCommunication.ModBus;

namespace HslCommunication.ShModbusPro;

/// <summary>
/// SHModbusPro 服务器：继承 <see cref="ModbusTcpServer"/>，同时支持
/// 1) 扩展功能码 30/31/32/33 + DataCode + 24 位地址读写 X/Y/M/D（信捷 INTERNAL 风格，满量程）；
/// 2) 标准 Modbus 功能码 01/02/03/04/05/06/15/16/22，映射到 X/Y/D 低段（标准地址 0 = X0/Y0/D0）。
/// 配置（端口/站号）由外部传入，server 不内置配置逻辑。
/// </summary>
public sealed class ShModbusProServer : ModbusTcpServer
{
    private readonly ShModbusProDataPool _pool;
    private readonly byte _station;

    /// <summary>
    /// 实例化服务器。端口经 <see cref="ServerStart(int, bool)"/> 或 <see cref="Port"/> 传入，站号用于扩展协议校验。
    /// </summary>
    /// <param name="pool">共享数据池（与 Hmi 驱动共用）</param>
    /// <param name="station">站号（默认 1）</param>
    public ShModbusProServer(ShModbusProDataPool pool, byte station = 1)
    {
        _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        _station = station;
        base.WordLength = 1;
        base.ByteTransform = new RegularByteTransform(DataFormat.CDAB);
    }

    /// <inheritdoc />
    public override string ToString() => $"ShModbusProServer[{base.Port}]";

    /// <summary>
    /// 入口：先处理扩展功能码 30/31/32/33，其余交给父类（父类会剥离 MBAP 头后调用 ReadFromModbusCore）。
    /// receive 为完整 MBAP 报文，功能码位于索引 7（索引 0~5 为 MBAP 头，索引 6 为站号）。
    /// </summary>
    protected override OperateResult<byte[]> ReadFromCoreServer(PipeSession session, byte[] receive)
    {
        if (receive.Length < 8)
            return new OperateResult<byte[]>($"Unknown data: {receive.ToHexString(' ')}");

        byte func = receive[7];
        if (func == ShModbusProConst.ReadBoolCode || func == ShModbusProConst.ReadWordCode)
            return OperateResult.CreateSuccessResult(ReadByCommand(receive));
        if (func == ShModbusProConst.WriteBoolCode || func == ShModbusProConst.WriteWordCode)
            return OperateResult.CreateSuccessResult(WriteByMessage(receive));

        return base.ReadFromCoreServer(session, receive);
    }

    /// <summary>
    /// 将扩展协议响应打包：成功时返回 9+data 字节（复制请求前 8 字节 + 字节数 + 数据）；
    /// 失败时返回 14 字节（错误码 + 状态位），与信捷 INTERNAL PackCommand 一致。
    /// </summary>
    private byte[] PackCommand(byte[] command, ushort status, byte[]? data)
    {
        if (data == null)
        {
            // 无数据返回：请求前 8 字节 + 长度位清零
            byte[] array = command.SelectBegin(14);
            array[4] = 0;
            array[5] = 8;
            if (status == 0)
                return array;
            array[7] = (byte)(array[7] + 128 + status);
            return array;
        }

        // 带数据返回
        byte[] array2 = new byte[9 + data.Length];
        Array.Copy(command, 0, array2, 0, 8);
        array2[4] = 0;
        array2[5] = (byte)(array2.Length - 6); // MBAP 长度字段（后续字节数）
        array2[8] = (byte)data.Length;          // 字节数
        data.CopyTo(array2, 9);
        return array2;
    }

    /// <summary>处理扩展读取（功能码 30 位 / 32 字）。command 为完整 MBAP 报文。</summary>
    private byte[] ReadByCommand(byte[] command)
    {
        // 站号校验（扩展协议）
        if (!base.StationDataIsolation && base.StationCheck && command[6] != _station)
            return PackCommand(command, 1, null);

        // 长度在索引 12~13（高字节在前）
        ushort length = (ushort)(command[12] * 256 + command[13]);
        int offset = command[9] * 65536 + command[10] * 256 + command[11]; // 24 位地址
        byte dataCode = command[8];
        byte func = command[7];

        try
        {
            if (func == ShModbusProConst.ReadWordCode)
            {
                if (length > ShModbusProConst.MaxWordLength)
                    return PackCommand(command, 1, null);
                return dataCode switch
                {
                    ShModbusProConst.DataCodeD => PackCommand(command, 0, _pool.D.GetBytes(offset * 2, length * 2)),
                    _ => PackCommand(command, 1, null),
                };
            }
            else // ReadBoolCode = 30
            {
                if (length > ShModbusProConst.MaxBoolLength)
                    return PackCommand(command, 1, null);
                return dataCode switch
                {
                    ShModbusProConst.DataCodeX => PackCommand(command, 0, _pool.X.GetBool(offset, length).ToByteArray()),
                    ShModbusProConst.DataCodeY => PackCommand(command, 0, _pool.Y.GetBool(offset, length).ToByteArray()),
                    ShModbusProConst.DataCodeM => PackCommand(command, 0, _pool.M.GetBool(offset, length).ToByteArray()),
                    _ => PackCommand(command, 1, null),
                };
            }
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "ReadByCommand", ex);
            return PackCommand(command, 1, null);
        }
    }

    /// <summary>处理扩展写入（功能码 31 位 / 33 字）。command 为完整 MBAP 报文。</summary>
    private byte[] WriteByMessage(byte[] command)
    {
        if (!base.EnableWrite)
            return PackCommand(command, 1, null);

        if (!base.StationDataIsolation && base.StationCheck && command[6] != _station)
            return PackCommand(command, 1, null);

        int offset = command[9] * 65536 + command[10] * 256 + command[11];
        byte dataCode = command[8];
        byte func = command[7];
        int byteCount = command[14]; // 数据字节数

        try
        {
            if (func == ShModbusProConst.WriteWordCode)
            {
                byte[] data = command.SelectMiddle(15, byteCount);
                return dataCode switch
                {
                    ShModbusProConst.DataCodeD => WriteWord(command, offset, data),
                    _ => PackCommand(command, 1, null),
                };
            }
            else // WriteBoolCode = 31
            {
                bool[] value = command.SelectMiddle(15, byteCount).ToBoolArray();
                return dataCode switch
                {
                    ShModbusProConst.DataCodeX => WriteBool(command, _pool.X, offset, value),
                    ShModbusProConst.DataCodeY => WriteBool(command, _pool.Y, offset, value),
                    ShModbusProConst.DataCodeM => WriteBool(command, _pool.M, offset, value),
                    _ => PackCommand(command, 1, null),
                };
            }
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteByMessage", ex);
            return PackCommand(command, 1, null);
        }
    }

    private byte[] WriteWord(byte[] command, int offset, byte[] data)
    {
        if (data == null || offset < 0 || offset * 2 + data.Length > _pool.D.Capacity)
            return PackCommand(command, 1, null);
        _pool.D.SetBytes(data, offset * 2);
        return PackCommand(command, 0, null);
    }

    private byte[] WriteBool(byte[] command, SoftBuffer buffer, int offset, bool[] value)
    {
        if (value == null || offset < 0 || offset + value.Length > buffer.Capacity)
            return PackCommand(command, 1, null);
        buffer.SetBool(value, offset);
        return PackCommand(command, 0, null);
    }

    // ───────────── 标准 Modbus 功能码映射 ─────────────
    // 覆盖父类 ReadFromModbusCore，把标准功能码重定向到 X/Y/D 区低段（标准地址 0~65535）。
    // modbusCore 为剥离 MBAP 后的核心报文：索引0=站号，索引1=功能码，索引2,3=地址，后续随功能码不同。
    // 映射：02→X、01/05/15→Y、03/04/06/16/22→D（04 与 03 读同一 D 内存）。
    // ─────────────────────────────────────────────────

    /// <inheritdoc />
    protected override byte[] ReadFromModbusCore(byte[] modbusCore)
    {
        if (modbusCore.Length < 2)
            return CreateExceptionBack(modbusCore, 1);

        byte func = modbusCore[1];
        return func switch
        {
            1  => ReadCoilOrDiscreteBack(modbusCore, ShModbusProArea.Y),   // 读线圈 → Y
            2  => ReadCoilOrDiscreteBack(modbusCore, ShModbusProArea.X),   // 读离散输入 → X
            3  => ReadRegisterBack(modbusCore, ShModbusProArea.D),         // 读保持寄存器 → D
            4  => ReadRegisterBack(modbusCore, ShModbusProArea.D),         // 读输入寄存器 → D（与 03 同一内存）
            5  => WriteOneCoilBack(modbusCore, ShModbusProArea.Y),         // 写单线圈 → Y
            6  => WriteOneRegisterBack(modbusCore, ShModbusProArea.D),     // 写单寄存器 → D
            15 => WriteCoilsBack(modbusCore, ShModbusProArea.Y),           // 写多线圈 → Y
            16 => WriteRegistersBack(modbusCore, ShModbusProArea.D),       // 写多寄存器 → D
            22 => WriteMaskRegisterBack(modbusCore, ShModbusProArea.D),    // 掩码写 → D
            _  => CreateExceptionBack(modbusCore, 1),
        };
    }

    // 读线圈/离散输入（01/02）：返回 [站, 功能码, 字节数, 位数据打包]
    private byte[] ReadCoilOrDiscreteBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            ushort qty = (ushort)(modbus[4] * 256 + modbus[5]);
            if (addr + qty > 65536)
                return CreateExceptionBack(modbus, 2);
            if (qty > 2040)
                return CreateExceptionBack(modbus, 3);

            bool[] values = ReadAreaBool(area, addr, qty);
            return CreateReadBack(modbus, SoftBasic.BoolArrayToByte(values));
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "ReadCoilOrDiscreteBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 读寄存器（03/04）：返回 [站, 功能码, 字节数, 寄存器数据]
    private byte[] ReadRegisterBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            ushort qty = (ushort)(modbus[4] * 256 + modbus[5]);
            if (addr + qty > 65536)
                return CreateExceptionBack(modbus, 2);
            if (qty > 127)
                return CreateExceptionBack(modbus, 3);

            byte[] content = _pool.D.GetBytes(addr * 2, qty * 2);
            return CreateReadBack(modbus, content);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "ReadRegisterBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 写单线圈（05）：echo 原帧
    private byte[] WriteOneCoilBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            if (!base.EnableWrite)
                return CreateExceptionBack(modbus, 4);
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            bool on = modbus[4] == 0xFF && modbus[5] == 0;
            WriteAreaBool(area, addr, new[] { on });
            return modbus.SelectBegin(6);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteOneCoilBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 写单寄存器（06）：echo 原帧
    private byte[] WriteOneRegisterBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            if (!base.EnableWrite)
                return CreateExceptionBack(modbus, 4);
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            _pool.D.SetBytes(new[] { modbus[4], modbus[5] }, addr * 2);
            return modbus.SelectBegin(6);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteOneRegisterBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 写多线圈（15）：echo [站, 15, 地址, 数量]
    private byte[] WriteCoilsBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            if (!base.EnableWrite)
                return CreateExceptionBack(modbus, 4);
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            ushort qty = (ushort)(modbus[4] * 256 + modbus[5]);
            if (addr + qty > 65536)
                return CreateExceptionBack(modbus, 2);
            if (qty > 2040)
                return CreateExceptionBack(modbus, 3);
            bool[] values = modbus.RemoveBegin(7).ToBoolArray(qty);
            WriteAreaBool(area, addr, values);
            return modbus.SelectBegin(6);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteCoilsBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 写多寄存器（16）：echo [站, 16, 地址, 数量]
    private byte[] WriteRegistersBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            if (!base.EnableWrite)
                return CreateExceptionBack(modbus, 4);
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            ushort qty = (ushort)(modbus[4] * 256 + modbus[5]);
            if (addr + qty > 65536)
                return CreateExceptionBack(modbus, 2);
            if (qty > 127)
                return CreateExceptionBack(modbus, 3);
            byte[] data = modbus.RemoveBegin(7);
            _pool.D.SetBytes(data, addr * 2);
            return modbus.SelectBegin(6);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteRegistersBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // 掩码写（22）：AND 后 OR，写回 D
    private byte[] WriteMaskRegisterBack(byte[] modbus, ShModbusProArea area)
    {
        try
        {
            if (!base.EnableWrite)
                return CreateExceptionBack(modbus, 4);
            ushort addr = (ushort)(modbus[2] * 256 + modbus[3]);
            ushort andMask = (ushort)(modbus[4] * 256 + modbus[5]);
            ushort orMask = (ushort)(modbus[6] * 256 + modbus[7]);
            byte[] cur = _pool.D.GetBytes(addr * 2, 2);
            int v = (cur[0] << 8) | cur[1];
            v = (v & andMask) | orMask;
            _pool.D.SetBytes(new byte[] { (byte)(v >> 8), (byte)v }, addr * 2);
            return modbus.SelectBegin(8);
        }
        catch (Exception ex)
        {
            base.LogNet?.WriteException(ToString(), "WriteMaskRegisterBack", ex);
            return CreateExceptionBack(modbus, 4);
        }
    }

    // ───────────── 标准区读写辅助 ─────────────

    private bool[] ReadAreaBool(ShModbusProArea area, int addr, int length)
    {
        return area switch
        {
            ShModbusProArea.X => _pool.X.GetBool(addr, length),
            ShModbusProArea.Y => _pool.Y.GetBool(addr, length),
            ShModbusProArea.M => _pool.M.GetBool(addr, length),
            _ => new bool[length],
        };
    }

    private void WriteAreaBool(ShModbusProArea area, int addr, bool[] values)
    {
        switch (area)
        {
            case ShModbusProArea.X: _pool.X.SetBool(values, addr); break;
            case ShModbusProArea.Y: _pool.Y.SetBool(values, addr); break;
            case ShModbusProArea.M: _pool.M.SetBool(values, addr); break;
        }
    }

    private byte[] CreateExceptionBack(byte[] modbusCore, byte error)
    {
        return new byte[]
        {
            modbusCore.Length > 0 ? modbusCore[0] : _station,
            (byte)((modbusCore.Length > 1 ? modbusCore[1] : 0) + 128),
            error
        };
    }

    private byte[] CreateReadBack(byte[] modbusCore, byte[] content)
    {
        byte[] result = new byte[3 + content.Length];
        result[0] = modbusCore[0];
        result[1] = modbusCore[1];
        result[2] = (byte)content.Length;
        content.CopyTo(result, 3);
        return result;
    }
}
