using Hmi.Core;
using Hmi.Scripting;

namespace Hmi.Tests;

/// <summary>
/// 脚本 Host 的弹窗 API（`Host.OpenPopup` / `Host.ClosePopup`）。
/// <para>
/// 覆盖三点：① 转发到运行端注入的委托（脚本不持有窗口，只有运行端能建弹窗）；
/// ② 没注入委托时（Studio 预览 / 参数化构造的测试宿主）必须安静地不做事，不能抛异常把脚本打断；
/// ③ 脚本正文里真的能调用——Roslyn 编译期就要认得这两个成员。
/// </para>
/// </summary>
public class ScriptPopupApiTests
{
    [Fact]
    public void OpenPopup_ForwardsScreenId()
    {
        string? opened = null;
        var ctx = new ScriptContext(popupOpenAction: id => { opened = id; return Task.CompletedTask; });

        ctx.OpenPopup("scr-alarm");

        Assert.Equal("scr-alarm", opened);
    }

    [Fact]
    public void ClosePopup_PassesScreenId()
    {
        string? closed = null;
        var ctx = new ScriptContext(popupCloseAction: id => { closed = id; return Task.CompletedTask; });

        ctx.ClosePopup("scr-alarm");

        Assert.Equal("scr-alarm", closed);
    }

    [Fact]
    public void ClosePopup_NullMeansCloseAll()
    {
        var called = false;
        string? arg = "sentinel";
        var ctx = new ScriptContext(popupCloseAction: id =>
        {
            called = true;
            arg = id;
            return Task.CompletedTask;
        });

        ctx.ClosePopup();

        Assert.True(called);
        Assert.Null(arg);   // null = 全部关闭的约定
    }

    [Fact]
    public void Popup_WithoutInjectedAction_DoesNotThrow()
    {
        var ctx = new ScriptContext();

        var ex = Record.Exception(() =>
        {
            ctx.OpenPopup("scr-x");
            ctx.ClosePopup();
            ctx.ClosePopup("scr-x");
        });

        Assert.Null(ex);
    }

    [Fact]
    public async Task ScriptBody_CanCallHostOpenPopup()
    {
        const string code = """
            Host.OpenPopup("scr-popup");
            Host.ClosePopup();
            return 1;
            """;

        string? opened = null;
        var closed = false;
        var ctx = new ScriptContext(
            popupOpenAction: id => { opened = id; return Task.CompletedTask; },
            popupCloseAction: _ => { closed = true; return Task.CompletedTask; });

        var engine = new CSharpScriptEngine();
        var compiled = engine.Compile("popup-api", code);
        Assert.True(compiled.Success, string.Join("; ", compiled.Errors.Select(e => e.Message)));

        var result = await engine.ExecuteAsync("popup-api", ctx);

        Assert.True(result.Success, result.Error);
        Assert.Equal("scr-popup", opened);
        Assert.True(closed);
    }

    [Fact]
    public void IScriptHost_NewMembersHaveDefaultImplementation()
    {
        // 自定义宿主（插件 / 测试假实现）不实现弹窗方法也必须能编译并运行——
        // 这正是把接口成员写成 default 实现的原因，这里用最小实现兜住这条约定。
        IScriptHost host = new MinimalHost();

        var ex = Record.Exception(() =>
        {
            host.OpenPopup("any");
            host.ClosePopup();
        });

        Assert.Null(ex);
    }

    private sealed class MinimalHost : IScriptHost
    {
        public string? CurrentScreenId => null;
        public double? ReadTag(string tagName) => null;
        public void WriteTag(string tagName, double value) { }
        public object? ReadTagValue(string tagName) => null;
        public void WriteTagValue(string tagName, object? value) { }
        public void NavigateTo(string screenId) { }
        public void Log(string message) { }
    }
}
