using Hmi.Core;

namespace Hmi.Scripting;

/// <summary>
/// Roslyn CSharpScript 的 globals 包装类型。
/// 脚本内通过 <c>Host.ReadTag("TagA")</c> 调用 IScriptHost 方法。
/// </summary>
public sealed class ScriptGlobals
{
    public IScriptHost Host { get; }

    public ScriptGlobals(IScriptHost host)
    {
        Host = host;
    }
}
