using Hmi.Automation;

namespace Hmi.Cli;

/// <summary>
/// 进程外开发命令：构建与测试。与 MCP 的 <c>build</c> / <c>run_tests</c> 共用
/// <see cref="BuildRunner"/>，因此判定口径与 JSON 形状完全一致。
/// </summary>
internal static class DevCommands
{
    public static async Task<int> BuildAsync(CliArgs a)
    {
        var result = await BuildRunner.BuildAsync(a.Target, a.Configuration);
        Program.WriteJson(BuildRunner.ToJson(result));

        if (result.Ok) return Program.ExitOk;
        // 参数不合法 = 用法错误；编译失败 = 「内容有问题」（与 check 同档，便于 CI 统一处理）
        return result.Error != null ? Program.ExitUsage : Program.ExitContent;
    }

    public static async Task<int> TestAsync(CliArgs a)
    {
        var result = await BuildRunner.TestAsync(a.Filter);
        Program.WriteJson(BuildRunner.TestToJson(result));

        if (result.Ok) return Program.ExitOk;
        return result.Error != null ? Program.ExitUsage : Program.ExitContent;
    }
}
