<#
.SYNOPSIS
    一键编译 LoL PBE Toolkit 的两个工具。

.DESCRIPTION
    使用 .NET Framework 自带的 csc.exe 编译，无需安装 Visual Studio 或 .NET SDK。
    产物输出到 dist\ 目录。图标文件 icon.ico 若不存在会自动跳过（使用默认图标）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\build.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'

# param 默认值阶段 $PSScriptRoot 还不可用，这里补默认输出目录
if ([string]::IsNullOrEmpty($OutDir)) {
    $OutDir = Join-Path $PSScriptRoot 'dist'
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "找不到 csc.exe：$csc （需要 .NET Framework 4.x）"
}

if (-not (Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

$refs = @(
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll'
)

$common = @(
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/nologo'
)

function Build-Tool {
    param(
        [string]$DisplayName,
        [string]$SrcDir,
        [string]$OutName,
        [string[]]$Sources
    )

    Write-Host "==> 编译 $DisplayName" -ForegroundColor Cyan

    $cscArgs = @()
    $cscArgs += $common

    $icon = Join-Path $SrcDir 'icon.ico'
    if (Test-Path -LiteralPath $icon) {
        $cscArgs += "/win32icon:$icon"
    } else {
        Write-Host "    未找到 icon.ico，使用默认图标" -ForegroundColor DarkYellow
    }

    $manifest = Join-Path $SrcDir 'app.manifest'
    if (Test-Path -LiteralPath $manifest) {
        $cscArgs += "/win32manifest:$manifest"
    }

    $target = Join-Path $OutDir $OutName
    $cscArgs += "/out:$target"
    $cscArgs += $refs

    foreach ($s in $Sources) {
        $path = Join-Path $SrcDir $s
        if (-not (Test-Path -LiteralPath $path)) { throw "源文件缺失：$path" }
        $cscArgs += $path
    }

    & $csc $cscArgs
    if ($LASTEXITCODE -ne 0) {
        throw "编译 $DisplayName 失败，csc 退出码 $LASTEXITCODE"
    }

    $kb = [math]::Round((Get-Item -LiteralPath $target).Length / 1KB, 1)
    Write-Host "    完成：$target（$kb KB）" -ForegroundColor Green
}

Build-Tool -DisplayName 'PBE 语言切换器' `
    -SrcDir (Join-Path $PSScriptRoot 'src\LocaleSwitcher') `
    -OutName 'PBE语言切换器.exe' `
    -Sources @('PbeLocaleTool.cs', 'PathDetector.cs')

Build-Tool -DisplayName 'PBE 卡更新修复' `
    -SrcDir (Join-Path $PSScriptRoot 'src\UpdateFixer') `
    -OutName 'PBE卡更新修复.exe' `
    -Sources @('PbeFixer.cs')

Write-Host ""
Write-Host "全部完成，产物位于：$OutDir" -ForegroundColor Cyan
