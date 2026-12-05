#if HAS_SHLIB
extern alias shlib;
#endif

using Hmi.Core;

#if HAS_SHLIB
using MelsecMcServer = HslCommunication.Profinet.Melsec.MelsecMcServer;
using SiemensS7Server = HslCommunication.Profinet.Siemens.SiemensS7Server;
using XinjieServer = shlib::HslCommunication.Profinet.XINJE.XinjieServer;
#endif

namespace Hmi.PlcBench;

/// <summary>
/// 值守模式：把某个品牌的虚拟 PLC 服务端常驻起来，供 HMI 运行端连接做演示与联调。
/// </summary>
/// <remarks>
/// <para>
/// 与其它模式的区别：probe / matrix / reliability 都是"跑一遍就退出"的评估任务，本模式**常驻**。
/// </para>
/// <para>
/// 内置一套机器仿真：运行/自动常置 1、转速走正弦、产量每秒 +1、启动位每 10 秒给 1 秒脉冲——
/// 这样运行端画面上的指示灯与数值会持续变化，肉眼即可确认"数据真的从 PLC 过来了"。
/// 地址按品牌映射：信捷/三菱用 M0..M3 位与 D100/D102 字；西门子用 MX0.0..MX0.3 位与 MW100/MW102 字。
/// </para>
/// <para>
/// 各品牌的**字序**必须与 HMI 侧（<c>PlcProtocolLimits</c> 的声明）一致，否则仿真端写进去的值
/// 经 HMI 读出来是字节互换的：信捷 CDAB、三菱 MC DCBA（纯小端）、西门子 S7 ABCD（纯大端）。
/// </para>
/// <para>标准输入命令（地址按当前品牌写）：</para>
/// <list type="bullet">
/// <item><c>set M0 1</c> / <c>set MX0.0 1</c>：写位（也接受 true/false）</item>
/// <item><c>set D100 1450</c> / <c>set MW100 1450</c>：写 Int16 寄存器</item>
/// <item><c>sim on|off</c>：开关仿真（关掉后值停在当前，便于截图对照）</item>
/// <item><c>state</c>：回读并打印当前值</item>
/// <item><c>quit</c>：退出</item>
/// </list>
/// </remarks>
internal static class ServeMode
{
    public static int Run(int port, PlcType plc)
    {
#if !HAS_SHLIB
        Console.Error.WriteLine(
            "serve 模式需要 ShLib.dll（含各品牌虚拟服务端）。请用 -p:ShLibPath=<路径> 指定后重新构建。");
        return 2;
#else
        var target = VirtualPlc.Create(plc);
        target.Start(port);

        // 初值：设备在运行且处于自动模式，转速/产量有非零值
        target.WriteBit(target.BitAddress(0), false);   // IO.Start 启动
        target.WriteBit(target.BitAddress(1), false);   // IO.Stop  停止
        target.WriteBit(target.BitAddress(2), true);    // IO.Run   运行
        target.WriteBit(target.BitAddress(3), true);    // IO.Auto  自动
        target.WriteWord(target.SpeedAddress, 1450);    // 数值.Speed 转速
        target.WriteWord(target.CountAddress, 0);       // 数值.Count 产量
        target.WriteWord(target.TempAddress, 25);       // 数值.Temp  温度（℃）

        Console.WriteLine($"已启动 {target.Title}（{target.ProtocolNote}，字序 {target.Order}），监听 0.0.0.0:{port}");
        Console.WriteLine($"HMI 设备请配：PlcType={plc}  Host=127.0.0.1  Port={port}");
        Console.WriteLine($"命令：set {target.BitAddress(0)} 1 | set {target.SpeedAddress} 1450 | sim on|off | state | quit");
        Console.WriteLine();

        var sim = true;

        // 仿真循环：200ms 一拍
        _ = Task.Run(async () =>
        {
            double t = 0;
            int ticks = 0;
            short count = 0;

            while (true)
            {
                await Task.Delay(200).ConfigureAwait(false);
                if (!sim) continue;

                t += 0.2;
                ticks++;

                // 转速：1200 ± 400 的正弦（肉眼可见表针/数值摆动）
                target.WriteWord(target.SpeedAddress, (short)(1200 + 400 * Math.Sin(t * 0.8)));

                // 产量：每秒 +1
                if (ticks % 5 == 0)
                {
                    count = (short)((count + 1) % 10000);
                    target.WriteWord(target.CountAddress, count);
                }

                // 温度：15~35 ℃ 慢正弦（给温度计控件一个像样的信号）
                target.WriteWord(target.TempAddress, (short)(25 + 10 * Math.Sin(t * 0.3)));

                // 启动位：每 10 秒给 1 秒脉冲，运行/自动保持为 1
                var phase = t % 10;
                target.WriteBit(target.BitAddress(0), phase < 1);
                target.WriteBit(target.BitAddress(2), true);
                target.WriteBit(target.BitAddress(3), true);
            }
        });

        // 命令循环
        while (true)
        {
            var line = Console.ReadLine();
            if (line == null) break;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) continue;

            switch (parts[0].ToLowerInvariant())
            {
                case "set" when parts.Length >= 3:
                    var addr = parts[1].ToUpperInvariant();
                    var raw = parts[2];
                    if (target.IsBitAddress(addr))
                    {
                        var bit = raw is "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase);
                        target.WriteBit(addr, bit);
                        Console.WriteLine($"已写入 {addr} = {bit}");
                    }
                    else if (short.TryParse(raw, out var num))
                    {
                        target.WriteWord(addr, num);
                        Console.WriteLine($"已写入 {addr} = {num}");
                    }
                    else
                    {
                        Console.WriteLine("寄存器值需为整数（Int16）");
                    }
                    break;

                case "sim" when parts.Length >= 2:
                    sim = parts[1].Equals("on", StringComparison.OrdinalIgnoreCase);
                    Console.WriteLine(sim ? "仿真已开启" : "仿真已暂停（值保持在当前）");
                    break;

                case "state":
                    target.PrintState();
                    break;

                case "quit" or "exit":
                    target.Stop();
                    Console.WriteLine("已停止服务端");
                    return 0;

                default:
                    Console.WriteLine("未知命令。可用：set / sim / state / quit");
                    break;
            }
        }

