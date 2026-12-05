<#
.SYNOPSIS
    生成 HMI 发布资产：自包含安装包（Inno Setup）+ 框架依赖便携包（ZIP）。

.DESCRIPTION
    1) 自包含发布（默认框架依赖为 false）：Hmi.Studio 与 Hmi.Runtime 各打一份，目标机无需安装 .NET；
       产物校验后调用 Inno Setup 编译成 artifacts\installer\HMI-Setup-<版本>.exe。
    2) 框架依赖发布（--self-contained false）：同样两个应用，但不打 .NET 运行时；
       打包成 artifacts\installer\HMI-Portable-<版本>.zip（解压即用，目标机需自备 .NET 8）。
       实测体积：自包含 Studio 249 MB / Runtime 247 MB（其中 177 MB 是共享框架），
       框架依赖约 72 MB / 70 MB，ZIP 约 50~60 MB。

    依赖：dotnet SDK 8+、Inno Setup 6（默认 C:\Program Files (x86)\Inno Setup 6\ISCC.exe）。
    本机无 7z，ZIP 用 System.IO.Compression.ZipFile 逐条建条目（不复制 500 MB 文件、不建 junction）。

    注意：不要额外传 -p:RuntimeFrameworkVersion。该属性会连带改写 Windows SDK 包版本，
    与 net8.0-windows10.0.19041 的 Microsoft.Windows.SDK.NET.Ref 撞版本，还原直接报
    NU1505「重复 PackageDownload」。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1

.EXAMPLE
    # 预览版：文件名加 -pre1 后缀，程序集版本仍是 0.1.0
    .\installer\build-installer.ps1 -PreLabel pre1

.EXAMPLE
    # 只编译安装包，沿用上次发布产物
    .\installer\build-installer.ps1 -SkipPublish -SkipPortable
#>
[CmdletBinding()]
param(
    # 留空 = 读仓库根 Directory.Build.props 的 VersionPrefix
    [string]$Version = "",

    # 只影响输出文件名（HMI-Setup-<ver>-<label>.exe），不影响程序集版本
    [string]$PreLabel = "",

    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",

    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [string]$IsccPath = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",

    # 跳过全部发布，直接用 artifacts\publish 与 artifacts\publish-fx 下现有产物
    [switch]$SkipPublish,

    # 跳过框架依赖便携包
    [switch]$SkipPortable,

    # 保留 .pdb（默认排除；现场排障需要行号时使用）
    [switch]$KeepSymbols
)

$ErrorActionPreference = "Stop"
$startedAt = Get-Date

$repoRoot     = Split-Path -Parent $PSScriptRoot          # installer\ -> 仓库根
$publishRoot  = Join-Path $repoRoot "artifacts\publish"       # 自包含（安装包用）
$publishFxRoot= Join-Path $repoRoot "artifacts\publish-fx"    # 框架依赖（便携包用）
$studioOut    = Join-Path $publishRoot "studio"
$runtimeOut   = Join-Path $publishRoot "runtime"
$studioFxOut  = Join-Path $publishFxRoot "studio"
$runtimeFxOut = Join-Path $publishFxRoot "runtime"
$installerOut = Join-Path $repoRoot "artifacts\installer"
$issFile      = Join-Path $PSScriptRoot "HmiSetup.iss"

# 版本号：命令行优先，其次仓库统一属性
if ([string]::IsNullOrWhiteSpace($Version)) {
    $propsPath = Join-Path $repoRoot "Directory.Build.props"
    if (Test-Path -LiteralPath $propsPath) {
        $m = [regex]::Match((Get-Content -Raw -LiteralPath $propsPath), '<VersionPrefix>\s*([^<\s]+)\s*</VersionPrefix>')
        if ($m.Success) { $Version = $m.Groups[1].Value }
    }
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "0.1.0" }
}
$Version = $Version.Trim()

if ($Version -notmatch '^\d+(\.\d+){1,3}$') {
    throw "版本号必须是 1~4 段数字，例如 0.1.0（当前传入：$Version）"
}

$fileTag   = if ([string]::IsNullOrWhiteSpace($PreLabel)) { $Version } else { "$Version-$PreLabel" }
$setupExe  = Join-Path $installerOut "HMI-Setup-$fileTag.exe"
$portableZip = Join-Path $installerOut "HMI-Portable-$fileTag.zip"

