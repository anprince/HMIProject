# Studio 全部 30 个 MCP 工具的真机冒烟（需 Studio 在运行且已开启自动化服务）：
#
#   读工具(11)：studio_status / list_widget_types / get_project_info / list_screens /
#              get_screen / list_tags / list_devices / list_alarms / check_project /
#              analyze_layout / render_screen
#   项目生命周期(4)：new_project※只验证工具存在 / open_project（重开当前工程）/
#              generate_project_from_config（生成到临时 .hproj，不切换当前工程）/ save_project※只验证不落盘
#   画面/控件写工具(10)：add_widget / update_widget / move_widget / delete_widget / select_widget /
#              open_screen / add_screen※只验证工具存在与参数契约（不真建画面——画面增删不进撤销栈，
#              建了没法用工具删掉，会污染被测工程） / update_screen / undo / redo
#              —— 实际写操作全部走「做了就撤」的往返，结束前工程内容回到初始状态。
#   用户(4)：   list_users / add_user / update_user / delete_user（增→改→查→删，删干净）
#   探针(1)：   automation_probe
#
#   同时验证写工具的三条错误契约：未知控件类型 / 画面键写错 / update_screen 非法参数，
#   以及读工具的报错契约（get_screen 传错键返回 { ok:false, error } 而不是通用异常）。
#
# 用法：pwsh -NoProfile -File Hmi.Mcp/scripts/smoke-studio-tools.ps1
# 注意：被测工程会短暂变脏（undo 不清脏标志），关闭 Studio 时按提示保存即可，内容无变化。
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
# 桥按行读 JSON：控制台缺省代码页会把中文参数变成乱码，显式 UTF-8
$psi.StandardInputEncoding = [System.Text.Encoding]::UTF8
$psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8

$p = [System.Diagnostics.Process]::Start($psi)
$script:nextId = 0

function Send-Rpc {
  param([hashtable]$payload)
  $json = $payload | ConvertTo-Json -Depth 12 -Compress
  $p.StandardInput.WriteLine($json)
  while (-not $p.StandardOutput.EndOfStream) {
    $line = $p.StandardOutput.ReadLine()
    if ($line -match '"id"\s*:\s*(\d+)' -and $line -notmatch '"method"') {
      return ($line | ConvertFrom-Json)
    }
  }
  throw "RPC 未收到响应"
}

function Invoke-Tool {
  param([string]$name, $arguments = @{})
  $script:nextId++
  $resp = Send-Rpc @{ jsonrpc = "2.0"; id = $script:nextId; method = "tools/call"
                     params = @{ name = $name; arguments = $arguments } }
  if ($resp.result.isError) { throw "$name 返回 isError: $($resp.result.content[0].text)" }
  return $resp.result.content[0].text
}

function Send-Notification {
  param([hashtable]$payload)
  $p.StandardInput.WriteLine(($payload | ConvertTo-Json -Depth 12 -Compress))
}

function Assert-True { param($cond, [string]$what)
  if (-not $cond) { throw "断言失败: $what" }
  Write-Host "  ok - $what"
}

