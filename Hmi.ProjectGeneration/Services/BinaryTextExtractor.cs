using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// 从威纶通 .emtp/.exob 与 AutoShop .LD 等二进制中提取 UTF-16LE 可读串。
/// 只做启发式提取，结果用于人工核对画面文字/报警文本，不做完整格式解析。
/// </summary>
public static class BinaryTextExtractor
{
    private static readonly Regex TextRunRegex = new(
        @"[\x20-\x7E\u4e00-\u9fff\u3000-\u303f\uff00-\uffef]{2,}",
        RegexOptions.Compiled);

    public static IReadOnlyList<string> Extract(string path, int maxItems = 800)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Array.Empty<string>();

        var bytes = File.ReadAllBytes(path);
        var text = Encoding.Unicode.GetString(bytes);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();

        foreach (Match match in TextRunRegex.Matches(text))
        {
            var value = match.Value.Trim();
            if (value.Length < 2) continue;
            if (!value.Any(IsCjkOrAsciiLetter)) continue;
            if (!seen.Add(value)) continue;
            result.Add(value);
            if (result.Count >= maxItems) break;
        }

        return result;
    }

    public static async Task WriteReportAsync(string path, string outputPath, int maxItems = 800)
    {
        var strings = Extract(path, maxItems);
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await using var writer = new StreamWriter(outputPath, false, Encoding.UTF8);
        await writer.WriteLineAsync($"# 二进制可读串提取");
        await writer.WriteLineAsync($"# source: {path}");
        await writer.WriteLineAsync($"# count: {strings.Count}");
        await writer.WriteLineAsync();
        foreach (var value in strings)
            await writer.WriteLineAsync(value);
    }

    private static bool IsCjkOrAsciiLetter(char c)
        => c is >= '\u4e00' and <= '\u9fff' or >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9';
}