function Invoke-Publish {
    param(
        [string]$ProjectPath,
        [string]$OutDir,
        [string]$Label,
        [bool]$SelfContained = $true
    )

    if (Test-Path -LiteralPath $OutDir) {
        Remove-Item -LiteralPath $OutDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

    $publishArgs = @(
        "publish", $ProjectPath,
        "-c", $Configuration,
        "-r", $Runtime,
        "--self-contained", $(if ($SelfContained) { "true" } else { "false" }),
        "-p:Version=$Version",
        "-o", $OutDir,
        "-nologo",
        "-m:1"
    )

    Write-Host "[publish] $Label$(if ($SelfContained) { '（自包含）' } else { '（框架依赖）' })" -ForegroundColor Cyan
    Write-Host "          dotnet $($publishArgs -join ' ')" -ForegroundColor DarkGray
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "$Label 发布失败（dotnet publish 退出码 $LASTEXITCODE）"
    }
}

function Assert-Exists {
    param([string]$Path, [string]$What)
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "发布产物缺少$What：$Path"
    }
}

function Assert-Missing {
    param([string]$Path, [string]$Why)
    if (Test-Path -LiteralPath $Path) {
        throw "发布产物不应包含 $Path（$Why）"
    }
}

function Get-DirectorySizeMB {
    param([string]$Dir)
    $sum = (Get-ChildItem -LiteralPath $Dir -Recurse -File | Measure-Object -Property Length -Sum).Sum
    if ($null -eq $sum) { return 0 }
    return [math]::Round($sum / 1MB, 1)
}

function Test-PublishOutput {
    param([string]$StudioDir, [string]$RuntimeDir, [string]$Rid)

    # RID 自包含发布会把原生资产平铺到发布根目录（不再有 runtimes\<rid>\native\）
    # 所以 SQLite 原生库要在根目录检查。
    $sqliteRel = "e_sqlite3.dll"

    # ---- Studio ----
    Assert-Exists (Join-Path $StudioDir "Hmi.Studio.exe")                    "Studio 主程序"
    Assert-Exists (Join-Path $StudioDir "Hmi.Studio.deps.json")              "Studio deps.json"
    Assert-Exists (Join-Path $StudioDir "nlog.config")                       "Studio 的 NLog 配置"
    Assert-Exists (Join-Path $StudioDir "coreclr.dll")                       "Studio 自包含运行时 coreclr.dll"
    Assert-Exists (Join-Path $StudioDir "hostfxr.dll")                       "Studio 自包含运行时 hostfxr.dll"
    Assert-Exists (Join-Path $StudioDir $sqliteRel)                          "Studio 的 SQLite 原生库"
    Assert-Missing (Join-Path $StudioDir "Hmi.Runtime.exe")                  "Studio 目录不应混入 Runtime 主程序"
    Assert-Missing (Join-Path $StudioDir "Data")                             "运行期数据应在安装目录内生成，不能进安装包"

    # ---- Runtime ----
    Assert-Exists (Join-Path $RuntimeDir "Hmi.Runtime.exe")                  "Runtime 主程序"
    Assert-Exists (Join-Path $RuntimeDir "Hmi.Runtime.deps.json")            "Runtime deps.json"
    Assert-Exists (Join-Path $RuntimeDir "coreclr.dll")                      "Runtime 自包含运行时 coreclr.dll"
    Assert-Exists (Join-Path $RuntimeDir "hostfxr.dll")                      "Runtime 自包含运行时 hostfxr.dll"
    Assert-Exists (Join-Path $RuntimeDir $sqliteRel)                         "Runtime 的 SQLite 原生库"
    Assert-Missing (Join-Path $RuntimeDir "Hmi.Studio.exe")                  "Runtime 目录不应混入 Studio 主程序"
    Assert-Missing (Join-Path $RuntimeDir "Data")                            "运行期数据应在安装目录内生成，不能进安装包"

    # runtimes 目录若仍存在，只允许本 RID（防止把 29 个平台的运行库一起打进安装包）
    foreach ($dir in @($StudioDir, $RuntimeDir)) {
        $ridRoot = Join-Path $dir "runtimes"
        if (-not (Test-Path -LiteralPath $ridRoot)) { continue }
        $extraRids = @(Get-ChildItem -LiteralPath $ridRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne $Rid })
        if ($extraRids.Count -gt 0) {
            throw ("{0} 发布产物包含非 {1} 的 RID 目录：{2}" -f $dir, $Rid, (($extraRids | ForEach-Object Name) -join ", "))
        }
    }
}

