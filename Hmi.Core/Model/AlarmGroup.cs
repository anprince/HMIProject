namespace Hmi.Core;

/// <summary>报警分组：一组报警定义的容器（仿 TagGroup），每个分组是一张独立的报警表</summary>
public sealed class AlarmGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public List<AlarmDef> Alarms { get; set; } = new();
}
