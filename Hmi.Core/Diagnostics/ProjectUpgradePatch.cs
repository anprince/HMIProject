using System.Text.Json.Nodes;

namespace Hmi.Core;

/// <summary>
/// AI 回传的最小改动单元。<b>只允许</b> replace / delete 两种动作，且必须带 <see cref="JsonPath"/>：
/// 让模型"重写整个工程"是不可控的（几十万字符的 base64 图片、无关字段会被顺手改掉）。
/// </summary>
public sealed class ProjectUpgradePatch
{
    /// <summary>目标节点的 JSON 路径，必须与问题清单里的路径逐字一致。</summary>
    public string JsonPath { get; set; } = "";

    /// <summary><c>replace</c> 或 <c>delete</c>。</summary>
    public string Action { get; set; } = ProjectPatchAction.Replace;

    /// <summary>替换后的值（action=replace 时必填）。</summary>
    public JsonNode? Value { get; set; }

    /// <summary>改动理由（模型自述，用于人工核对）。</summary>
    public string? Reason { get; set; }
}

/// <summary>补丁动作常量（与 AI prompt 中的约定一致）。</summary>
public static class ProjectPatchAction
{
    public const string Replace = "replace";
    public const string Delete = "delete";
}

/// <summary>一次补丁应用的结果。</summary>
public sealed class ProjectPatchResult
{
    public List<string> Applied { get; } = new();
    public List<string> Skipped { get; } = new();

    /// <summary>是否有任何改动被实际写入 JSON。</summary>
    public bool AnyApplied => Applied.Count > 0;
}

/// <summary>
/// 把 <see cref="ProjectUpgradePatch"/> 应用到工程 JSON。
/// 路径解析失败一律"跳过并记录"，绝不猜测位置——改错位置的代价远高于少改一处。
/// </summary>
public static class ProjectPatchApplier
{
    public static ProjectPatchResult Apply(JsonNode root, IEnumerable<ProjectUpgradePatch> patches)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(patches);

        var result = new ProjectPatchResult();

        foreach (var patch in patches)
        {
            if (string.IsNullOrWhiteSpace(patch.JsonPath))
            {
                result.Skipped.Add("（缺少 jsonPath）");
                continue;
            }

            if (!ProjectJsonPath.TryResolveParent(root, patch.JsonPath, out var parent, out var key))
            {
                result.Skipped.Add($"{patch.JsonPath}：路径不存在");
                continue;
            }

            switch (patch.Action?.ToLowerInvariant())
            {
                case ProjectPatchAction.Delete:
                    if (parent is JsonObject objDel) objDel.Remove(key);
                    else if (parent is JsonArray arrDel && int.TryParse(key, out var indexDel) && indexDel < arrDel.Count)
                        arrDel.RemoveAt(indexDel);
                    else
                    {
                        result.Skipped.Add($"{patch.JsonPath}：无法删除该节点");
                        continue;
                    }
                    result.Applied.Add($"删除 {patch.JsonPath}");
                    break;

                case ProjectPatchAction.Replace:
                    if (patch.Value == null)
                    {
                        result.Skipped.Add($"{patch.JsonPath}：replace 缺少 value");
                        continue;
                    }

                    var cloned = patch.Value.DeepClone();
                    if (parent is JsonObject objSet) objSet[key] = cloned;
                    else if (parent is JsonArray arrSet && int.TryParse(key, out var indexSet) && indexSet < arrSet.Count)
                        arrSet[indexSet] = cloned;
                    else
                    {
                        result.Skipped.Add($"{patch.JsonPath}：无法替换该节点");
                        continue;
                    }
                    result.Applied.Add($"替换 {patch.JsonPath}");
                    break;

                default:
                    result.Skipped.Add($"{patch.JsonPath}：未知动作 \"{patch.Action}\"");
                    break;
            }
        }

        return result;
    }
}

/// <summary>工程 JSON 路径解析（<c>screens[3].widgets[12].$type</c> 形态）。</summary>
public static class ProjectJsonPath
{
    /// <summary>解析到"最后一段的父容器"，供 replace/delete 使用。</summary>
    public static bool TryResolveParent(JsonNode root, string jsonPath, out JsonNode parent, out string key)
    {
        parent = root;
        key = "";

        var segments = Parse(jsonPath);
        if (segments.Count == 0) return false;

        JsonNode? current = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            if (current == null) return false;
            current = Step(current, segments[i]);
            if (current == null) return false;
        }

        var last = segments[^1];
        if (current == null) return false;

        parent = current;
        key = last.Index >= 0 ? last.Index.ToString() : last.Name ?? "";
        return key.Length > 0;
    }

    /// <summary>解析到目标节点本身。</summary>
    public static JsonNode? TryResolve(JsonNode root, string jsonPath)
    {
        JsonNode? current = root;
        foreach (var segment in Parse(jsonPath))
        {
            if (current == null) return null;
            current = Step(current, segment);
        }
        return current;
    }

    private static JsonNode? Step(JsonNode current, Segment segment)
    {
        if (segment.Index >= 0)
            return current is JsonArray array && segment.Index < array.Count ? array[segment.Index] : null;

        return current is JsonObject obj && segment.Name != null && obj.TryGetPropertyValue(segment.Name, out var next)
            ? next
            : null;
    }

    private readonly record struct Segment(string? Name, int Index);

    private static List<Segment> Parse(string jsonPath)
    {
        var segments = new List<Segment>();
        if (string.IsNullOrWhiteSpace(jsonPath) || jsonPath == "$") return segments;

        foreach (var token in jsonPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracket = token.IndexOf('[');
            if (bracket < 0)
            {
                segments.Add(new Segment(token, -1));
                continue;
            }

            var name = token[..bracket];
            if (name.Length > 0) segments.Add(new Segment(name, -1));

            var inner = token[(bracket + 1)..].TrimEnd(']');
            if (int.TryParse(inner, out var index)) segments.Add(new Segment(null, index));
        }

        return segments;
    }
}
