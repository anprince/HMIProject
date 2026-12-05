# MCP stdio 冒烟测试：验证 initialize / tools/list 正常应答，且 stdout 未被日志污染。
#
# 注意：不能用 `$req | & $exe` 这种一次性管道——PowerShell 会在写完立刻关闭 stdin，
# 进程读到 EOF 即退出，stdout 缓冲来不及 flush，表现为「无任何输出」。
# 真实 MCP 客户端会保持连接按请求-响应交互，故此处用 System.Diagnostics.Process 精确控制。
#
# 用法：pwsh -File Hmi.Mcp/scripts/smoke-stdio.ps1
param(
  [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"),
  [switch]$Offline
)

$ErrorActionPreference = "Stop"

$exe = $Exe
if (-not (Test-Path $exe)) {
  throw "未找到 $exe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
}

function Read-Line-WithTimeout($reader, $timeoutMs) {
  $task = $reader.ReadLineAsync()
  if ($task.Wait($timeoutMs)) { return $task.Result }
  return $null
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.Arguments = $(if ($Offline) { "--offline" } else { "" })
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.StandardInputEncoding = New-Object System.Text.UTF8Encoding($false)
$psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)

$p = [System.Diagnostics.Process]::Start($psi)
try {
  Start-Sleep -Milliseconds 500

  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"probe","version":"1.0"}}}')
  $p.StandardInput.Flush()
  $init = Read-Line-WithTimeout $p.StandardOutput 8000

  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
  $p.StandardInput.Flush()
  $tools = Read-Line-WithTimeout $p.StandardOutput 8000

  Write-Host "--- initialize ---"
  Write-Host $(if ($init) { $init } else { '<无响应（超时）>' })
  Write-Host "--- tools/list ---"
  Write-Host $(if ($tools) { $tools } else { '<无响应（超时）>' })

  if (-not $init) { throw "initialize 无响应" }
  if ($tools -notmatch '"name"\s*:\s*"echo"') { throw "tools/list 未返回 echo 工具" }

  Write-Host "SMOKE OK" -ForegroundColor Green
}
finally {
  if (-not $p.HasExited) { $p.Kill($true) }
  $err = $p.StandardError.ReadToEnd()
  if ($err) { Write-Host "--- stderr ---"; Write-Host $err }
  $p.Dispose()
}
