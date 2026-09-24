// Hmi.Tests 是 UseWPF 项目，隐式 using 不含 System.Net.Http / System.Text
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Hmi.Automation;

namespace Hmi.Tests;

/// <summary>
/// AutomationMcpHost 集成测试：起真实 Kestrel 回环端点，验证三条契约——
/// /health 免鉴权放行、/mcp 无令牌 401、/mcp 带令牌能完成 initialize。
/// </summary>
/// <remarks>
/// 这是 2026-09-23 探针的自动化沉淀：探针只人工证明过一次，靠本测试守住回归
/// （SDK 升级 / 端口逻辑 / 中间件顺序变化都会在这里变红）。
/// </remarks>
public class AutomationMcpHostTests
{
    [Fact]
    public async Task Start_Port0_HealthAuthAndInitialize_BehaveAsContract()
    {
        var token = "test-token-" + Guid.NewGuid().ToString("N");

        await using var host = AutomationMcpHost.Start(0, token);   // 0 = 由系统分配端口

        Assert.True(host.Port > 0, "端口解析回填失败（IServerAddressesFeature 未取到）");
        Assert.Contains("/mcp", host.Url);

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Port}") };

        // 1) /health 免鉴权放行
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("ok", await health.Content.ReadAsStringAsync());

        // 2) /mcp 无令牌 → 401
        using var noToken = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        var unauthorized = await client.SendAsync(noToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        // 3) /mcp 带令牌 initialize → 200 + SSE 帧内含 serverInfo
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
                "\"protocolVersion\":\"2025-06-18\",\"capabilities\":{}," +
                "\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}",
                Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var response = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("serverInfo", body);
        Assert.Contains("data:", body);      // Streamable HTTP 的响应体是 SSE 帧
    }

    [Fact]
    public async Task Start_WrongToken_Returns401()
    {
        await using var host = AutomationMcpHost.Start(0, "correct-token");

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Port}") };
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");

        var response = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
