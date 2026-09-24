# 写工具的四条不变式回归（真机，需 Studio 在运行且已开启自动化服务）：
#
#   1. 一次工具调用 = 一步撤销：add_widget（新增 + 2 个属性）只应让 undoCount 增加 1。
#      曾经的问题：新增算一步、每个属性各算一步，用户要按 N 次 Ctrl+Z 才能撤掉 agent 的一次操作。
#   2. 撤销后不留幽灵选中：被撤销掉的控件 Id 不应继续出现在 selectedWidgetIds 里。
#      曾经的问题：属性面板会显示已不存在的控件，后续按该 Id 的操作会命中无效对象。
#   3. update_screen 同样是一次调用一步撤销：同时改分层引用与遮罩也只增加 1。
#   4. update_screen 校验失败（重名等）时**一个字段都不改**：避免留下半改状态。
#
# 脚本结束时会撤销自己造成的改动（工程内容回到运行前的状态）。
# 用法：pwsh -NoProfile -File Hmi.Mcp/scripts/smoke-write-undo.ps1
#
# 只针对 Studio：写工程类工具（add_widget / undo）只存在于设计端。连接信息按角色分文件，
# 因此这里显式带 --role studio —— 运行端同时开着也不会连错目标。
param(
  [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $Exe)) {
  throw "未找到 $Exe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
}

