using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>单个脚本的静态编译检查结果</summary>
/// <param name="Enabled">false = 脚本被禁用，未参与编译（Success 恒为 true）</param>
public sealed record ScriptCheckResult(
    string ScriptId,
    string Name,
    ScriptTriggerType TriggerType,
    bool Enabled,
    bool Success,
    IReadOnlyList<ScriptCompileError> Errors);

/// <summary>
/// 脚本静态编译检查（MCP 离线工具用）：在当前进程内用真实 Roslyn 编译工程全部启用的脚本，
/// 返回逐脚本错误清单（含用户视角行号——Tags 前缀已做偏移还原）。
/// 与 Runtime 启动预编译完全同口径（引用解析 + Tags 包装类注入），不需要 Runtime/Studio 在运行。
/// </summary>
public static class ScriptStaticCheck
{
    public static IReadOnlyList<ScriptCheckResult> Check(
        IReadOnlyList<ScriptDef> scripts,
        string? projectDirectory = null,
        List<string>? scriptReferences = null,
        IReadOnlyList<Tag>? tags = null)
    {
        var engine = new CSharpScriptEngine();
        engine.SetExternalReferences(ScriptReferenceResolver.MergeReferencePaths(scriptReferences, projectDirectory));
        engine.SetTags(tags);

        var results = new List<ScriptCheckResult>(scripts.Count);
        foreach (var script in scripts)
        {
            if (!script.Enabled || string.IsNullOrWhiteSpace(script.ScriptBody))
            {
                // 禁用/空脚本不编译：标通过并带 Enabled 标记，调用方自行区分
                results.Add(new ScriptCheckResult(script.Id, script.Name, script.TriggerType,
                    Enabled: false, Success: true, Array.Empty<ScriptCompileError>()));
                continue;
            }

            var result = engine.Compile(script.Id, script.ScriptBody);
            results.Add(new ScriptCheckResult(script.Id, script.Name, script.TriggerType,
                Enabled: true, result.Success, result.Errors));
        }
        return results;
    }
}
