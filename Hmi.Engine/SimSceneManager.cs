using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hmi.Core;
using Hmi.Drivers;

namespace Hmi.Engine;

/// <summary>模拟场景条目——单个变量的模拟配置</summary>
public sealed class SimEntry
{
    public string TagName { get; set; } = "";
    public string DataType { get; set; } = "Double";
    public string BehaviorType { get; set; } = "Fixed";
    public object? InitialValue { get; set; }
    public Dictionary<string, double> BehaviorParams { get; set; } = new();
}

/// <summary>模拟联动规则</summary>
public sealed class SimLinkEntry
{
    public string SourceTag { get; set; } = "";
    public Dictionary<string, object> Targets { get; set; } = new();
}

/// <summary>模拟场景文件——保存完整的 SimDriver 配置</summary>
public sealed class SimSceneData
{
    public string Name { get; set; } = "Untitled";
    public string DeviceId { get; set; } = "Sim1";
    public List<SimEntry> Entries { get; set; } = new();
    public List<SimLinkEntry> Links { get; set; } = new();
}

/// <summary>模拟场景管理器——保存/加载 .simscene JSON 文件</summary>
public static class SimSceneManager
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>从文件加载模拟场景</summary>
    public static SimSceneData Load(string filePath)
    {
        if (!File.Exists(filePath))
            return new SimSceneData();

        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<SimSceneData>(json, Options) ?? new SimSceneData();
    }

    /// <summary>保存模拟场景到文件</summary>
    public static void Save(string filePath, SimSceneData scene)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (dir != null && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(scene, Options);
        File.WriteAllText(filePath, json);
    }

    /// <summary>根据场景配置创建 SimDriver 实例</summary>
    public static SimDriver CreateDriver(SimSceneData scene)
    {
        var driver = new SimDriver(scene.DeviceId);

        foreach (var entry in scene.Entries)
        {
            var initialValue = ParseInitialValue(entry);
            var behavior = CreateBehavior(entry);
            driver.Register(entry.TagName, initialValue, behavior);
        }

        foreach (var link in scene.Links)
        {
            driver.AddLink(new SimLink
            {
                SourceTag = link.SourceTag,
                Targets = new Dictionary<string, object>(link.Targets)
            });
        }

        return driver;
    }

    /// <summary>从文件创建 SimDriver（一步到位）</summary>
    public static SimDriver LoadAndCreate(string filePath)
    {
        var scene = Load(filePath);
        return CreateDriver(scene);
    }

    private static object ParseInitialValue(SimEntry entry)
    {
        if (entry.InitialValue == null)
            return 0.0;

        if (entry.InitialValue is JsonElement je)
        {
            return entry.DataType switch
            {
                "Int32" or "Int" => (object)je.GetInt32(),
                "Boolean" or "Bool" => je.GetBoolean(),
                "String" => je.GetString() ?? "",
                _ => je.GetDouble()
            };
        }

        return entry.InitialValue;
    }

    private static SimBehavior? CreateBehavior(SimEntry entry)
    {
        var p = entry.BehaviorParams;

        return entry.BehaviorType switch
        {
            "RandomWalk" => new RandomWalkBehavior(
                p.GetValueOrDefault("min", 0), p.GetValueOrDefault("max", 100), p.GetValueOrDefault("step", 1)),
            "Increment" => new IncrementBehavior(
                p.GetValueOrDefault("step", 1), p.GetValueOrDefault("max", 100)),
            "Toggle" => new ToggleBehavior(
                (int)p.GetValueOrDefault("periodTicks", 10)),
            "Sine" => new SineBehavior(
                p.GetValueOrDefault("amplitude", 50), p.GetValueOrDefault("period", 100), p.GetValueOrDefault("offset", 50)),
            _ => null // Fixed — will use FixedBehavior if null
        };
    }
}
