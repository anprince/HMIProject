using System.Runtime.CompilerServices;

// 让单元测试能直接驱动 Program.RunAsync（CLI 本身不对外暴露 API，
// 与 tools/Hmi.ProjectDoctor 的做法一致）
[assembly: InternalsVisibleTo("Hmi.Tests")]
