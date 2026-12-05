namespace Hmi.Cli;

/// <summary>
/// 极简参数解析（不引入 <c>System.CommandLine</c>）：一个命令 + 若干 <c>--选项</c> + 位置参数。
/// </summary>
/// <remarks>
/// 与 <c>tools/Hmi.ProjectDoctor</c> 的手写风格保持一致。解析失败不抛异常，而是设置
/// <see cref="Error"/> 由调用方统一转成「用法错误 + 退出码 1」——CLI 的第一条纪律是
/// **任何错误都必须有结构化输出**，脚本才能据此分支。
/// </remarks>
internal sealed class CliArgs
{
    public string? Command { get; private set; }
    public string? Project { get; private set; }
    public string? Screen { get; private set; }
    public bool All { get; private set; }
    public string? Out { get; private set; }
    public double Scale { get; private set; } = 1.0;
    public string? Group { get; private set; }
    public string? Filter { get; private set; }
    public string? Target { get; private set; }
    public string Configuration { get; private set; } = "Debug";
    public string? Role { get; private set; }
    public int TimeoutSeconds { get; private set; } = 60;
    public string? Exe { get; private set; }

    /// <summary><c>--wait-ready</c> 是否被显式写出（当前恒为默认行为，仅用于文档可复制）。</summary>
    public bool WaitReady { get; private set; }
    public List<string> Positional { get; } = new();
    public string? Error { get; private set; }

    /// <summary>画面键：<c>--screen</c> 优先，否则取第一个位置参数（<c>hmi screen 主画面</c>）。</summary>
    public string? ScreenKey => Screen ?? (Positional.Count > 0 ? Positional[0] : null);

    public static CliArgs Parse(string[] argv)
    {
        var a = new CliArgs();

        for (var i = 0; i < argv.Length; i++)
        {
            var arg = argv[i];

            // 帮助优先于一切：`hmi --help` 不能被当成"未知选项"
            if (arg is "-h" or "--help") { a.Command = "help"; continue; }

            switch (arg)
            {
                case "-p" or "--project":
                    a.Project = a.Next(argv, ref i, arg);
                    break;

                case "--screen":
                    a.Screen = a.Next(argv, ref i, arg);
                    break;

                case "--all":
                    a.All = true;
                    break;

                case "-o" or "--out":
                    a.Out = a.Next(argv, ref i, arg);
                    break;

                case "--scale":
                    var scaleText = a.Next(argv, ref i, arg);
                    if (scaleText != null)
                    {
                        if (!double.TryParse(scaleText, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var scale) || scale <= 0)
                            a.Error = $"--scale 必须是正数（1.0 = 原尺寸），收到 \"{scaleText}\"";
                        else
                            a.Scale = scale;
                    }
                    break;

                case "--group":
                    a.Group = a.Next(argv, ref i, arg);
                    break;

                case "--filter":
                    a.Filter = a.Next(argv, ref i, arg);
                    break;

                case "--target":
                    a.Target = a.Next(argv, ref i, arg);
                    break;

                case "-c" or "--configuration":
                    a.Configuration = a.Next(argv, ref i, arg) ?? "Debug";
                    break;

                case "--role":
                    a.Role = a.Next(argv, ref i, arg);
                    break;

                case "--timeout":
                    var timeoutText = a.Next(argv, ref i, arg);
                    if (timeoutText != null)
                    {
                        if (!int.TryParse(timeoutText, out var seconds) || seconds <= 0)
                            a.Error = $"--timeout 必须是正整数秒，收到 \"{timeoutText}\"";
                        else
                            a.TimeoutSeconds = seconds;
                    }
                    break;

                case "--exe":
                    a.Exe = a.Next(argv, ref i, arg);
                    break;

                case "--wait-ready":
                    // 等就绪本来就是 studio/runtime 的默认行为；接受这个显式写法只是为了让
                    // 文档里出现的命令可以直接复制执行（也留出将来改成可选的位置）
                    a.WaitReady = true;
                    break;

                default:
                    if (arg.StartsWith('-') && arg.Length > 1)
                    {
                        a.Error = $"未知选项 \"{arg}\"";
                    }
                    else if (a.Command is null)
                    {
                        a.Command = arg;
                    }
                    else
                    {
                        a.Positional.Add(arg);
                    }
                    break;
            }

            if (a.Error != null) return a;
        }

        if (a.Command is "-h" or "--help" or "help") a.Command = "help";

        if (a.All && a.Screen != null)
            a.Error = "--all 与 --screen 不能同时使用";

        return a;
    }

    /// <summary>取下一个 token 作为取值；缺失时记错误。</summary>
    private string? Next(string[] argv, ref int i, string name)
    {
        if (i + 1 >= argv.Length)
        {
            Error = $"选项 {name} 缺少取值";
            return null;
        }

        return argv[++i];
    }
}
