using Hmi.Core;
using Hmi.Drivers;
using HslCommunication.ShModbusPro;

namespace Hmi.Tests;

/// <summary>
/// SHModbusPro 扩展测试：地址解析、数据池读写、客户端组帧、Server-Client 互通、本地驱动读写与边界。
/// </summary>
public class ShModbusProTests
{
    // ───────────── 地址解析 ─────────────

    [Theory]
    [InlineData("X17", ShModbusProArea.X, 15)]   // 八进制 17 = 十进制 15
    [InlineData("Y10", ShModbusProArea.Y, 8)]     // 八进制 10 = 十进制 8
    [InlineData("M100", ShModbusProArea.M, 100)]  // 十进制
    [InlineData("D100", ShModbusProArea.D, 100)]  // 十进制
    public void ParseAddress_X_Y_Octal_M_D_Decimal(string address, ShModbusProArea expectedArea, int expectedOffset)
    {
        Assert.True(ShModbusProDataPool.TryParseAddress(address, out var area, out var offset));
        Assert.Equal(expectedArea, area);
        Assert.Equal(expectedOffset, offset);
    }

    [Theory]
    [InlineData("")]
    [InlineData("X")]
    [InlineData("D")]
    [InlineData("Z100")]
    [InlineData("XYZ")]
    public void ParseAddress_Invalid_Fails(string address)
    {
        Assert.False(ShModbusProDataPool.TryParseAddress(address, out _, out _));
    }

    // ───────────── 数据池读写 ─────────────

    [Fact]
    public void DataPool_WriteRead_Bool_X_Y_M()
    {
        using var pool = new ShModbusProDataPool();
        Assert.True(pool.TryWriteBool("X0", new[] { true, false, true }));
        Assert.True(pool.TryWriteBool("Y5", new[] { false, true }));
        Assert.True(pool.TryWriteBool("M100", new[] { true }));

        Assert.True(pool.TryReadBool("X0", 3, out var x));
        Assert.Equal(new[] { true, false, true }, x);
        Assert.True(pool.TryReadBool("Y5", 2, out var y));
        Assert.Equal(new[] { false, true }, y);
        Assert.True(pool.TryReadBool("M100", 1, out var m));
        Assert.True(m[0]);
    }

