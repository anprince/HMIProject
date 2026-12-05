using System.ComponentModel;
using Hmi.Automation;
using ModelContextProtocol.Server;

namespace Hmi.Mcp.Tools;

/// <summary>
/// 进程外开发工具：构建与测试。放在离线 Server 里——不需要 Studio/Runtime 运行，
/// 也不需要 PLC。
/// </summary>
/// <remarks>
/// 判定与命令拼装全部在 <see cref="BuildRunner"/>（CLI 的 <c>hmi build</c> / <c>hmi test</c> 同源），
/// 这里只做入参描述与 JSON 转发——两条通道对同一次构建必须给出相同的结论。
/// </remarks>
[McpServerToolType]
public static class DevTools
{
    [McpServerTool, Description("构建解决方案或单个项目（默认 dotnet build Hmi.slnx -c Debug -m:1）。注意必须 -m:1：WPF 并行构建存在 _wpftmp 竞态")]
    public static async Task<string> build(
        [Description("可选：项目/解决方案路径，缺省 Hmi.slnx")] string? target = null,
        [Description("可选：配置，缺省 Debug")] string configuration = "Debug",
        CancellationToken ct = default)
        => BuildRunner.ToJson(await BuildRunner.BuildAsync(target, configuration, ct));

    [McpServerTool, Description("运行 xUnit 测试（可带 filter），返回通过/失败数与输出尾部")]
    public static async Task<string> run_tests(
        [Description("可选过滤器，如 FullyQualifiedName~AlarmTests")] string? filter = null,
        CancellationToken ct = default)
        => BuildRunner.TestToJson(await BuildRunner.TestAsync(filter, ct));
}
