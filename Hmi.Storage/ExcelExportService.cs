using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Hmi.Core;

namespace Hmi.Storage;

/// <summary>Excel/CSV 导出服务——变量表/配方/趋势数据导出（M4-2）</summary>
public class ExcelExportService
{
    /// <summary>默认分组名（CSV 导入时无分组名列或空分组名的变量归入此分组）</summary>
    public const string DefaultGroupName = "默认分组";

    /// <summary>导出变量表为 CSV（带 GroupName 分组列，仿配方版）</summary>
    public static string ExportTagsToCsv(List<TagGroup> groups)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GroupName,Name,DeviceId,DataType,Address,Scan,Scale,Offset,Unit,Comment");
        foreach (var g in groups)
        {
            foreach (var t in g.Tags)
            {
                sb.AppendLine($"\"{g.Name}\",\"{t.Name}\",\"{t.DeviceId}\",{t.DataType},{t.Address},{t.Scan}," +
                              $"{t.Scale},{t.Offset},\"{t.Unit ?? ""}\",\"{t.Comment ?? ""}\"");
            }
        }
        return sb.ToString();
    }

    /// <summary>从 CSV 导入变量（按 GroupName 归组，空分组名归入默认分组）</summary>
    public static List<TagGroup> ImportTagsFromCsv(string csvContent)
    {
        var groups = new List<TagGroup>();
        using var reader = new StringReader(csvContent);
        var header = reader.ReadLine(); // skip header
        if (header == null) return groups;

        TagGroup? GetGroup(string groupName)
        {
            var normalized = string.IsNullOrWhiteSpace(groupName) ? DefaultGroupName : groupName.Trim();
            var group = groups.FirstOrDefault(g => g.Name == normalized);
            if (group == null)
            {
                group = new TagGroup { Name = normalized };
                groups.Add(group);
            }
            return group;
        }

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var parts = ParseCsvLine(line);
            if (parts.Length < 4) continue;

            // 兼容无 GroupName 列的旧 CSV（parts[0]=Name）
            bool hasGroup = parts.Length > 9;
            int offset = hasGroup ? 1 : 0;
            var tag = new Tag
            {
                Name = parts[offset],
                DeviceId = parts.Length > offset + 1 ? parts[offset + 1] : "",
                DataType = parts.Length > offset + 2 && Enum.TryParse<DataType>(parts[offset + 2], out var dt) ? dt : DataType.Double,
                Address = parts.Length > offset + 3 ? parts[offset + 3] : "",
                Scan = parts.Length > offset + 4 && Enum.TryParse<ScanClass>(parts[offset + 4], out var sc) ? sc : ScanClass.Normal,
                Scale = parts.Length > offset + 5 && double.TryParse(parts[offset + 5], out var scale) ? scale : 1,
                Offset = parts.Length > offset + 6 && double.TryParse(parts[offset + 6], out var off) ? off : 0,
                Unit = parts.Length > offset + 7 ? parts[offset + 7] : "",
                Comment = parts.Length > offset + 8 ? parts[offset + 8] : ""
            };
            var groupName = hasGroup ? parts[0] : "";
            GetGroup(groupName)!.Tags.Add(tag);
        }
        return groups;
    }

    /// <summary>导出配方为 CSV</summary>
    public static string ExportRecipesToCsv(List<RecipeGroup> groups)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GroupId,GroupName,RecipeName,TagName,Value,Min,Max");
        foreach (var g in groups)
        {
            foreach (var r in g.Recipes)
            {
                foreach (var f in r.Fields)
                {
                    sb.AppendLine($"\"{g.Id}\",\"{g.Name}\",\"{r.Name}\",\"{f.TagName}\"," +
                                  $"{f.Value},{f.Min},{f.Max}");
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>导出趋势样本为 CSV</summary>
    public static string ExportTrendSamplesToCsv(Dictionary<string, List<(DateTime Time, double Value)>> data)
    {
        // 收集所有时间点
        var allTimes = new SortedSet<DateTime>();
        foreach (var kv in data)
            foreach (var (time, _) in kv.Value)
                allTimes.Add(time);

        var tagNames = data.Keys.OrderBy(k => k).ToList();
        var sb = new StringBuilder();

        // Header
        sb.Append("Time");
        foreach (var name in tagNames)
            sb.Append($",\"{name}\"");
        sb.AppendLine();

        // Data
        foreach (var time in allTimes)
        {
            sb.Append(time.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            foreach (var name in tagNames)
            {
                var val = data[name].FirstOrDefault(x => x.Time == time).Value;
                sb.Append(',');
                sb.Append(val != default ? val.ToString("F3", CultureInfo.InvariantCulture) : "");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>导出为 Excel (.xlsx) 文件（使用文本格式，无需 ClosedXML）</summary>
    public static void SaveCsvFile(string content, string filePath)
    {
        File.WriteAllText(filePath, content, Encoding.UTF8);
    }

    /// <summary>保存 CSV 并返回文件路径</summary>
    public static string SaveTagsToCsv(List<TagGroup> groups, string directory)
    {
        var filePath = Path.Combine(directory, $"Tags_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        Directory.CreateDirectory(directory);
        File.WriteAllText(filePath, ExportTagsToCsv(groups), Encoding.UTF8);
        return filePath;
    }

    /// <summary>保存配方 CSV</summary>
    public static string SaveRecipesToCsv(List<RecipeGroup> groups, string directory)
    {
        var filePath = Path.Combine(directory, $"Recipes_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        Directory.CreateDirectory(directory);
        File.WriteAllText(filePath, ExportRecipesToCsv(groups), Encoding.UTF8);
        return filePath;
    }

    private static string[] ParseCsvLine(string line)
    {
        var result = new List<string>();
        bool inQuotes = false;
        var current = new StringBuilder();

        foreach (var c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString().Trim());
        return result.ToArray();
    }
}
