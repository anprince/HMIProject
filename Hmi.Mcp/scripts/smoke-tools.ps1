# 离线工程 MCP 工具的端到端冒烟：
#   1) 工具发现（10 个）
#   2) project_info / get_screen 能读工程
#   3) check_project 能报出越界警告
#   4) render_screen 真的产出 PNG
#   5) 脱敏：工程里的 ApiKey 不出现在任何工具返回中
#
# 用法：pwsh -File Hmi.Mcp/scripts/smoke-tools.ps1
$ErrorActionPreference = "Stop"

$exe = Join-Path $PSScriptRoot "..\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"
if (-not (Test-Path $exe)) {
  throw "未找到 $exe，请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
}

# ─── 1. 造最小工程（含越界控件 + 一个用于验证脱敏的假 ApiKey）───
# ⚠ 工程 JSON 里的枚举以**数字**存储（ProjectService.JsonOptions 没有 JsonStringEnumConverter），
#   写 "dataType":"Bool" / "plcType":"ModbusTcp" 这样的字符串会导致反序列化抛 JsonException。
#   这里省略这些字段，用模型默认值（Tag.DataType=Int16、DeviceConfig.PlcType=ModbusTcp）。
$projDir = Join-Path $env:TEMP "hmi-mcp-probe"
New-Item -ItemType Directory -Force -Path $projDir | Out-Null

$projectJson = @'
{
  "schemaVersion": 1,
  "name": "McpProbe",
  "baseResolution": { "width": 800, "height": 600 },
  "startScreenId": "s1",
  "screens": [
    {
      "id": "s1", "name": "主画面", "screenNumber": 1, "width": 800, "height": 600,
      "widgets": [
        { "$type": "TextLabel", "id": "w1", "name": "标题", "x": 20, "y": 20, "width": 200, "height": 40, "text": "HELLO MCP" },
        { "$type": "Rectangle", "id": "w2", "name": "越界块", "x": 700, "y": 500, "width": 200, "height": 150 }
      ]
    }
  ],
  "tagGroups": [ { "id": "g1", "name": "IO", "tags": [ { "name": "Start", "deviceId": "dev1", "address": "M0" } ] } ],
  "devices": [ { "id": "dev1", "name": "PLC1", "host": "127.0.0.1", "port": 502 } ],
  "runtime": { "agentSettings": { "endpoint": "http://example.invalid/v1", "apiKey": "sk-should-not-leak" } }
}
'@
Set-Content -Path (Join-Path $projDir "project.json") -Value $projectJson -Encoding UTF8

# ─── 2. 启动进程 ───
function Read-Line-WithTimeout($reader, $timeoutMs) {
  $task = $reader.ReadLineAsync()
  if ($task.Wait($timeoutMs)) { return $task.Result }
  return $null
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.StandardInputEncoding = New-Object System.Text.UTF8Encoding($false)
$psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)

$p = [System.Diagnostics.Process]::Start($psi)
$script:nextId = 1
$allOutput = ""

function Send-Rpc($obj) {
  $p.StandardInput.WriteLine(($obj | ConvertTo-Json -Depth 12 -Compress))
  $p.StandardInput.Flush()
  $line = Read-Line-WithTimeout $p.StandardOutput 30000
  if (-not $line) { throw "无响应（超时）: $($obj.method)" }
  $script:allOutput += $line
  return ($line | ConvertFrom-Json)
}

# 注意：参数名不能叫 $args —— 那是 PowerShell 的自动变量（未绑定参数集合），
# 会覆盖实际传入的哈希表，导致 arguments 变成非对象，SDK 报
# "The JSON value could not be converted to IDictionary<string, JsonElement>"。
function Call-Tool($name, $toolArgs) {
  $script:nextId++
  $resp = Send-Rpc @{ jsonrpc = "2.0"; id = $script:nextId; method = "tools/call"
                      params = @{ name = $name; arguments = $toolArgs } }
  if ($resp.result.isError) { throw "工具 $name 返回错误: $($resp.result.content[0].text)" }
  return $resp.result.content[0].text
}

try {
  Start-Sleep -Milliseconds 500
  Send-Rpc @{ jsonrpc = "2.0"; id = 1; method = "initialize"
              params = @{ protocolVersion = "2025-06-18"; capabilities = @{}
                          clientInfo = @{ name = "smoke"; version = "1" } } } | Out-Null
  $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
  $p.StandardInput.Flush()

  # ─── 3. 工具发现 ───
  $script:nextId++
  $tools = Send-Rpc @{ jsonrpc = "2.0"; id = $script:nextId; method = "tools/list" }
  $names = $tools.result.tools | ForEach-Object { $_.name }
  Write-Host "工具列表: $($names -join ', ')"
  foreach ($expected in @("project_info", "list_screens", "get_screen", "list_tags",
                          "list_devices", "list_alarms", "check_project", "script_check",
                          "analyze_layout", "render_screen")) {
    if ($names -notcontains $expected) { throw "缺少工具: $expected" }
  }

  # ─── 4. 结构查询 ───
  $info = Call-Tool "project_info" @{ path = $projDir }
  Write-Host "`n--- project_info ---`n$info"
  if ($info -notmatch '"name": "McpProbe"') { throw "project_info 未返回工程名" }

  $screenDetail = Call-Tool "get_screen" @{ path = $projDir; screen = "主画面" }
  if ($screenDetail -notmatch 'HELLO MCP') { throw "get_screen 未返回控件属性" }

  # ─── 5. 静态检查 / 布局分析 ───
  $check = Call-Tool "check_project" @{ path = $projDir }
  Write-Host "`n--- check_project ---`n$check"
  # ProjectChecker 的越界消息文案是「控件超出画面边界：位置(...) 尺寸(...)」
  if ($check -notmatch '超出画面边界') { throw "check_project 未报出越界控件" }

  $layout = Call-Tool "analyze_layout" @{ path = $projDir; screen = "主画面" }
  if ($layout -notmatch 'out-of-bounds') { throw "analyze_layout 未报出越界" }

  # ─── 6. 渲染出图 ───
  $render = Call-Tool "render_screen" @{ path = $projDir; screen = "主画面" }
  Write-Host "`n--- render_screen ---`n$render"
  $renderObj = $render | ConvertFrom-Json
  $png = $renderObj.path
  if (-not (Test-Path $png)) { throw "未生成 PNG: $png" }
  $size = (Get-Item $png).Length
  Write-Host "PNG: $png ($size bytes)"
  if ($size -lt 1000) { throw "PNG 疑似空白（$size bytes）" }

  # ─── 7. 脱敏 ───
  if ($allOutput -match 'sk-should-not-leak') { throw "敏感字段泄漏到工具返回中！" }
  Write-Host "`n脱敏检查: 通过（ApiKey 未出现在任何返回中）"

  Write-Host "`nSMOKE TOOLS OK" -ForegroundColor Green
}
finally {
  if (-not $p.HasExited) { $p.Kill($true) }

  # stderr 只输出非 info/warn 的诊断行——正常的 SDK 日志会淹没结论，
  # 但 fail/error 级别的堆栈是排障的唯一线索，必须保留。
  $err = $p.StandardError.ReadToEnd()
  if ($err) {
    $diag = $err -split "`n" | Where-Object { $_ -notmatch '^\s*(info|warn):' -and $_.Trim() } | Select-Object -First 15
    if ($diag) { Write-Host "`n--- stderr 诊断 ---"; $diag | ForEach-Object { Write-Host $_ } }
  }
  $p.Dispose()
}