        target.Stop();
        return 0;
#endif
    }

#if HAS_SHLIB
    /// <summary>虚拟 PLC 端点：按品牌映射地址，并用各自的协议字序读写。</summary>
    private interface IVirtualPlc
    {
        /// <summary>展示名（如 MelsecMcServer）</summary>
        string Title { get; }

        /// <summary>协议说明（如"三菱 MC 协议（二进制帧）模拟端点"）</summary>
        string ProtocolNote { get; }

        /// <summary>字序：必须与 HMI 侧 <c>PlcProtocolLimits</c> 的声明一致</summary>
        WordOrder Order { get; }

        string BitAddress(int index);
        string SpeedAddress { get; }
        string CountAddress { get; }
        string TempAddress { get; }

        /// <summary>该地址是位地址还是字地址（决定 <c>set</c> 命令的写法）</summary>
        bool IsBitAddress(string address);

        void Start(int port);
        void Stop();

        bool ReadBit(string address);
        void WriteBit(string address, bool value);
        short ReadWord(string address);
        void WriteWord(string address, short value);

        void PrintState();
    }

    private static class VirtualPlc
    {
        public static IVirtualPlc Create(PlcType plc) => plc switch
        {
            PlcType.MelsecFx5u => new MelsecMcVirtualPlc(),
            PlcType.Siemens => new SiemensVirtualPlc(),
            _ => new XinjeVirtualPlc(),
        };
    }

    /// <summary>信捷内部协议（ShLib 的 XinjieServer）：M 区位、D 区字，字序 CDAB。</summary>
    private sealed class XinjeVirtualPlc : IVirtualPlc
    {
        private readonly XinjieServer _server = new() { Station = 1 };

        public string Title => "XinjieServer";
        public string ProtocolNote => "信捷内部协议模拟端点，站号 1";
        public WordOrder Order => WordOrder.CDAB;

        public string BitAddress(int index) => $"M{index}";
        public string SpeedAddress => "D100";
        public string CountAddress => "D102";
        public string TempAddress => "D104";
        public bool IsBitAddress(string address) => address.StartsWith('M');

        public void Start(int port) => _server.ServerStart(port);
        public void Stop() => _server.ServerClose();

        public bool ReadBit(string address)
        {
            var result = _server.ReadBool(address, 1);
            return result.IsSuccess && result.Content.Length > 0 && result.Content[0];
        }

        public void WriteBit(string address, bool value) => _server.Write(address, new[] { value });

        public short ReadWord(string address)
        {
            var result = _server.Read(address, 1);
            return result.IsSuccess && result.Content.Length >= 2
                ? RawWordCodec.ToInt16(result.Content, 0, Order)
                : (short)0;
        }

        public void WriteWord(string address, short value)
            => _server.Write(address, RawWordCodec.GetBytes(value, Order));

        public void PrintState() => PrintStandardState(this, "M", "D100", "D102");
    }

    /// <summary>三菱 MC 协议（HSL MelsecMcServer）：M 区位、D 区字，字序 DCBA（纯小端，与 MelsecMcNet 一致）。</summary>
    private sealed class MelsecMcVirtualPlc : IVirtualPlc
    {
        private readonly MelsecMcServer _server = new(true);

        public string Title => "MelsecMcServer";
        public string ProtocolNote => "三菱 MC 协议（二进制帧）模拟端点";
        public WordOrder Order => WordOrder.DCBA;

        public string BitAddress(int index) => $"M{index}";
        public string SpeedAddress => "D100";
        public string CountAddress => "D102";
        public string TempAddress => "D104";
        public bool IsBitAddress(string address) => address.StartsWith('M');

        public void Start(int port) => _server.ServerStart(port);
        public void Stop() => _server.ServerClose();

        public bool ReadBit(string address)
        {
            var result = _server.ReadBool(address, 1);
            return result.IsSuccess && result.Content.Length > 0 && result.Content[0];
        }

        public void WriteBit(string address, bool value) => _server.Write(address, new[] { value });

        public short ReadWord(string address)
        {
            var result = _server.Read(address, 1);
            return result.IsSuccess && result.Content.Length >= 2
                ? RawWordCodec.ToInt16(result.Content, 0, Order)
                : (short)0;
        }

        public void WriteWord(string address, short value)
            => _server.Write(address, RawWordCodec.GetBytes(value, Order));

        public void PrintState() => PrintStandardState(this, "M", "D100", "D102");
    }

    /// <summary>西门子 S7（HSL SiemensS7Server）：M 区位 MX0.0、字 MW100，字序 ABCD（纯大端，与 S7Net 一致）。</summary>
    private sealed class SiemensVirtualPlc : IVirtualPlc
    {
        private readonly SiemensS7Server _server = new();

        public string Title => "SiemensS7Server";
        public string ProtocolNote => "西门子 S7 协议模拟端点";
        public WordOrder Order => WordOrder.ABCD;

        public string BitAddress(int index) => $"MX0.{index}";
        public string SpeedAddress => "MW100";
        public string CountAddress => "MW102";
        public string TempAddress => "MW104";

        // 位：MX0.0（也接受 M0.0）；字：MW100 / MB100 / MD100 / DB1.DBW100
        public bool IsBitAddress(string address)
            => address.StartsWith("MX", StringComparison.OrdinalIgnoreCase)
               || (address.StartsWith('M') && address.Contains('.'));

        public void Start(int port) => _server.ServerStart(port);
        public void Stop() => _server.ServerClose();

        public bool ReadBit(string address)
        {
            var result = _server.ReadBool(address, 1);
            return result.IsSuccess && result.Content.Length > 0 && result.Content[0];
        }

        public void WriteBit(string address, bool value) => _server.Write(address, new[] { value });

        public short ReadWord(string address)
        {
            var result = _server.Read(address, 1);
            return result.IsSuccess && result.Content.Length >= 2
                ? RawWordCodec.ToInt16(result.Content, 0, Order)
                : (short)0;
        }

        public void WriteWord(string address, short value)
            => _server.Write(address, RawWordCodec.GetBytes(value, Order));

        public void PrintState() => PrintStandardState(this, "MX0", "MW100", "MW102");
    }

    /// <summary>按品牌打印同一套状态（启动/停止/运行/自动 + 转速/产量）</summary>
    private static void PrintStandardState(IVirtualPlc plc, string bitPrefix, string speedAddress, string countAddress)
    {
        Console.WriteLine(
            $"  {bitPrefix}0(启动)={plc.ReadBit(plc.BitAddress(0))}  {bitPrefix}1(停止)={plc.ReadBit(plc.BitAddress(1))}  " +
            $"{bitPrefix}2(运行)={plc.ReadBit(plc.BitAddress(2))}  {bitPrefix}3(自动)={plc.ReadBit(plc.BitAddress(3))}");
        Console.WriteLine(
            $"  {speedAddress}(转速)={plc.ReadWord(speedAddress)}  {countAddress}(产量)={plc.ReadWord(countAddress)}  " +
            $"{plc.TempAddress}(温度)={plc.ReadWord(plc.TempAddress)}");
    }
#endif
}
