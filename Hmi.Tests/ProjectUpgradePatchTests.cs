using System.Text.Json.Nodes;
using Hmi.Agent.Services;
using Hmi.Core;

namespace Hmi.Tests;

/// <summary>
/// 「AI 只回传片段补丁」这条边界的回归：补丁能准确定位、路径不对就跳过、
/// 模型返回整包 JSON 时会被明确拒绝。
/// </summary>
public class ProjectUpgradePatchTests
{
    private static JsonNode SampleProject() => JsonNode.Parse("""
    {
      "schemaVersion": 1,
      "screens": [
        {
          "id": "scr1",
          "widgets": [
            { "$type": "ScrollText", "id": "w1", "text": "a" },
            { "$type": "TextLabel", "id": "w2", "text": "b" }
          ]
        }
      ]
    }
    """)!;

    [Fact]
    public void Replace_OnWidgetType_ChangesOnlyThatNode()
    {
        var root = SampleProject();

        var result = ProjectPatchApplier.Apply(root, new[]
        {
            new ProjectUpgradePatch
            {
                JsonPath = "screens[0].widgets[0].$type",
                Action = ProjectPatchAction.Replace,
                Value = JsonValue.Create("ScrollLabel"),
            },
        });

        Assert.True(result.AnyApplied);
        Assert.Equal("ScrollLabel", root["screens"]![0]!["widgets"]![0]!["$type"]!.GetValue<string>());
        Assert.Equal("TextLabel", root["screens"]![0]!["widgets"]![1]!["$type"]!.GetValue<string>());
    }

    [Fact]
    public void Replace_WholeWidget_ReplacesObject()
    {
        var root = SampleProject();

        var result = ProjectPatchApplier.Apply(root, new[]
        {
            new ProjectUpgradePatch
            {
                JsonPath = "screens[0].widgets[1]",
                Action = ProjectPatchAction.Replace,
                Value = JsonNode.Parse("""{"$type":"Button","id":"w2","text":"ok"}"""),
            },
        });

        Assert.True(result.AnyApplied);
        Assert.Equal("Button", root["screens"]![0]!["widgets"]![1]!["$type"]!.GetValue<string>());
    }

    [Fact]
    public void Delete_RemovesArrayElement()
    {
        var root = SampleProject();

        var result = ProjectPatchApplier.Apply(root, new[]
        {
            new ProjectUpgradePatch
            {
                JsonPath = "screens[0].widgets[0]",
                Action = ProjectPatchAction.Delete,
            },
        });

        Assert.True(result.AnyApplied);
        Assert.Single(root["screens"]![0]!["widgets"]!.AsArray());
    }

    [Fact]
    public void UnknownPath_IsSkipped_AndProjectUntouched()
    {
        var root = SampleProject();
        var before = root.ToJsonString();

        var result = ProjectPatchApplier.Apply(root, new[]
        {
            new ProjectUpgradePatch
            {
                JsonPath = "screens[9].widgets[0].$type",
                Action = ProjectPatchAction.Replace,
                Value = JsonValue.Create("Button"),
            },
        });

        Assert.False(result.AnyApplied);
        Assert.Single(result.Skipped);
        Assert.Equal(before, root.ToJsonString());
    }

    [Fact]
    public void UnknownAction_IsSkipped()
    {
        var root = SampleProject();

        var result = ProjectPatchApplier.Apply(root, new[]
        {
            new ProjectUpgradePatch { JsonPath = "screens[0].id", Action = "rename" },
        });

        Assert.False(result.AnyApplied);
        Assert.Contains("未知动作", Assert.Single(result.Skipped));
    }

    // ─── 模型响应解析 ───

    [Fact]
    public void ParseProposal_AcceptsBareArray()
    {
        var proposal = LlmProjectUpgradeAssistant.ParseProposal(
            """[{"jsonPath":"screens[0].widgets[0].$type","action":"replace","value":"ScrollLabel","reason":"改名"}]""",
            "raw");

        var patch = Assert.Single(proposal.Patches);
        Assert.Equal("screens[0].widgets[0].$type", patch.JsonPath);
        Assert.Equal("改名", patch.Reason);
    }

    [Fact]
    public void ParseProposal_AcceptsPatchesObject()
    {
        var proposal = LlmProjectUpgradeAssistant.ParseProposal(
            """{"patches":[{"jsonPath":"screens[0].id","action":"delete"}],"explanation":"清理"}""",
            "raw");

        Assert.Single(proposal.Patches);
        Assert.Equal("清理", proposal.Explanation);
    }

    [Fact]
    public void ParseProposal_RejectsWholeProjectRewrite()
    {
        // 模型把整份工程当成"一个补丁"返回 → 必须拒绝，而不是整包覆盖
        var ex = Assert.Throws<InvalidOperationException>(() =>
            LlmProjectUpgradeAssistant.ParseProposal("""{"schemaVersion":2,"screens":[]}""", "raw"));

        Assert.Contains("补丁数组", ex.Message);
    }

    [Fact]
    public void ParseProposal_InvalidJson_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            LlmProjectUpgradeAssistant.ParseProposal("not json", "raw"));
    }
}
