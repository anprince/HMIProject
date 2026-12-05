using System.Reflection;
using System.IO;
using Microsoft.CodeAnalysis;

namespace Hmi.Scripting;

/// <summary>
/// 脚本引用解析器 —— 统一管理 CSharpScriptEngine 和 RoslynLanguageService 的程序集引用。
/// 支持三种来源：默认内置引用 + 工程配置路径 + 约定目录自动发现。
/// </summary>
public static class ScriptReferenceResolver
{
    /// <summary>默认程序集引用（框架内置，始终加载）</summary>
    public static readonly Assembly[] DefaultAssemblies =
    {
        typeof(Hmi.Core.IScriptHost).Assembly,             // Hmi.Core
        typeof(ScriptGlobals).Assembly,                     // Hmi.Scripting
        typeof(System.Windows.MessageBox).Assembly,         // PresentationFramework
    };

    /// <summary>默认命名空间导入</summary>
    public static readonly string[] DefaultImports =
    {
        "System",
        "System.Math",
        "System.Linq",
        "System.Collections.Generic",
        "System.Threading",
        "System.Threading.Tasks",
        "System.Windows",
        "Hmi.Core",
        "Hmi.Scripting",
    };

    /// <summary>脚本引用 DLL 的约定存放目录（相对于工程目录）</summary>
    public const string ConventionFolder = "Scripts/References";

    // ── MetadataReference（用于 Roslyn AdhocWorkspace） ──

    private static List<MetadataReference>? _cachedDefaultMetadataRefs;

    /// <summary>获取默认元数据引用列表（带缓存）</summary>
    public static IReadOnlyList<MetadataReference> GetDefaultMetadataReferences()
    {
        if (_cachedDefaultMetadataRefs != null) return _cachedDefaultMetadataRefs;

        var assemblies = new[]
        {
            typeof(object).Assembly,
            typeof(Console).Assembly,
            typeof(Enumerable).Assembly,
            typeof(Hmi.Core.IScriptHost).Assembly,
            typeof(ScriptGlobals).Assembly,
            typeof(System.ComponentModel.INotifyPropertyChanged).Assembly,
            typeof(System.Windows.MessageBox).Assembly,     // PresentationFramework
            typeof(System.Windows.Input.ICommand).Assembly, // WindowsBase
            typeof(System.Windows.Media.Brush).Assembly,    // PresentationCore
        };

        _cachedDefaultMetadataRefs = assemblies
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .ToList<MetadataReference>();

        return _cachedDefaultMetadataRefs;
    }

    /// <summary>
    /// 获取完整的元数据引用列表（默认 + 自定义路径）。
    /// 用于 Roslyn AdhocWorkspace / CompletionService。
    /// </summary>
    public static IReadOnlyList<MetadataReference> GetMetadataReferences(
        IEnumerable<string>? customPaths = null)
    {
        var refs = new List<MetadataReference>(GetDefaultMetadataReferences());

        if (customPaths != null)
        {
            foreach (var path in customPaths)
            {
                try
                {
                    if (File.Exists(path))
                        refs.Add(MetadataReference.CreateFromFile(path));
                }
                catch { /* 跳过损坏/不兼容的 DLL */ }
            }
        }

        return refs;
    }

    // ── Assembly（用于 CSharpScriptEngine.Compile） ──

    /// <summary>
    /// 获取程序集引用列表（默认 + 自定义路径）。
    /// 用于 CSharpScript.Create 的 ScriptOptions.WithReferences。
    /// </summary>
    public static Assembly[] GetAssemblies(
        IEnumerable<string>? customPaths = null)
    {
        var list = new List<Assembly>(DefaultAssemblies);

        if (customPaths != null)
        {
            foreach (var path in customPaths)
            {
                try
                {
                    if (File.Exists(path))
                        list.Add(Assembly.LoadFrom(path));
                }
                catch { /* 跳过无法加载的 DLL */ }
            }
        }

        return list.ToArray();
    }

    // ── 路径解析 ──

    /// <summary>从约定目录扫描 DLL 路径</summary>
    public static IEnumerable<string> DiscoverConventionPaths(string projectDirectory)
    {
        var refDir = Path.Combine(projectDirectory, ConventionFolder);
        if (Directory.Exists(refDir))
        {
            foreach (var dll in Directory.GetFiles(refDir, "*.dll"))
                yield return dll;
        }
    }

    /// <summary>
    /// 合并所有引用路径：工程配置 + 约定目录（去重）。
    /// 相对路径会被解析为基于工程目录的绝对路径。
    /// </summary>
    public static List<string> MergeReferencePaths(
        IEnumerable<string>? projectRefs,
        string? projectDirectory)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (projectRefs != null)
        {
            foreach (var p in projectRefs)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;

                // 相对路径 → 基于工程目录解析为绝对路径
                var resolved = Path.IsPathRooted(p)
                    ? p
                    : (projectDirectory != null ? Path.GetFullPath(Path.Combine(projectDirectory, p)) : p);

                // 验证文件存在才添加
                if (File.Exists(resolved))
                    paths.Add(resolved);
            }
        }

        // 约定目录自动发现（兜底）
        if (!string.IsNullOrEmpty(projectDirectory))
        {
            foreach (var p in DiscoverConventionPaths(projectDirectory))
                paths.Add(p);
        }

        return paths.ToList();
    }
}
