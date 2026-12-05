# 验证 stdio → HTTP 转发链路（CodeBuddy / Claude 等只支持 stdio 的客户端走的就是这条路）。
#
# 被测对象是 Hmi.Mcp.exe 的 --http-bridge 模式——与客户端实际 spawn 的命令完全相同，
# 因此这个脚本通过 = 客户端接入后大概率也能用。
#
# 用法：
#   pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role studio
#   pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role runtime
#   pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1              # 自动模式：要求恰好一个目标存活
# 前置：目标在运行且自动化服务已启用（Studio 在「参数配置 → 自动化服务(MCP)」开启；
#       运行端读 automation-settings.runtime.json，默认就是开启 + 只读）。
#
# 两个目标同时存活时，不带 -Role 的自动模式**必须明确报错**（而不是随机挑一个）——
# 这本身就是本脚本的一条断言。
param(
  [ValidateSet('studio', 'runtime')]
  [string]$Role
)

$ErrorActionPreference = "Stop"

$exe = Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"
if (-not (Test-Path $exe)) {
  throw "未找到 $exe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
}

function Get-TokenPath([string]$r) { Join-Path $env:LOCALAPPDATA "HmiStudio\automation.token.$r.json" }

function Test-TargetAlive([string]$r) {
  $path = Get-TokenPath $r
  if (-not (Test-Path $path)) { return $false }
  $dto = Get-Content $path -Raw | ConvertFrom-Json
  return [bool](Get-Process -Id $dto.pid -ErrorAction SilentlyContinue)
}

$alive = @('studio', 'runtime') | Where-Object { Test-TargetAlive $_ }

if ($Role) {
  if ($alive -notcontains $Role) {
    throw "未找到存活的 $Role 目标（连接信息：$(Get-TokenPath $Role)）—— 请先启动并启用自动化服务"
  }
}
elseif ($alive.Count -eq 0) {
  throw "没有存活的自动化目标 —— 请先启动 Studio 或运行端并启用自动化服务"
}

# 自动模式且两个都活着 → 期望的是「明确报错」，不是成功
$expectAmbiguous = (-not $Role) -and ($alive.Count -gt 1)
$target = if ($Role) { $Role } elseif ($alive.Count -eq 1) { $alive[0] } else { $null }

function Read-Line-WithTimeout($reader, $timeoutMs) {
  $task = $reader.ReadLineAsync()
  if ($task.Wait($timeoutMs)) { return $task.Result }
  return $null
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
# 自动模式（不带 --role）保持原样：这正是要验证「两目标并存时报错」的路径
$psi.Arguments = if ($Role) { "--http-bridge --role $Role" } else { "--http-bridge" }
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

  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"bridge-probe","version":"1"}}}')
  $p.StandardInput.Flush()
  $init = Read-Line-WithTimeout $p.StandardOutput 15000

  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
  $p.StandardInput.Flush()
  $tools = Read-Line-WithTimeout $p.StandardOutput 20000

  Write-Host "--- initialize（前 200 字）---"
  Write-Host $(if ($init) { $init.Substring(0, [Math]::Min(200, $init.Length)) } else { '<无响应（超时）>' })
  Write-Host "--- tools/list（前 160 字）---"
  Write-Host $(if ($tools) { $tools.Substring(0, [Math]::Min(160, $tools.Length)) } else { '<无响应（超时）>' })

  if (-not $init) { throw "initialize 无响应" }
  if ($init -notmatch 'serverInfo') { throw "initialize 响应异常" }

  if ($expectAmbiguous) {
    # 两个目标都在跑：握手仍合法、工具表为空、真正调用时报「请用 --role 指定」
    $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"studio_status","arguments":{}}}')
    $p.StandardInput.Flush()
    $call = Read-Line-WithTimeout $p.StandardOutput 20000

    Write-Host "--- tools/call（期望报错，前 300 字）---"
    Write-Host $(if ($call) { $call.Substring(0, [Math]::Min(300, $call.Length)) } else { '<无响应（超时）>' })

    if ($tools -notmatch '"tools":\s*\[\s*\]') { throw "自动模式在两目标并存时不应返回工具表" }
    if (-not $call) { throw "自动模式未返回错误响应" }
    if ($call -notmatch '--role') { throw "自动模式的错误里没有 --role 指引：$call" }

    Write-Host "BRIDGE OK（自动模式：两目标并存时明确报错，未随机挑目标）" -ForegroundColor Green
    return
  }

  # 指定了角色（或自动模式下恰好只有一个存活）：走真实调用
  $callTool = if ($target -eq 'runtime') { 'runtime_status' } else { 'studio_status' }
  $keyTool = if ($target -eq 'runtime') { 'write_tag' } else { 'add_widget' }

  $p.StandardInput.WriteLine("{""jsonrpc"":""2.0"",""id"":3,""method"":""tools/call"",""params"":{""name"":""$callTool"",""arguments"":{}}}")
  $p.StandardInput.Flush()
  $status = Read-Line-WithTimeout $p.StandardOutput 20000

  Write-Host "--- tools/call $callTool（前 300 字）---"
  Write-Host $(if ($status) { $status.Substring(0, [Math]::Min(300, $status.Length)) } else { '<无响应（超时）>' })

  if ($tools -notmatch "`"name`":\s*`"$callTool`"") { throw "tools/list 未返回 $callTool" }
  if ($tools -notmatch "`"name`":\s*`"$keyTool`"") { throw "tools/list 未返回 $keyTool（工具注册不完整？）" }
  if (-not $status) { throw "$callTool 调用无响应" }
  if (($target -eq 'runtime') -and ($status -notmatch 'currentScreenId')) { throw "runtime_status 调用失败：$status" }
  if (($target -eq 'studio') -and ($status -notmatch 'currentScreenName')) { throw "studio_status 调用失败：$status" }

  Write-Host "BRIDGE OK（role=$target，工具调用成功）" -ForegroundColor Green
}
finally {
  if (-not $p.HasExited) { $p.Kill($true) }
  $err = $p.StandardError.ReadToEnd()
  if ($err) { Write-Host "--- bridge stderr ---"; Write-Host $err }
  $p.Dispose()
}
