using System.Text.Json;
using NLog;

namespace Hmi.Automation;

/// <summary>
/// 自动化调用审计：每次工具调用都落日志（工具名/参数摘要/结果/耗时/错误）。
/// 现场排障时用它回答「这台机器上谁在什么时候通过自动化改了什么」。
/// </summary>
/// <remarks>
/// 参数摘要由调用方以匿名对象传入、经 <see cref="Summarize"/> 压成单行 JSON；
/// 含密码的入参（login/change_password/add_user/update_user 的密码字段）由调用方
/// 直接不传，而不是靠正则脱敏——漏一个正则就是一次密码落盘。
/// </remarks>
public static class AutomationAudit
{
    private static readonly Logger Log = LogManager.GetLogger("Hmi.Automation");

    private static readonly JsonSerializerOptions CompactOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>把参数对象压成单行摘要；null（无参工具）记作 "-"。</summary>
    public static string Summarize(object? args)
        => args == null ? "-" : JsonSerializer.Serialize(args, CompactOptions);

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
