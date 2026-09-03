namespace Hmi.Studio.Services;

/// <summary>系统进程服务抽象 —— 封装 Process.Start / GetProcessesByName</summary>
public interface IProcessService
{
    /// <summary>启动一个可执行文件</summary>
    void Start(string fileName, string arguments);

    /// <summary>检查指定进程是否正在运行</summary>
    bool IsProcessRunning(string processName);

    /// <summary>强制关闭所有同名进程</summary>
    void KillProcess(string processName);

    /// <summary>获取当前应用程序所在目录</summary>
    string GetAppDirectory();
}
