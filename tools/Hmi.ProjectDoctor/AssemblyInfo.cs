using System.Runtime.CompilerServices;

// 让单元测试能直接驱动 FixRules / ProjectDiagnoser（工具本身不对外暴露 API）
[assembly: InternalsVisibleTo("Hmi.Tests")]