    [Fact]
    public void DataPool_WriteRead_Word_D()
    {
        using var pool = new ShModbusProDataPool();
        Assert.True(pool.TryWriteWord("D100", 0x1234));
        Assert.True(pool.TryReadWord("D100", out var v));
        Assert.Equal(0x1234, v);

        Assert.True(pool.TryWriteBytes("D0", new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }));
        Assert.True(pool.TryReadBytes("D0", 2, out var bytes));
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, bytes);
    }

    [Fact]
    public void DataPool_BoolArea_CannotWord_And_ViceVersa()
    {
        using var pool = new ShModbusProDataPool();
        Assert.False(pool.TryReadBytes("M0", 1, out _));   // M 是位区，不能字节读
        Assert.False(pool.TryReadBytes("X0", 1, out _));   // X 是位区
        Assert.False(pool.TryWriteBytes("Y0", new byte[] { 1, 2 })); // Y 不能字节写
        Assert.False(pool.TryReadBool("D0", 1, out _));    // D 是字区，不能用位读
    }

    // ───────────── 边界 ─────────────

    [Fact]
    public void DataPool_OutOfRange_Fails_NoCrash()
    {
        using var pool = new ShModbusProDataPool();
        // 满量程边界之外
        Assert.False(pool.TryReadBool("M16777216", 1, out _)); // 地址 > 最大 16777215
        Assert.False(pool.TryReadBool("M16000000", 1000000, out _)); // 长度溢出
        Assert.False(pool.TryWriteWord("D16777216", 1)); // 地址越界
        Assert.False(pool.TryReadBytes("D16777215", 2, out _)); // 长度溢出

        // X/Y 位区为 1M 量程（八进制地址：最大 3777777=十进制 1048575）
        Assert.False(pool.TryReadBool("X4000000", 1, out _)); // 八进制 4000000 = 1048576 越界
        Assert.False(pool.TryReadBool("Y4000000", 1, out _)); // Y 越界
        Assert.True(pool.TryReadBool("X3777777", 1, out _));  // 八进制 3777777 = 1048575 最大合法
        Assert.True(pool.TryReadBool("Y3777777", 1, out _));  // Y 最大合法
    }

    // ───────────── 客户端组帧 ─────────────

    [Fact]
    public void Client_BuildReadCommand_FrameStructure()
    {
        var client = new ShModbusProClient("127.0.0.1", 502, station: 2);
        var read = client.ReadBool("M100", 8);
        // 由于 server 未启动，ReadFromCoreServer 会失败，但组帧正确性可通过地址解析间接验证；
        // 此处验证失败原因是连接失败而非地址错误。
        Assert.False(read.IsSuccess);
        Assert.DoesNotContain("Unsupported address", read.Message);
    }

    [Fact]
    public void Client_InvalidAddress_FailsBeforeNetwork()
    {
        var client = new ShModbusProClient("127.0.0.1", 502);
        var read = client.ReadBool("INVALID", 1);
        Assert.False(read.IsSuccess);
        Assert.Contains("Unsupported address", read.Message);
    }

    // ───────────── Server-Client 互通 ─────────────

    [Fact]
    public async Task ServerClient_RoundTrip_X_Y_M_D()
    {
        using var pool = new ShModbusProDataPool();
        var server = new ShModbusProServer(pool, station: 1);
        int port = GetFreePort();
        server.ServerStart(port, modeTcp: true);

        try
        {
            var client = new ShModbusProClient("127.0.0.1", port, station: 1);
            Assert.True(client.ConnectServer().IsSuccess);

            // 写 D 字
            Assert.True(client.WriteWord("D100", 0xABCD).IsSuccess);
            var d = client.ReadWord("D100");
            Assert.True(d.IsSuccess);
            Assert.Equal(0xABCD, (int)d.Content);

            // 写 M 位
            Assert.True(client.WriteBool("M50", true).IsSuccess);
            var m = client.ReadBoolOne("M50");
            Assert.True(m.IsSuccess);
            Assert.True(m.Content);

            // 写 X/Y（八进制地址）
            Assert.True(client.Write("X17", new[] { true, false, true }).IsSuccess); // X17=八进制15
            var x = client.ReadBool("X17", 3);
            Assert.True(x.IsSuccess);
            Assert.Equal(new[] { true, false, true }, x.Content);

            Assert.True(client.Write("Y10", new[] { false, true }).IsSuccess); // Y10=八进制8
            var y = client.ReadBool("Y10", 2);
            Assert.True(y.IsSuccess);
            Assert.Equal(new[] { false, true }, y.Content);

            // 本地驱动读同一数据池，验证共享（以 UInt16 读回，与客户端 WriteWord 写入的 0xABCD 一致）
            var driver = new ModbusProDriver(pool);
            Assert.Equal((ushort)0xABCD, (ushort)(await driver.ReadAsync("D100", DataType.UInt16))!);
            Assert.True((bool)(await driver.ReadAsync("M50", DataType.Bool))!);
            Assert.True((bool)(await driver.ReadAsync("X17", DataType.Bool))!);
            Assert.False((bool)(await driver.ReadAsync("Y10", DataType.Bool))!);
        }
        finally
        {
            server.ServerClose();
        }
    }

    [Fact]
    public void ServerClient_StationMismatch_Rejected()
    {
        using var pool = new ShModbusProDataPool();
        var server = new ShModbusProServer(pool, station: 5);
        int port = GetFreePort();
        server.ServerStart(port, modeTcp: true);
        try
        {
            var client = new ShModbusProClient("127.0.0.1", port, station: 3);
            Assert.True(client.ConnectServer().IsSuccess);
            var write = client.WriteWord("D0", 123);
            Assert.False(write.IsSuccess); // 站号不匹配被拒绝
        }
        finally
        {
            server.ServerClose();
        }
    }

    // ───────────── 本地驱动 ─────────────

    [Fact]
    public async Task Driver_ReadWrite_ByDataType()
    {
        using var pool = new ShModbusProDataPool();
        var driver = new ModbusProDriver(pool);

        Assert.True(await driver.WriteAsync("D0", (short)1234, DataType.Int16));
        var r = await driver.ReadAsync("D0", DataType.Int16);
        Assert.Equal((short)1234, r);

        Assert.True(await driver.WriteAsync("M0", true, DataType.Bool));
        var b = await driver.ReadAsync("M0", DataType.Bool);
        Assert.Equal(true, b);

        Assert.True(await driver.WriteAsync("D10", 3.14f, DataType.Float));
        var f = await driver.ReadAsync("D10", DataType.Float);
        Assert.Equal(3.14f, f);
    }

    [Fact]
    public async Task Driver_ReadBatch()
    {
        using var pool = new ShModbusProDataPool();
        var driver = new ModbusProDriver(pool);
        Assert.True(await driver.WriteAsync("D0", (short)111, DataType.Int16));
        Assert.True(await driver.WriteAsync("D1", (short)222, DataType.Int16));
        Assert.True(await driver.WriteAsync("M0", true, DataType.Bool));

        var refs = new[]
        {
            new TagRef("t1", "D0", DataType.Int16),
            new TagRef("t2", "D1", DataType.Int16),
            new TagRef("t3", "M0", DataType.Bool),
        };
        var results = await driver.ReadBatchAsync(refs);
        Assert.Equal(3, results.Length);
        Assert.Equal(Quality.Good, results[0].Quality);
        Assert.Equal((short)111, results[0].Raw);
        Assert.Equal((short)222, results[1].Raw);
        Assert.Equal(true, results[2].Raw);
    }

    // ───────────── 配置模型 ─────────────

    [Fact]
    public void Settings_Defaults()
    {
        var s = new ModbusProSettings();
        Assert.True(s.Enabled); // 默认开放端口供外部访问
        Assert.Equal(502, s.Port);
        Assert.Equal(1, s.Station);
    }

    [Fact]
    public void Settings_Serialize_RoundTrip()
    {
        var s = new ModbusProSettings
        {
            Enabled = false, // 仅本机读写，不开端口
            Port = 1502,
            Station = 3
        };
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        var back = System.Text.Json.JsonSerializer.Deserialize<ModbusProSettings>(json);
        Assert.NotNull(back);
        Assert.False(back!.Enabled);
        Assert.Equal(1502, back.Port);
        Assert.Equal(3, back.Station);
    }

    [Fact]
    public async Task LocalDriver_Works_WithoutServer()
    {
        // 内存区间始终启用，仅注册本地驱动（不启动 Server）即可本机读写 —— 验证"不开端口也能用内存"场景
        using var pool = new ShModbusProDataPool();
        var driver = new ModbusProDriver(pool, driverId: "ModbusPro");
        Assert.True(await driver.WriteAsync("D0", (short)42, DataType.Int16));
        Assert.Equal((short)42, (short)(await driver.ReadAsync("D0", DataType.Int16))!);
    }

    // ───────────── 持久化序列化 ─────────────

    [Fact]
    public void Serialize_Deserialize_RoundTrip_PreservesData()
    {
        using var pool = new ShModbusProDataPool();
        Assert.True(pool.TryWriteWord("D100", 0x1234));
        Assert.True(pool.TryWriteBool("M50", new[] { true, false, true }));
        Assert.True(pool.TryWriteBool("X17", new[] { true, true }));   // X17=八进制15
        Assert.True(pool.TryWriteBool("Y10", new[] { false, false })); // Y10=八进制8

        byte[] data = pool.Serialize();
        Assert.True(data.Length > 24);

        // 用一个新数据池模拟重启后恢复
        using var restored = new ShModbusProDataPool();
        Assert.True(restored.Deserialize(data));

        Assert.True(restored.TryReadWord("D100", out var w));
        Assert.Equal(0x1234, (int)w);
        Assert.True(restored.TryReadBool("M50", 3, out var m));
        Assert.Equal(new[] { true, false, true }, m);
        Assert.True(restored.TryReadBool("X17", 2, out var x));
        Assert.Equal(new[] { true, true }, x);
        Assert.True(restored.TryReadBool("Y10", 2, out var y));
        Assert.Equal(new[] { false, false }, y);
    }

    [Fact]
    public void Deserialize_InvalidData_ReturnsFalse_NoCrash()
    {
        using var pool = new ShModbusProDataPool();
        Assert.False(pool.Deserialize(null));                       // null
        Assert.False(pool.Deserialize(new byte[] { 1, 2, 3 }));     // 太短
        Assert.False(pool.Deserialize(new byte[24]));               // 魔数错误
        // 魔数正确但长度字段越界/不匹配
        var bad = new byte[24 + 8];
        bad[0] = (byte)0x53; bad[1] = (byte)0x4D; bad[2] = (byte)0x50; bad[3] = (byte)0x31;
        bad[8] = 0x7F; // XLen = 0x7F000000（超大，越界）
        Assert.False(pool.Deserialize(bad));
    }

    // ───────────── 增量持久化（脏块追踪） ─────────────

    [Fact]
    public void Incremental_NoDirty_ReturnsNull_And_NoCallback()
    {
        using var pool = new ShModbusProDataPool();
        int cbCount = 0;
        pool.DirtyChanged = () => cbCount++;
        Assert.Equal(0, pool.DirtyBlockCount);
        Assert.Null(pool.SerializeIncremental()); // 无脏块 → null
        Assert.Equal(0, cbCount);                 // 无写入 → 不触发回调
    }

    [Fact]
    public void Incremental_WriteMarksDirty_And_ClearedAfterSerialize()
    {
        using var pool = new ShModbusProDataPool();
        Assert.True(pool.TryWriteWord("D0", 0x1234));
        Assert.True(pool.DirtyBlockCount > 0); // D 区首个块变脏
        Assert.True(pool.TryWriteBool("M0", new[] { true }));
        Assert.True(pool.DirtyBlockCount > 0);

        byte[]? seg = pool.SerializeIncremental();
        Assert.NotNull(seg);
        Assert.True(seg!.Length > 12);
        Assert.Equal(0, pool.DirtyBlockCount); // 序列化后清脏
    }

    [Fact]
    public void Incremental_RoundTrip_RestoresWrittenRegions()
    {
        using var pool = new ShModbusProDataPool();
        // 只写少量地址，其余保持 0 —— 验证"只保存被写入过的区域"
        Assert.True(pool.TryWriteWord("D100", 0x1234));
        Assert.True(pool.TryWriteWord("D101", 0xABCD));
        Assert.True(pool.TryWriteBool("M50", new[] { true, false, true }));
        Assert.True(pool.TryWriteBool("X17", new[] { true, true }));
        Assert.True(pool.TryWriteBool("Y10", new[] { false, false }));

        byte[] seg = pool.SerializeIncremental()!;

        using var restored = new ShModbusProDataPool();
        Assert.True(restored.DeserializeIncremental(seg));

        // 写入过的区域已恢复
        Assert.True(restored.TryReadWord("D100", out var w));
        Assert.Equal(0x1234, (int)w);
        Assert.True(restored.TryReadWord("D101", out var w2));
        Assert.Equal(0xABCD, (int)w2);
        Assert.True(restored.TryReadBool("M50", 3, out var m));
        Assert.Equal(new[] { true, false, true }, m);
        Assert.True(restored.TryReadBool("X17", 2, out var x));
        Assert.Equal(new[] { true, true }, x);
        Assert.True(restored.TryReadBool("Y10", 2, out var y));
        Assert.Equal(new[] { false, false }, y);

        // 未写入区域仍为默认 0
        Assert.True(restored.TryReadWord("D200", out var w3));
        Assert.Equal(0, (int)w3);
        Assert.True(restored.TryReadBool("M100", 1, out var m2));
        Assert.False(m2[0]);
    }

    [Fact]
    public void Incremental_AdjacentDirtyBlocks_AreMerged()
    {
        using var pool = new ShModbusProDataPool();
        int blockSize = ShModbusProDataPool.DirtyBlockSize;
        // 写入跨块、相邻的 D 区：写满块0+块1 边界附近，使连续脏块合并为一条 span
        var buf = new byte[blockSize * 2];
        buf[blockSize - 2] = 0xAA; buf[blockSize - 1] = 0xBB;
        buf[blockSize] = 0xCC;     buf[blockSize + 1] = 0xDD;
        Assert.True(pool.TryWriteBytes("D0", buf));

        byte[] seg = pool.SerializeIncremental()!;
        int spanCount = (seg[8] << 24) | (seg[9] << 16) | (seg[10] << 8) | seg[11];
        // 相邻脏块应合并为单条 span（D 区只此一段连续脏区）
        Assert.Equal(1, spanCount);

        // 数据正确
        using var restored = new ShModbusProDataPool();
        Assert.True(restored.DeserializeIncremental(seg));
        Assert.True(restored.TryReadBytes("D0", blockSize, out var rb));
        Assert.Equal(0xAA, rb[blockSize - 2]);
        Assert.Equal(0xBB, rb[blockSize - 1]);
        Assert.Equal(0xCC, rb[blockSize]);
        Assert.Equal(0xDD, rb[blockSize + 1]);
    }

    [Fact]
    public void Incremental_DirtyChanged_RaisedOncePerNewBlock()
    {
        using var pool = new ShModbusProDataPool();
        int cbCount = 0;
        pool.DirtyChanged = () => cbCount++;
        // 同一块内多次写入只触发一次回调（首次置脏）
        Assert.True(pool.TryWriteWord("D0", 1));
        Assert.True(pool.TryWriteWord("D1", 2));
        Assert.Equal(1, cbCount);
        // 新块触发新回调
        Assert.True(pool.TryWriteWord("D" + (ShModbusProDataPool.DirtyBlockSize / 2 + 1), 3));
        Assert.Equal(2, cbCount);
    }

    [Fact]
    public void Incremental_InvalidSegment_ReturnsFalse_NoCrash()
    {
        using var pool = new ShModbusProDataPool();
        Assert.False(pool.DeserializeIncremental(null));              // null
        Assert.False(pool.DeserializeIncremental(new byte[] { 1, 2, 3 })); // 太短
        Assert.False(pool.DeserializeIncremental(new byte[12]));      // 魔数错误
    }

    // ───────────── 辅助 ─────────────

    private static int GetFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