function Test-FrameworkDependentOutput {
    param([string]$StudioDir, [string]$RuntimeDir, [string]$Rid)

    $sqliteRel = "e_sqlite3.dll"
    # 共享框架的判据文件：出现任何一个即说明误打成了自包含
    $frameworkFiles = @("coreclr.dll", "hostfxr.dll", "System.Private.CoreLib.dll")

    foreach ($pair in @(@{ Dir = $StudioDir; Exe = "Hmi.Studio.exe"; Other = "Hmi.Runtime.exe"; Label = "Studio" },
                        @{ Dir = $RuntimeDir; Exe = "Hmi.Runtime.exe"; Other = "Hmi.Studio.exe"; Label = "Runtime" })) {
        $dir = $pair.Dir
        Assert-Exists (Join-Path $dir $pair.Exe)                               "$($pair.Label) 主程序"
        Assert-Exists (Join-Path $dir ([System.IO.Path]::GetFileNameWithoutExtension($pair.Exe) + ".runtimeconfig.json")) "$($pair.Label) runtimeconfig.json"
        Assert-Exists (Join-Path $dir $sqliteRel)                              "$($pair.Label) 的 SQLite 原生库"
        Assert-Missing (Join-Path $dir $pair.Other)                            "$($pair.Label) 目录不应混入对方主程序"
        Assert-Missing (Join-Path $dir "Data")                                 "运行期数据应在运行目录内生成，不能进发行包"
        foreach ($f in $frameworkFiles) {
            Assert-Missing (Join-Path $dir $f)                                 "框架依赖发布不应带 .NET 共享框架（$f 表示误打成自包含）"
        }
    }

    # Runtime 无静态 nlog.config（NLog 在 App.xaml.cs 里程序化配置），只要求 Studio 有
    Assert-Exists (Join-Path $StudioDir "nlog.config") "Studio 的 NLog 配置"
}

function New-PortableZip {
    param([string]$ZipPath, [string]$StudioDir, [string]$RuntimeDir, [string]$ReadmeText)

    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }

    Add-Type -AssemblyName System.IO.Compression | Out-Null
    $zip = [System.IO.Compression.ZipFile]::Open($ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($pair in @(@{ Dir = $StudioDir; Prefix = "Studio" }, @{ Dir = $RuntimeDir; Prefix = "Runtime" })) {
            $root = $pair.Dir.TrimEnd('\')
            Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object {
                $rel = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip, $_.FullName, "$($pair.Prefix)/$rel",
                    [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
            }
        }

        $readmeEntry = $zip.CreateEntry("使用说明.txt", [System.IO.Compression.CompressionLevel]::Optimal)
        $writer = New-Object System.IO.StreamWriter($readmeEntry.Open(), (New-Object System.Text.UTF8Encoding($true)))
        try { $writer.Write($ReadmeText) } finally { $writer.Dispose() }
    }
    finally {
        $zip.Dispose()
    }
}

# ---------------------------------------------------------------- 1. 发布
if ($SkipPublish) {
    Write-Host "[skip] 跳过发布，直接使用现有产物" -ForegroundColor Yellow
    Assert-Exists $studioOut  "Studio 自包含发布目录（先去掉 -SkipPublish 跑一次）"
    Assert-Exists $runtimeOut "Runtime 自包含发布目录（先去掉 -SkipPublish 跑一次）"
} else {
    Invoke-Publish -ProjectPath (Join-Path $repoRoot "Hmi.Studio\Hmi.Studio.csproj")  -OutDir $studioOut  -Label "Hmi.Studio"
    Invoke-Publish -ProjectPath (Join-Path $repoRoot "Hmi.Runtime\Hmi.Runtime.csproj") -OutDir $runtimeOut -Label "Hmi.Runtime"

    if (-not $SkipPortable) {
        Invoke-Publish -ProjectPath (Join-Path $repoRoot "Hmi.Studio\Hmi.Studio.csproj")  -OutDir $studioFxOut  -Label "Hmi.Studio"  -SelfContained $false
        Invoke-Publish -ProjectPath (Join-Path $repoRoot "Hmi.Runtime\Hmi.Runtime.csproj") -OutDir $runtimeFxOut -Label "Hmi.Runtime" -SelfContained $false
    }
}

Test-PublishOutput -StudioDir $studioOut -RuntimeDir $runtimeOut -Rid $Runtime

$studioMB = Get-DirectorySizeMB $studioOut
$runtimeMB = Get-DirectorySizeMB $runtimeOut
Write-Host ("[size] 自包含 Studio {0} MB / Runtime {1} MB / 安装后合计 {2} MB" -f $studioMB, $runtimeMB, ($studioMB + $runtimeMB)) -ForegroundColor Cyan

# ---------------------------------------------------------------- 2. 便携 ZIP（框架依赖）
if (-not $SkipPortable) {
    if ($SkipPublish -and -not (Test-Path -LiteralPath $studioFxOut)) {
        throw "找不到框架依赖发布目录：$studioFxOut（先去掉 -SkipPublish 跑一次，或加 -SkipPortable）"
    }
    Test-FrameworkDependentOutput -StudioDir $studioFxOut -RuntimeDir $runtimeFxOut -Rid $Runtime

    $fxStudioMB = Get-DirectorySizeMB $studioFxOut
    $fxRuntimeMB = Get-DirectorySizeMB $runtimeFxOut
    Write-Host ("[size] 框架依赖 Studio {0} MB / Runtime {1} MB" -f $fxStudioMB, $fxRuntimeMB) -ForegroundColor Cyan

    $readme = @"
HMI 人机界面 $Version 便携版
====================================

1) 前提（必须）
   目标机需安装 .NET 8 运行时，两个都要：
     - .NET 8 Desktop Runtime      (Microsoft.WindowsDesktop.App 8.0.x)
     - .NET 8 ASP.NET Core Runtime (Microsoft.AspNetCore.App 8.0.x)
   下载：https://dotnet.microsoft.com/download/dotnet/8.0
   必须是 8.x；装 9/10 不能替代。缺 ASP.NET Core 时会报「找不到 Microsoft.AspNetCore.App」。

2) 启动
   Studio\Hmi.Studio.exe     组态设计器
   Runtime\Hmi.Runtime.exe   触摸屏运行时（不带参数启动会弹出工程选择框）

