namespace Hmi.Core;

/// <summary>
/// 汇川协议解析：**显式选择是唯一事实来源**，未知/冲突/端口矛盾一律报错。
/// <para>
/// 本类不再读取 <see cref="DeviceConfig.Options"/> 里的历史键（<c>Series</c> / <c>Protocol</c>）——
/// 旧工程的迁移职责在离线工具 <c>Hmi.ProjectDoctor</c>（见其 FixRules），
/// 运行时多一条回退路径就多一处无人知晓的静默行为。
/// </para>
/// <para>本类不引用 HSL 类型，Hmi.Core 保持零依赖；HSL 枚举映射由驱动层完成。</para>
/// </summary>
public static class InovanceProtocolResolver
{
    /// <summary>Modbus TCP 常用端口。</summary>
    public const int ModbusPort = 502;

    /// <summary>Easy 原生协议默认端口。</summary>
    public const int EasyPort = 12939;

    private static readonly Dictionary<string, string> KnownSeries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AM"] = "AM",
        ["H3U"] = "H3U",
        ["H5U"] = "H5U",
        ["Easy"] = "Easy",
    };

    /// <summary>
    /// 取设备的汇川协议。未显式选择时按 Modbus TCP——这是历史默认，也是
    /// <see cref="DeviceConfig.InovanceProtocol"/> 的出厂值；若现场其实是 Easy 原生协议，
    /// <see cref="ValidatePort"/> 会因为端口是 12939 而立刻报错，不会静默连错协议。
    /// </summary>
    public static InovanceProtocol ResolveProtocol(DeviceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.InovanceProtocol ?? InovanceProtocol.InovanceTcpNet;
    }

    /// <summary>
    /// 解析并校验系列档位，返回规范写法（AM/H3U/H5U/Easy）或 null（沿用 HSL 默认 AM）。
    /// <para>Easy 原生协议要求系列为 Easy（留空视为 Easy）；Modbus 协议允许 Easy 系列。</para>
    /// </summary>
    public static string? ResolveSeries(DeviceConfig config, InovanceProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(config);

        var series = NormalizeSeries(config.InovanceSeries);

        if (protocol == InovanceProtocol.InovanceEasyNet)
        {
            if (series == null) return "Easy";

            if (!series.Equals("Easy", StringComparison.OrdinalIgnoreCase))
                throw Error(config, $"Easy 原生协议要求系列为 Easy，当前为 {series}");

            return "Easy";
        }

        if (series == null) return null;

        if (!KnownSeries.TryGetValue(series, out var canonical))
            throw Error(config,
                $"无法识别的汇川系列 \"{series}\"（可选：{string.Join("、", KnownSeries.Values)}）");

        return canonical;
    }

    /// <summary>
    /// 端口校验：工厂不替用户改写端口，协议与端口明显冲突时直接报错。
    /// </summary>
    public static void ValidatePort(DeviceConfig config, InovanceProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (config.Port is <= 0 or > 65535)
            throw Error(config, $"端口 {config.Port} 不在有效范围 1..65535");

        if (protocol == InovanceProtocol.InovanceEasyNet && config.Port == ModbusPort)
            throw Error(config,
                $"Easy 原生协议不能使用 Modbus 端口 {ModbusPort}，请把端口改为 {EasyPort}（或现场实际端口）");

        if (protocol == InovanceProtocol.InovanceTcpNet && config.Port == EasyPort)
            throw Error(config,
                $"Modbus TCP 不能使用 Easy 原生协议端口 {EasyPort}，请把端口改为 {ModbusPort}（或现场实际端口）");
    }

    private static string? NormalizeSeries(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static InvalidOperationException Error(DeviceConfig config, string detail)
        => new($"设备 \"{config.Id}\" 的汇川协议配置无效：{detail}。" +
               $"请显式选择协议（{nameof(InovanceProtocol.InovanceTcpNet)}=Modbus TCP、" +
               $"{nameof(InovanceProtocol.InovanceEasyNet)}=Easy 原生协议），或修正系列与端口。");
}
