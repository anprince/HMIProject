using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Hmi.Studio.Services;

/// <summary>System.Diagnostics.Process 实现</summary>
public class SystemProcessService : IProcessService
{
    public void Start(string fileName, string arguments)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        });
    }

    public bool IsProcessRunning(string processName)
    {
        var existing = Process.GetProcessesByName(processName);
        return existing.Length > 0;
    }

    public void KillProcess(string processName)
    {
        foreach (var p in Process.GetProcessesByName(processName))
        {
            try { p.Kill(); p.WaitForExit(2000); }
            catch { /* 进程已退出或其他异常，忽略 */ }
        }
    }

    public string GetAppDirectory()
    {
        var dir = Path.GetDirectoryName(Assembly.GetEntryAssembly()?.Location);
        return dir ?? ".";
    }
}
