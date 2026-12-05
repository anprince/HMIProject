# 运行端语种切换真机冒烟（需 Runtime 在运行且启用自动化服务）：
#   1) runtime_status：可用语种 ≥ 2，记录当前语种
#   2) 逐个语种 set_language → list_widgets：带 textKey 的控件文案必须随语种变化（证明增量刷新生效）
#   3) 文案不得为空、不得等于自己的 Key（无键名泄漏）
#   4) 同语种再切 changed=false；未知语种 ok=false 且错误里带可用清单
#   5) 结束时恢复进入时的语种
#
# 前置：工程至少有两种语言，且当前画面至少有一个带「文本Key」的文本控件（TextLabel/Button/ScrollLabel/ToggleSwitch）。
# 用法：pwsh -File Hmi.Mcp/scripts/smoke-runtime-language.ps1
#   前置冒烟（可选）：pwsh -File Hmi.Mcp/scripts/smoke-bridge.ps1 -Role runtime
# 可选参数：-McpExe <Hmi.Mcp.exe 路径>（默认取 Release 构建，便于先用 Debug 验证）
param(
  [string]$McpExe = ""
)

$ErrorActionPreference = "Stop"

if (-not $McpExe) {
  $McpExe = Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"
}
if (-not (Test-Path $McpExe)) {
  throw "未找到 $McpExe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release（或用 -McpExe 指定路径）"
}

$tokenFile = Join-Path $env:LOCALAPPDATA "HmiStudio/automation.token.runtime.json"
if (-not (Test-Path $tokenFile)) {
  throw "没有存活的运行端自动化目标（连接信息 $tokenFile 不存在）——请先启动 Runtime 并启用自动化服务"
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $McpExe
$psi.Arguments = "--http-bridge --role runtime"
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
# StandardInputEncoding 是 .NET Core 3.0+ 才有的属性（PowerShell 5.1 没有），按存在性设置
if ($psi.PSObject.Properties['StandardInputEncoding']) {
  $psi.StandardInputEncoding = New-Object System.Text.UTF8Encoding($false)
}
$psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)

$p = [System.Diagnostics.Process]::Start($psi)
$originalLanguage = $null
$requestId = 10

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

function Call-Tool($name, $toolArgs) {
  $script:requestId++
  $r = Send-Rpc @{ jsonrpc = "2.0"; id = $script:requestId; method = "tools/call"
                   params = @{ name = $name; arguments = $toolArgs } }
  if ($r.result.isError) { throw "工具 $name 返回错误: $($r.result.content[0].text)" }
  return ($r.result.content[0].text | ConvertFrom-Json)
}

try {
  Start-Sleep -Milliseconds 800

  Send-Rpc @{ jsonrpc = "2.0"; id = 1; method = "initialize"
              params = @{ protocolVersion = "2025-06-18"; capabilities = @{}
                          clientInfo = @{ name = "smoke-language"; version = "1" } } } | Out-Null
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.Flush()

  # ─── 1. 语种清单 ───
  $status = Call-Tool "runtime_status" @{}
  $languages = @($status.availableLanguages)
  if ($languages.Count -lt 2) {
    throw "工程只有 $($languages.Count) 个语种，无法验证切换（至少需要 2 个；请用含多语言词条的工程）"
  }

  $originalLanguage = $status.language
  Write-Host "可用语种: $($languages -join ', ')（当前 $originalLanguage）"

  # ─── 2. 逐语种切换并采样文案 ───
  $snapshots = @{}
  foreach ($lang in $languages) {
    $switch = Call-Tool "set_language" @{ lang = $lang }
    if (-not $switch.ok) { throw "set_language($lang) 失败: $($switch.error)" }
    if ($switch.language -ne $lang) { throw "set_language($lang) 返回 language=$($switch.language)" }

    $widgets = (Call-Tool "list_widgets" @{}).widgets
    $snapshots[$lang] = @($widgets)
  }

  $keyed = @($snapshots[$languages[0]] | Where-Object { $_.textKey })
  if ($keyed.Count -eq 0) {
    throw "当前画面没有带 textKey 的文本控件——请换含「文本Key」控件与译文的画面后重试"
  }

  # ─── 3. 文案断言 ───
  $varied = 0
  foreach ($widget in $keyed) {
    $texts = @()
    foreach ($lang in $languages) {
      $match = $snapshots[$lang] | Where-Object { $_.id -eq $widget.id } | Select-Object -First 1
      $text = $match.text
      if ([string]::IsNullOrWhiteSpace($text)) {
        throw "控件 [$($widget.name)] 在 $lang 下文案为空（Key=$($widget.textKey)）"
      }
      if ($text -eq $match.textKey) {
        throw "控件 [$($widget.name)] 在 $lang 下显示键名本身，说明词条缺失（Key=$($widget.textKey)）"
      }
      $texts += $text
    }

    $distinct = @($texts | Select-Object -Unique)
    if ($distinct.Count -gt 1) { $varied++ }

    $pairs = for ($i = 0; $i -lt $languages.Count; $i++) { "$($languages[$i])=$($texts[$i])" }
    Write-Host "  [$($widget.name)] $($pairs -join ' / ')"
  }

  if ($varied -eq 0) {
    throw "所有带 textKey 的控件在各语种下文案相同——译文相同或切换未刷新，无法证明语种生效"
  }

  # ─── 4. 重复切换与未知语种 ───
  $current = $languages[-1]
  $same = Call-Tool "set_language" @{ lang = $current }
  if (-not $same.ok -or $same.changed) { throw "重复切到当前语种（$current）应返回 changed=false" }

  $unknown = Call-Tool "set_language" @{ lang = "__nope__" }
  if ($unknown.ok) { throw "未知语种应返回 ok=false" }
  if ($unknown.error -notmatch "可用") { throw "未知语种的错误文本未带可用清单: $($unknown.error)" }
  Write-Host "未知语种被拒: $($unknown.error)"

  Write-Host "SMOKE RUNTIME LANGUAGE OK（$varied 个控件文案随语种变化，无键名泄漏，错误契约正常）" -ForegroundColor Green
}
finally {
  # 恢复进入时的语种（尽力而为，失败只告警）
  if ($originalLanguage) {
    try { Call-Tool "set_language" @{ lang = $originalLanguage } | Out-Null } catch { Write-Warning "恢复语种失败: $_" }
  }

  if (-not $p.HasExited) {
    # Windows PowerShell 5.1 的 Process 只有无参 Kill()；pwsh 7 支持 Kill(true)
    try { $p.Kill($true) } catch { try { $p.Kill() } catch { } }
  }
  $err = $p.StandardError.ReadToEnd()
  if ($err) { Write-Host "--- stderr (tail) ---"; Write-Host ($err -split "`n" | Select-Object -Last 6) }
  $p.Dispose()
}
