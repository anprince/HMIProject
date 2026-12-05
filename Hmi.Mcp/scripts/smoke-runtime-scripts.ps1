# Runtime 脚本功能真机冒烟（需 Runtime 在运行且启用自动化服务）：
#   1) runtime_status：工程加载、设备状态
#   2) script_status：脚本执行指标（次数/失败/隔离）两次采样，验证定时与联动脚本真实增长
#   3) read_tag：脚本写入落库确认（SmokeTest.Counter → D200，联动 Flag → D202）
#
# 前置：工程内置冒烟资产（MCPAuto 已内置，其他工程可照抄）：
#   变量组 SmokeTest（绑 ModbusPro 本机内存，不碰真实 PLC）：Counter@D200、Flag@D202
#   脚本 smoke-timer（OnTimer 300ms，Counter 自增）、smoke-cascade（OnTagChange Counter → 写 Flag）
#
# 用法：pwsh -File Hmi.Mcp/scripts/smoke-runtime-scripts.ps1
#   前置冒烟（可选）：pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role runtime
$ErrorActionPreference = "Stop"

$exe = Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"
if (-not (Test-Path $exe)) {
  throw "未找到 $exe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
}

$tokenFile = Join-Path $env:LOCALAPPDATA "HmiStudio/automation.token.runtime.json"
if (-not (Test-Path $tokenFile)) {
  throw "没有存活的运行端自动化目标（连接信息 $tokenFile 不存在）——请先启动 Runtime 并启用自动化服务"
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.Arguments = "--http-bridge --role runtime"
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.StandardInputEncoding = New-Object System.Text.UTF8Encoding($false)
$psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)

$p = [System.Diagnostics.Process]::Start($psi)
try {
  Start-Sleep -Milliseconds 800
  function Read-Line-WithTimeout($reader, $timeoutMs) {
    $task = $reader.ReadLineAsync()
    if ($task.Wait($timeoutMs)) { return $task.Result }
    return $null
  }
  function Send-Rpc($obj) {
    $p.StandardInput.WriteLine(($obj | ConvertTo-Json -Depth 12 -Compress))
    $p.StandardInput.Flush()
    $line = Read-Line-WithTimeout $p.StandardOutput 30000
    if (-not $line) { throw "无响应（超时）: $($obj.method)" }
    return ($line | ConvertFrom-Json)
  }
  function Call-Tool($name, $toolArgs, $id) {
    $r = Send-Rpc @{ jsonrpc = "2.0"; id = $id; method = "tools/call"
                     params = @{ name = $name; arguments = $toolArgs } }
    if ($r.result.isError) { throw "工具 $name 返回错误: $($r.result.content[0].text)" }
    return ($r.result.content[0].text | ConvertFrom-Json)
  }

  Send-Rpc @{ jsonrpc = "2.0"; id = 1; method = "initialize"
              params = @{ protocolVersion = "2025-06-18"; capabilities = @{}
                          clientInfo = @{ name = "smoke"; version = "1" } } } | Out-Null
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.Flush()

  # ─── 1. 工程健康 ───
  $status = Call-Tool "runtime_status" @{} 2
  $devices = ($status.devices | ForEach-Object { "$($_.deviceId):$(if ($_.connected) { 'on' } else { 'off' })" }) -join ", "
  Write-Host "工程已加载：设备 [$devices]（SmokeTest 绑 ModbusPro 本机内存，与真实设备无关）"

  # ─── 2. 脚本指标两次采样 ───
  $s1 = (Call-Tool "script_status" @{} 3).scripts
  Write-Host ("第1次: " + (($s1 | ForEach-Object { "$($_.name): exec=$($_.executions) fail=$($_.failures) quarantined=$($_.quarantined)" }) -join " | "))
  Start-Sleep -Seconds 3
  $s2 = (Call-Tool "script_status" @{} 4).scripts
  Write-Host ("第2次: " + (($s2 | ForEach-Object { "$($_.name): exec=$($_.executions) fail=$($_.failures) quarantined=$($_.quarantined)" }) -join " | "))

  $t1 = ($s1 | Where-Object { $_.id -eq "smoke-timer" }).executions
  $t2 = ($s2 | Where-Object { $_.id -eq "smoke-timer" }).executions
  $c1 = ($s1 | Where-Object { $_.id -eq "smoke-cascade" }).executions
  $c2 = ($s2 | Where-Object { $_.id -eq "smoke-cascade" }).executions
  Write-Host "3 秒增量: 定时脚本 +$($t2 - $t1)（预期 ≈10）, 联动脚本 +$($c2 - $c1)（预期 ≈10）"
  if (-not ($t2 -gt $t1 -and $c2 -gt $c1)) { throw "脚本指标未增长——OnTimer/OnTagChange 触发链未生效" }
  if (($s2 | Where-Object { $_.quarantined }).Count -gt 0) { throw "存在被隔离的脚本（abandoned>0）——超时/死循环防护被触发" }

  # ─── 3. 写入落库确认 ───
  $counter = Call-Tool "read_tag" @{ tag = "SmokeTest.Counter" } 5
  $flag = Call-Tool "read_tag" @{ tag = "SmokeTest.Flag" } 6
  Write-Host "Counter=$($counter.value)（D200，质量 $($counter.quality)）, Flag=$($flag.value)（D202，联动写入）"
  if ($counter.quality -ne "Good") { throw "SmokeTest.Counter 质量非 Good——本机内存读写链路异常" }

  Write-Host "SMOKE RUNTIME SCRIPTS OK（定时触发 + 级联联动 + 指标增长 + 写入落库）" -ForegroundColor Green
}
finally {
  if (-not $p.HasExited) { $p.Kill($true) }
  $err = $p.StandardError.ReadToEnd()
  if ($err) { Write-Host "--- stderr（节选）---"; Write-Host ($err -split "`n" | Select-Object -Last 6) }
  $p.Dispose()
}