$tokenFile = Join-Path $env:LOCALAPPDATA "HmiStudio\automation.token.studio.json"
if (-not (Test-Path $tokenFile)) {
  throw "未找到 Studio 连接信息 $tokenFile —— 请先启动 Studio 并开启「参数配置 → 自动化服务(MCP)」"
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.Arguments = "--http-bridge --role studio"
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true

$p = [System.Diagnostics.Process]::Start($psi)

function Read-Line-WithTimeout($reader, $timeoutMs) {
  $task = $reader.ReadLineAsync()
  if ($task.Wait($timeoutMs)) { return $task.Result }
  throw "等待响应超时"
}

# 发一次 tools/call，返回内层 JSON（服务端把工具返回值放在 content[0].text 里）
function Invoke-Tool($id, $name, $argsJson) {
  $payload = "{""jsonrpc"":""2.0"",""id"":$id,""method"":""tools/call"",""params"":{""name"":""$name"",""arguments"":$argsJson}}"
  $p.StandardInput.WriteLine($payload)
  $p.StandardInput.Flush()

  $line = Read-Line-WithTimeout $p.StandardOutput 30000
  $outer = $line | ConvertFrom-Json
  if ($outer.error) { throw "工具 $name 返回错误: $($outer.error.message)" }
  return ($outer.result.content[0].text | ConvertFrom-Json)
}

try {
  Start-Sleep -Milliseconds 500
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"write-undo-probe","version":"1"}}}')
  $p.StandardInput.Flush()
  $null = Read-Line-WithTimeout $p.StandardOutput 15000
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.Flush()

  $before = Invoke-Tool 2 "studio_status" "{}"
  Write-Host "起始 undoCount = $($before.undoCount)，画面 = $($before.currentScreenName)"

  $added = Invoke-Tool 3 "add_widget" '{"type":"TextLabel","x":300,"y":400,"properties":{"Text":"撤销回归","FontSize":14}}'
  $widgetId = $added.widgetId
  if (-not $widgetId) { throw "add_widget 未返回 widgetId：$($added | ConvertTo-Json -Compress)" }

  $afterAdd = Invoke-Tool 4 "studio_status" "{}"
  $delta = $afterAdd.undoCount - $before.undoCount
  Write-Host "add_widget 后 undoCount = $($afterAdd.undoCount)（增量 $delta，期望 1）"

  # 撤销 + 复查
  $null = Invoke-Tool 5 "undo" "{}"
  $afterUndo = Invoke-Tool 6 "studio_status" "{}"

  $failures = @()
  if ($delta -ne 1) { $failures += "一次 add_widget 产生了 $delta 步撤销（期望 1）" }
  if ($afterUndo.undoCount -ne $before.undoCount) {
    $failures += "撤销后 undoCount = $($afterUndo.undoCount)，期望回到 $($before.undoCount)"
  }
  if ($afterUndo.selectedWidgetIds -contains $widgetId) {
    $failures += "撤销后选中集合里仍残留已删除控件 $widgetId（幽灵选中）"
  }

  # ── 3/4. update_screen：校验失败一个字段都不改；多字段仍是一步撤销 ──
  $screens = Invoke-Tool 7 "list_screens" "{}"
  $target = $screens | Where-Object { $_.id -eq $before.currentScreenId }
  if (-not $target) { throw "当前画面未出现在 list_screens 里：$($before.currentScreenId)" }
  $other = $screens | Where-Object { $_.id -ne $target.id } | Select-Object -First 1

  # ① 校验拒绝：改成另一张画面的名字（同时想改底层引用）→ 期望 ok=false 且两处都原样
  $reject = Invoke-Tool 8 "update_screen" (ConvertTo-Json -Compress -InputObject @{
    screen = $target.id; name = $other.name; bottomScreen = 'none' })
  $afterReject = (Invoke-Tool 9 "list_screens" "{}") | Where-Object { $_.id -eq $target.id }
  Write-Host "校验拒绝：ok=$($reject.ok) 错误=$($reject.error)"

  # ② 多字段修改（名称 + 底层引用）→ 一步撤销 → 两个字段一起回退
  $scratchName = "$($target.name)_smoke$(Get-Random -Maximum 9999)"
  $undoBefore = (Invoke-Tool 10 "studio_status" "{}").undoCount
  $updated = Invoke-Tool 11 "update_screen" (ConvertTo-Json -Compress -InputObject @{
    screen = $target.id; name = $scratchName; bottomScreen = 'none' })
  $undoAfter = (Invoke-Tool 12 "studio_status" "{}").undoCount
  $deltaScreen = $undoAfter - $undoBefore
  $null = Invoke-Tool 13 "undo" "{}"
  $restored = (Invoke-Tool 14 "list_screens" "{}") | Where-Object { $_.id -eq $target.id }
  Write-Host "update_screen（2 字段）后 undoCount 增量 = $deltaScreen（期望 1）"

  if ($reject.ok -ne $false) { $failures += "重名的 update_screen 竟然成功了：$($updated | ConvertTo-Json -Compress)" }
  if ($afterReject.name -ne $target.name -or $afterReject.bottomScreenId -ne $target.bottomScreenId) {
    $failures += "校验失败后画面字段被改动：name=$($afterReject.name) bottom=$($afterReject.bottomScreenId)（期望 $($target.name) / $($target.bottomScreenId)）"
  }
  if ($updated.name -ne $scratchName) { $failures += "update_screen 未生效：$($updated | ConvertTo-Json -Compress)" }
  if ($deltaScreen -ne 1) { $failures += "一次 update_screen（2 个字段）产生了 $deltaScreen 步撤销（期望 1）" }
  if ($restored.name -ne $target.name -or $restored.bottomScreenId -ne $target.bottomScreenId) {
    $failures += "撤销后画面未回到原样：$($restored | ConvertTo-Json -Compress)"
  }

  if ($failures.Count -gt 0) {
    foreach ($f in $failures) { Write-Host "FAIL: $f" -ForegroundColor Red }
    exit 1
  }

  Write-Host "WRITE-UNDO OK（一次调用一步撤销、撤销后无幽灵选中、update_screen 校验不改字段且可整体回退）" -ForegroundColor Green
}
finally {
  if (-not $p.HasExited) { $p.Kill($true) }
  $err = $p.StandardError.ReadToEnd()
  if ($err) { Write-Host "--- bridge stderr ---"; Write-Host $err }
  $p.Dispose()
}
