# 为 MCP 客户端准备一条「不含空格」的命令路径。
#
# 背景：客户端的 MCP 启动器在 args 为空时会退化成「命令行字符串」模式——先按空格切分命令，
# 再把反斜杠当转义吃掉。于是任何 Windows 路径都会失败，表现为：
#   MCP error -32000: Connection closed
#   C:UsersSHAppDataLocalHmiMcpHmi.McpbinRelease... 不是内部或外部命令，也不是可运行的程序或批处理文件。
# 三条对策：args 非空（离线条目带 --offline）、command 用正斜杠、路径不含空格。
# 本脚本负责第三条：建目录联接，让路径不含空格。
#
# 本脚本创建一个目录联接（junction，**不需要管理员权限**）指向仓库，验证经该路径能正常启动，
# 最后打印可直接粘贴进客户端配置的 JSON 片段。
#
# 用法（务必用 pwsh，脚本含中文注释；PS 5.1 会按 ANSI 解码 UTF-8 无 BOM 脚本而报语法错误）：
#   pwsh -NoProfile -File Hmi.Mcp/scripts/setup-mcp-path.ps1
param(
    [string]$Link = (Join-Path $env:LOCALAPPDATA "HmiMcp"),
    [string]$Repo = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
)

$ErrorActionPreference = "Stop"

$relativeExe = "Hmi.Mcp\bin\Release\net8.0-windows10.0.19041\Hmi.Mcp.exe"

Write-Host "仓库: $Repo"
$hasSpace = $Repo -match ' '

if (-not (Test-Path $Link)) {
    cmd /c mklink /J "$Link" "$Repo" | Out-Null
    Write-Host "已创建目录联接: $Link" -ForegroundColor Green
}
else {
    Write-Host "目录联接已存在: $Link"
}

$exe = Join-Path $Link $relativeExe
if (-not (Test-Path $exe)) {
    Write-Error "未找到 $exe —— 请先执行 dotnet build Hmi.Mcp/Hmi.Mcp.csproj -c Release"
    exit 1
}

if ($exe -match ' ') {
    Write-Error "联接路径仍含空格，客户端仍会截断；请用 -Link 指定一个不含空格的路径"
    exit 1
}

# 经联接路径实际启动一次，确认进程能被拉起来（而不只是路径存在）
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true

$process = [System.Diagnostics.Process]::Start($psi)
try {
    $pending = $process.StandardOutput.ReadLineAsync()
    Start-Sleep -Milliseconds 500

    $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"setup-probe","version":"1"}}}')
    $process.StandardInput.Flush()

    if (-not $pending.Wait(15000)) {
        Write-Error "经联接路径启动后握手超时"
        exit 1
    }

    $response = $pending.Result
    if ($response -notmatch 'serverInfo') {
        Write-Error "握手响应异常: $response"
        exit 1
    }

    Write-Host "经联接路径握手成功" -ForegroundColor Green
}
finally {
    if (-not $process.HasExited) { $process.Kill($true) }
    $process.Dispose()
}

if ($hasSpace) {
    Write-Host "`n你的仓库路径含空格（'$Repo'），客户端会把命令截断，因此上面的联接路径是必需的。" -ForegroundColor Yellow
}
else {
    Write-Host "`n仓库路径不含空格，联接只是保险；直接用仓库路径也可以。"
}

$prettyLink = $Link.Replace('\', '\\')
$prettyExe = "$prettyLink\\$($relativeExe.Replace('\', '\\'))"

Write-Host "`n--- 粘贴到客户端配置 ---"
Write-Host @"
"hmi-project":  { "type": "stdio", "command": "$prettyExe", "args": ["--offline"] }
"hmi-studio":   { "type": "stdio", "command": "$prettyExe", "args": ["--http-bridge", "--role", "studio"] }
"hmi-runtime":  { "type": "stdio", "command": "$prettyExe", "args": ["--http-bridge", "--role", "runtime"] }
"@
Write-Host "（Studio 与运行端各一条：两条通道互不覆盖，可同时连着两个进程；旧的 hmi-automation 条目可删）"
