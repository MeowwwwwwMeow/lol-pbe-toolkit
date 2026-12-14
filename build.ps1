<#
.SYNOPSIS
    Build the two LoL PBE Toolkit tools.

.DESCRIPTION
    Uses the csc.exe bundled with .NET Framework, so no Visual Studio or .NET SDK is required.
    Output goes to dist\. icon.ico is optional; a default icon is used when it is absent.

.NOTES
    This script is intentionally pure ASCII. Windows PowerShell 5.1 reads a BOM-less
    script using the system ANSI code page, which would corrupt any non-ASCII literal.
    The Chinese output file names are therefore assembled from code points.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\build.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrEmpty($OutDir)) {
    $OutDir = Join-Path $PSScriptRoot 'dist'
}

# "PBE" + <language switcher> + ".exe"  /  "PBE" + <update fixer> + ".exe"
$nameLocale = 'PBE' + [char]0x8BED + [char]0x8A00 + [char]0x5207 + [char]0x6362 + [char]0x5668 + '.exe'
$nameFixer  = 'PBE' + [char]0x5361 + [char]0x66F4 + [char]0x65B0 + [char]0x4FEE + [char]0x590D + '.exe'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found: $csc (requires .NET Framework 4.x)"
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

    Write-Host "==> Building $DisplayName" -ForegroundColor Cyan

    $cscArgs = @()
    $cscArgs += $common

    $icon = Join-Path $SrcDir 'icon.ico'
    if (Test-Path -LiteralPath $icon) {
        $cscArgs += "/win32icon:$icon"
    } else {
        Write-Host "    icon.ico not found, using the default icon" -ForegroundColor DarkYellow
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
        if (-not (Test-Path -LiteralPath $path)) { throw "Missing source file: $path" }
        $cscArgs += $path
    }

    & $csc $cscArgs
    if ($LASTEXITCODE -ne 0) {
        throw "$DisplayName build failed, csc exit code $LASTEXITCODE"
    }

    $kb = [math]::Round((Get-Item -LiteralPath $target).Length / 1KB, 1)
    Write-Host "    done: $target ($kb KB)" -ForegroundColor Green
}

Build-Tool -DisplayName 'PBE Locale Switcher' `
    -SrcDir (Join-Path $PSScriptRoot 'src\LocaleSwitcher') `
    -OutName $nameLocale `
    -Sources @('PbeLocaleTool.cs', 'PathDetector.cs')

Build-Tool -DisplayName 'PBE Update Fixer' `
    -SrcDir (Join-Path $PSScriptRoot 'src\UpdateFixer') `
    -OutName $nameFixer `
    -Sources @('PbeFixer.cs')

Write-Host ""
Write-Host "All done. Output directory: $OutDir" -ForegroundColor Cyan