3) 数据与日志
   写入程序目录下的 Runtime\Data 与 Runtime\Logs，不是 Program Files，无需管理员权限。

4) 安装 / 卸载
   不需要安装、不写注册表、不写开始菜单。卸载 = 删除本目录（先把 Runtime\Data 备份出来）。

5) 固定工程（可选）
   建快捷方式，目标指向：Runtime\Hmi.Runtime.exe "D:\Projects\你的工程.hproj"

6) 系统要求
   Windows 10 版本 2004 (build 19041) 及以上，x64。
"@

    New-Item -ItemType Directory -Path $installerOut -Force | Out-Null
    Write-Host "[zip]   $portableZip" -ForegroundColor Cyan
    New-PortableZip -ZipPath $portableZip -StudioDir $studioFxOut -RuntimeDir $runtimeFxOut -ReadmeText $readme
    Assert-Exists $portableZip "便携包"
    $portableMB = [math]::Round((Get-Item -LiteralPath $portableZip).Length / 1MB, 1)
    Write-Host "[size] 便携包 $portableMB MB" -ForegroundColor Cyan
}

# ---------------------------------------------------------------- 3. 编译安装包
if (-not (Test-Path -LiteralPath $IsccPath)) {
    throw "找不到 Inno Setup 编译器：$IsccPath（安装 Inno Setup 6，或用 -IsccPath 指定 ISCC.exe）"
}
if (-not (Test-Path -LiteralPath $issFile)) {
    throw "找不到 Inno Setup 脚本：$issFile"
}

New-Item -ItemType Directory -Path $installerOut -Force | Out-Null
$isccOut = Join-Path $installerOut "HMI-Setup-$Version.exe"     # ISCC 按 OutputBaseFilename 产出
if (Test-Path -LiteralPath $isccOut) { Remove-Item -LiteralPath $isccOut -Force }
if (Test-Path -LiteralPath $setupExe) { Remove-Item -LiteralPath $setupExe -Force }

$isccArgs = @("/DMyAppVersion=$Version", $issFile)
if ($KeepSymbols) { $isccArgs = @("/DKeepSymbols=1") + $isccArgs }

Write-Host "[iscc] $IsccPath" -ForegroundColor Cyan
Write-Host "       $($isccArgs -join ' ')" -ForegroundColor DarkGray
& $IsccPath @isccArgs
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup 编译失败（ISCC 退出码 $LASTEXITCODE）"
}

Assert-Exists $isccOut "安装包"
if ($isccOut -ne $setupExe) {
    Move-Item -LiteralPath $isccOut -Destination $setupExe -Force
}
$setupMB = [math]::Round((Get-Item -LiteralPath $setupExe).Length / 1MB, 1)

Write-Host ""
Write-Host "[done] 安装包：$setupExe（$setupMB MB）" -ForegroundColor Green
if (-not $SkipPortable) {
    Write-Host "[done] 便携包：$portableZip（$portableMB MB，框架依赖，需目标机自备 .NET 8）" -ForegroundColor Green
}
Write-Host ("       耗时 {0:N0} 秒" -f ((Get-Date) - $startedAt).TotalSeconds) -ForegroundColor Green