try {
  # ─── 初始化 ───
  $script:nextId++
  $init = Send-Rpc @{ jsonrpc = "2.0"; id = $script:nextId; method = "initialize"
                      params = @{ protocolVersion = "2024-11-05"; capabilities = @{}
                                  clientInfo = @{ name = "smoke-studio-tools"; version = "1.0" } } }
  Send-Notification @{ jsonrpc = "2.0"; method = "notifications/initialized" }

  # ─── 1. 工具发现：30 个 Studio 工具一个不少 ───
  $script:nextId++
  $list = Send-Rpc @{ jsonrpc = "2.0"; id = $script:nextId; method = "tools/list"; params = @{} }
  $names = @($list.result.tools | ForEach-Object { $_.name })
  $expected = @(
    "studio_status","list_widget_types","get_project_info","list_screens","get_screen",
    "list_tags","list_devices","list_alarms","check_project","analyze_layout","render_screen",
    "new_project","open_project","generate_project_from_config",
    "add_widget","update_widget","delete_widget","move_widget","select_widget",
    "open_screen","add_screen","update_screen","undo","redo","save_project",
    "list_users","add_user","update_user","delete_user","automation_probe")
  $missing = @($expected | Where-Object { $names -notcontains $_ })
  Assert-True ($missing.Count -eq 0) "工具发现：30 个 Studio 工具齐全（缺: $($missing -join ',')）"

  # ─── 2. 读工具 ───
  $status = Invoke-Tool "studio_status" | ConvertFrom-Json
  Assert-True ($null -ne $status.projectPath) "studio_status 返回工程路径"
  Assert-True ($status.permissions -match "WriteProject") "已授予 WriteProject 权限"

  $reopened = Invoke-Tool "open_project" @{ path = $status.projectPath } | ConvertFrom-Json
  Assert-True ($reopened.ok) "open_project 重新打开当前工程"

  $info = Invoke-Tool "get_project_info" | ConvertFrom-Json
  Assert-True ($info.screenCount -gt 0) "get_project_info：工程有 $($info.screenCount) 张画面"

  $screens = Invoke-Tool "list_screens" | ConvertFrom-Json
  $first = $screens[0]
  Assert-True ($null -ne $first.id) "list_screens 返回画面清单"

  $detail = Invoke-Tool "get_screen" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True ($detail.id -eq $first.id) "get_screen 按编号解析画面"

  Invoke-Tool "list_tags" | Out-Null;            Write-Host "  ok - list_tags"
  Invoke-Tool "list_devices" | Out-Null;         Write-Host "  ok - list_devices"
  Invoke-Tool "list_alarms" | Out-Null;          Write-Host "  ok - list_alarms"
  Invoke-Tool "list_users" | Out-Null;           Write-Host "  ok - list_users"
  $types = Invoke-Tool "list_widget_types" @{ type = "TextLabel" } | ConvertFrom-Json
  Assert-True ($types[0].ClassName -eq "TextLabelWidget") "list_widget_types 按类型过滤"
  Invoke-Tool "check_project" | Out-Null;        Write-Host "  ok - check_project"
  $probe = Invoke-Tool "automation_probe" @{ message = "smoke" }
  Assert-True ($probe -match "^echo: smoke") "automation_probe 回显连通"

  # 批量生成：用仓库现有配置生成一个临时 .hproj，不切换当前工程，结束后清理
  $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
  $genConfig = Join-Path $repoRoot "tools\Hmi.ProjectImporter\Config\vietnam-screw.json"
  if (Test-Path $genConfig) {
    $tmpGen = Join-Path $env:TEMP ("hmi-smoke-" + [guid]::NewGuid().ToString("N") + ".hproj")
    try {
      $gen = Invoke-Tool "generate_project_from_config" @{
        configPath = $genConfig
        outputPath = $tmpGen
        openAfterGenerate = $false
        overwrite = $true
      } | ConvertFrom-Json
      Assert-True ($gen.ok -and (Test-Path $tmpGen)) "generate_project_from_config 生成 .hproj（$($gen.screenCount) 屏 / $($gen.tagCount) 变量）"
    } finally {
      if (Test-Path $tmpGen) { Remove-Item $tmpGen -Force }
    }
  } else {
    Write-Host "  skip - 未找到生成配置 $genConfig"
  }

  # 读工具报错契约：画面键写错 → { ok:false, error 带可用画面 }（曾经是抛异常被宿主替换成通用文案）
  $bad = Invoke-Tool "get_screen" @{ screen = "__不存在的画面__" } | ConvertFrom-Json
  Assert-True ($bad.ok -eq $false -and $bad.error -match "可用画面") "get_screen 错键返回可自纠的错误"
  $badLayout = Invoke-Tool "analyze_layout" @{ screen = "__不存在__" } | ConvertFrom-Json
  Assert-True ($badLayout.ok -eq $false) "analyze_layout 错键同契约"

  $analysis = Invoke-Tool "analyze_layout" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True ($null -ne $analysis) "analyze_layout 返回布局清单（可能为空数组）"

  $png = Invoke-Tool "render_screen" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True (Test-Path $png.path) "render_screen 真的产出 PNG: $($png.path)"

  # ─── 3. 写工具往返（可撤销，结束前撤干净）───
  # 先切到第一张画面：add_widget 作用于「当前编辑画面」，与断言目标必须一致
  $openFirst = Invoke-Tool "open_screen" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True ($openFirst.ok) "open_screen 切到被测画面 '$($first.name)'"

  $add = Invoke-Tool "add_widget" @{ type = "TextLabel"; x = 20; y = 20;
                                     properties = @{ Text = "冒烟测试"; FontColor = "#FFFF9800" } } | ConvertFrom-Json
  $failedProps = @($add.applied | Where-Object { -not $_.ok })
  Assert-True ($failedProps.Count -eq 0) "add_widget 属性全部生效"
  $wid = $add.widgetId

  $upd = Invoke-Tool "update_widget" @{ widgetId = $wid; properties = @{ Text = "冒烟测试-改" } } | ConvertFrom-Json
  Assert-True ($upd[0].ok) "update_widget 生效"

  $mov = Invoke-Tool "move_widget" @{ widgetId = $wid; x = 40; y = 40 } | ConvertFrom-Json
  Assert-True ($mov.moved) "move_widget 生效"

  $sel = Invoke-Tool "select_widget" @{ widgetId = $wid } | ConvertFrom-Json
  Assert-True ($sel.ok) "select_widget 选中"

  Invoke-Tool "undo" | Out-Null                     # 撤销 move
  Invoke-Tool "undo" | Out-Null                     # 撤销 update
  Invoke-Tool "undo" | Out-Null                     # 撤销 add（含属性合并为一步）
  $gone = Invoke-Tool "get_screen" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True (-not ($gone.widgets | Where-Object { $_.id -eq $wid })) "undo 三步撤净（一次调用=一步撤销）"
  Invoke-Tool "redo" | Out-Null                     # 重做恢复 add
  $back = Invoke-Tool "get_screen" @{ screen = "$($first.screenNumber)" } | ConvertFrom-Json
  Assert-True ($back.widgets | Where-Object { $_.id -eq $wid }) "redo 恢复控件"
  $del = Invoke-Tool "delete_widget" @{ widgetId = $wid } | ConvertFrom-Json
  Assert-True ($del.deleted) "delete_widget 删除"
  Invoke-Tool "undo" | Out-Null                     # 撤销删除，恢复到「存在」
  Invoke-Tool "delete_widget" @{ widgetId = $wid } | Out-Null  # 再删掉，工程回到初始
  Write-Host "  ok - add/update/move/select/undo/redo/delete 往返"

  # 负路径契约
  $badType = Invoke-Tool "add_widget" @{ type = "NoSuchWidget"; x = 0; y = 0 } | ConvertFrom-Json
  Assert-True ($badType.ok -eq $false -and $badType.error -match "list_widget_types") "未知控件类型报可自纠错误"
  $wip = Invoke-Tool "add_widget" @{ type = "VideoPlayer"; x = 0; y = 0 } | ConvertFrom-Json
  Assert-True ($wip.ok -eq $false -and $wip.error -match "开发中") "占位控件（多媒体）被拒绝添加"
  $badUpd = Invoke-Tool "update_widget" @{ widgetId = "__无__"; properties = @{ Text = "x" } } | ConvertFrom-Json
  Assert-True ($badUpd[0].ok -eq $false) "不存在的控件逐项报错"
  $badMove = Invoke-Tool "move_widget" @{ widgetId = "__无__"; x = 0; y = 0 } | ConvertFrom-Json
  Assert-True ($badMove.moved -eq $false) "移动不存在的控件返回 moved:false"
  $badScreen = Invoke-Tool "update_screen" @{ screen = "$($first.screenNumber)"; width = 0 } | ConvertFrom-Json
  Assert-True ($badScreen.ok -eq $false) "update_screen 非法参数整单拒绝"

  # update_screen 改名往返（撤销可回退，不动底层引用）
  $oldName = $first.name
  $renamed = Invoke-Tool "update_screen" @{ screen = "$($first.screenNumber)"; name = "$oldName-冒烟" } | ConvertFrom-Json
  Assert-True ($renamed.ok -and $renamed.name -eq "$oldName-冒烟") "update_screen 改名生效"
  Invoke-Tool "undo" | Out-Null
  $restored = Invoke-Tool "list_screens" | ConvertFrom-Json
  Assert-True (($restored | Where-Object { $_.id -eq $first.id }).name -eq $oldName) "改名已撤销还原"

  # save_project：此时工程内容已全部还原，落盘无副作用；断言真实保存成功
  $save = Invoke-Tool "save_project" | ConvertFrom-Json
  Assert-True ($save.saved -eq $true -and $save.path) "save_project 真实保存（$($save.path)）"

  # open_screen 错键契约（正常路径的切换已在第 3 节开头做过）
  $badOpen = Invoke-Tool "open_screen" @{ screen = "__不存在__" } | ConvertFrom-Json
  Assert-True ($badOpen.ok -eq $false -and $badOpen.error -match "可用画面") "open_screen 错键报可用画面清单"

  # ─── 4. 用户管理往返 ───
  $pwdSmoke = "Smoke#2024"
  $added = Invoke-Tool "add_user" @{ username = "smoke_tmp"; password = $pwdSmoke;
                                     securityLevel = 2; permissions = "ViewScreen, WriteTag" } | ConvertFrom-Json
  Assert-True ($added.ok) "add_user 增"
  $dup = Invoke-Tool "add_user" @{ username = "smoke_tmp"; password = $pwdSmoke } | ConvertFrom-Json
  Assert-True ($dup.ok -eq $false -and $dup.error -match "已存在") "重复用户名被拒"
  $updated = Invoke-Tool "update_user" @{ username = "smoke_tmp"; securityLevel = 3; displayName = "冒烟临时" } | ConvertFrom-Json
  Assert-True ($updated.ok) "update_user 改"
  $users = Invoke-Tool "list_users" | ConvertFrom-Json
  $found = $users.users | Where-Object { $_.username -eq "smoke_tmp" }
  Assert-True ($null -ne $found -and $found.securityLevel -eq 3) "list_users 见到修改后的用户"
  $deleted = Invoke-Tool "delete_user" @{ username = "smoke_tmp" } | ConvertFrom-Json
  Assert-True ($deleted.ok) "delete_user 删"
  $after = Invoke-Tool "list_users" | ConvertFrom-Json
  Assert-True (-not ($after.users | Where-Object { $_.username -eq "smoke_tmp" })) "用户删干净"

  Write-Host ""
  Write-Host "smoke-studio-tools: 全部通过（30 个工具 + 错误契约）"
} finally {
  try { $p.Kill(); $p.WaitForExit(3000) } catch { }
}
