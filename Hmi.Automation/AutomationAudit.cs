using NLog;

namespace Hmi.Automation;

/// <summary>
/// 自动化调用审计：每次工具调用都落日志（工具名/参数摘要/结果/耗时/错误）。
/// 现场排障时用它回答「这台机器上谁在什么时候通过自动化改了什么」。
/// </summary>
public static class AutomationAudit
{
    private static readonly Logger Log = LogManager.GetLogger("Hmi.Automation");

    public static void Record(string tool, string argsSummary, bool ok, long elapsedMs, string? error)
    {
        if (ok)
        {
            Log.Info("[Automation] tool={Tool} args={Args} ok=True elapsedMs={Elapsed}",
                tool, Truncate(argsSummary), elapsedMs);
        }
        else
        {
            Log.Warn("[Automation] tool={Tool} args={Args} ok=False elapsedMs={Elapsed} error={Error}",
                tool, Truncate(argsSummary), elapsedMs, error);
        }
    }

    /// <summary>截断参数摘要，避免日志被超长参数淹没。</summary>
    private static string Truncate(string s) => s.Length <= 500 ? s : s[..500] + "…";
}
