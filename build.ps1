<#
.SYNOPSIS
    Build the two LoL PBE Toolkit tools.

.DESCRIPTION
    Uses the csc.exe bundled with .NET Framework, so no Visual Studio or .NET SDK is required.

    The application icon is generated at build time by drawing a square badge with "PBE"
    painted on it, then wrapping the bitmaps into a multi-size .ico. The repository therefore
    carries no binary icon file and the icon stays reproducible from source.

    Output goes to dist\.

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
$nameTools  = 'PBE' + [char]0x5DE5 + [char]0x5177 + [char]0x7BB1 + '.exe'
$nameToolsV3 = 'PBE' + [char]0x5DE5 + [char]0x5177 + [char]0x7BB1 + 'Pro.exe'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found: $csc (requires .NET Framework 4.x)"
}

if (-not (Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

# ------------------------------------------------------------------
#  Icon generation: draw "PBE" on a square badge, emit a multi-size ICO
# ------------------------------------------------------------------
function New-PbeIcon {
    param([string]$Path)

    Add-Type -AssemblyName System.Drawing -ErrorAction Stop

    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $pngs = New-Object 'System.Collections.Generic.List[object]'

    foreach ($size in $sizes) {
        $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear([System.Drawing.Color]::Transparent)

        # Square badge with rounded corners
        $pad = [int][Math]::Round($size * 0.04)
        $side = $size - 2 * $pad
        $rad = [int][Math]::Max(2, [Math]::Round($side * 0.22))
        $d = [Math]::Min($rad * 2, $side)
        $rect = [System.Drawing.Rectangle]::new($pad, $pad, $side, $side)

        $gp = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $gp.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
        $gp.AddArc(($rect.Right - $d), $rect.Y, $d, $d, 270, 90)
        $gp.AddArc(($rect.Right - $d), ($rect.Bottom - $d), $d, $d, 0, 90)
        $gp.AddArc($rect.X, ($rect.Bottom - $d), $d, $d, 90, 90)
        $gp.CloseFigure()

        $bg = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 0x3B, 0x82, 0xF6))
        $g.FillPath($bg, $gp)
        $bg.Dispose()
        $gp.Dispose()

        # "PBE" centred on one line, scaled down until it fits the badge width
        $fmt = [System.Drawing.StringFormat]::new()
        $fmt.Alignment = [System.Drawing.StringAlignment]::Center
        $fmt.LineAlignment = [System.Drawing.StringAlignment]::Center
        $fmt.FormatFlags = [System.Drawing.StringFormatFlags]::NoWrap

        $limit = [single]($side * 0.82)
        $fontSize = [single]($side * 0.40)
        $font = [System.Drawing.Font]::new('Arial', $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)

        $measured = $g.MeasureString('PBE', $font)
        if ($measured.Width -gt $limit -and $measured.Width -gt 0) {
            $fontSize = [single][Math]::Max(4.0, $fontSize * ($limit / $measured.Width))
            $font.Dispose()
            $font = [System.Drawing.Font]::new('Arial', $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        }

        $fg = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
        $box = [System.Drawing.RectangleF]::new([single]$pad, [single]$pad, [single]$side, [single]$side)
        $g.DrawString('PBE', $font, $fg, $box, $fmt)

        $fmt.Dispose()
        $fg.Dispose()
        $font.Dispose()
        $g.Dispose()

        $ms = [System.IO.MemoryStream]::new()
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngs.Add($ms.ToArray())
        $ms.Dispose()
        $bmp.Dispose()
    }

    # Assemble an ICO container: 6-byte header + 16-byte entry per image + PNG payloads
    $fs = [System.IO.File]::Create($Path)
    try {
        $bw = [System.IO.BinaryWriter]::new($fs)
        try {
            $bw.Write([uint16]0)
            $bw.Write([uint16]1)
            $bw.Write([uint16]$sizes.Count)

            $offset = 6 + 16 * $sizes.Count
            for ($i = 0; $i -lt $sizes.Count; $i++) {
                $dim = [int]$sizes[$i]
                $b = [byte]0
                if ($dim -lt 256) { $b = [byte]$dim }
                $len = [uint32]$pngs[$i].Length

                $bw.Write($b)
                $bw.Write($b)
                $bw.Write([byte]0)
                $bw.Write([byte]0)
                $bw.Write([uint16]1)
                $bw.Write([uint16]32)
                $bw.Write($len)
                $bw.Write([uint32]$offset)
                $offset += [int]$len
            }

            foreach ($data in $pngs) {
                $bw.Write([byte[]]$data)
            }
        } finally {
            $bw.Dispose()
        }
    } finally {
        $fs.Dispose()
    }
}

$iconPath = Join-Path $OutDir 'pbe.ico'
Write-Host "==> Generating icon (square badge with PBE)" -ForegroundColor Cyan
New-PbeIcon -Path $iconPath
$iconKb = [math]::Round((Get-Item -LiteralPath $iconPath).Length / 1KB, 1)
Write-Host "    done: $iconPath ($iconKb KB)" -ForegroundColor Green

# ------------------------------------------------------------------
#  Version resource: emit a small ASCII source file from VERSION so the
#  compiled exe reports the same number under Properties -> Details
# ------------------------------------------------------------------
$verFile = Join-Path $PSScriptRoot 'VERSION'
$verText = '0.0.0'
if (Test-Path -LiteralPath $verFile) {
    $verText = (Get-Content -LiteralPath $verFile -Raw).Trim()
}
$verParts = @($verText.Split('.'))
while ($verParts.Count -lt 3) { $verParts += '0' }
$ver4 = ($verParts[0..2] -join '.') + '.0'

$verSrc = Join-Path $OutDir '_ver.cs'
$verCode = "using System.Reflection;`r`n" + "[assembly: AssemblyVersion(`"$ver4`")]`r`n" + "[assembly: AssemblyFileVersion(`"$ver4`")]`r`n" + "[assembly: AssemblyInformationalVersion(`"$verText`")]`r`n"
[System.IO.File]::WriteAllText($verSrc, $verCode, (New-Object System.Text.ASCIIEncoding))
Write-Host "    version resource: $verText ($ver4)" -ForegroundColor DarkGray

# ------------------------------------------------------------------
#  Compiler invocation
# ------------------------------------------------------------------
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
        [string[]]$Sources,
        [string[]]$ExtraSources,
        [string]$MainClass,
        [string[]]$Defines
    )

    Write-Host "==> Building $DisplayName" -ForegroundColor Cyan

    $cscArgs = @()
    $cscArgs += $common

    if (Test-Path -LiteralPath $iconPath) {
        $cscArgs += "/win32icon:$iconPath"
    }

    $manifest = Join-Path $SrcDir 'app.manifest'
    if (Test-Path -LiteralPath $manifest) {
        $cscArgs += "/win32manifest:$manifest"
    }

    $target = Join-Path $OutDir $OutName
    $cscArgs += "/out:$target"
    $cscArgs += $refs
    # Version resource: fixed captions + version number generated from VERSION
    $aiSrc = Join-Path $PSScriptRoot 'src\AssemblyInfo.cs'
    if (Test-Path -LiteralPath $aiSrc) { $cscArgs += $aiSrc }
    $verSrc2 = Join-Path $OutDir '_ver.cs'
    if (Test-Path -LiteralPath $verSrc2) { $cscArgs += $verSrc2 }

    # 所有目标共用的 UI 缩放（高 DPI / 小屏时按比例收放，100% 时完全不生效）
    $uiScaleSrc = Join-Path $PSScriptRoot 'src\UiScale.cs'
    if (Test-Path -LiteralPath $uiScaleSrc) { $cscArgs += $uiScaleSrc }

    foreach ($s in $Sources) {
        $path = Join-Path $SrcDir $s
        if (-not (Test-Path -LiteralPath $path)) { throw "Missing source file: $path" }
        $cscArgs += $path
    }

    if ($ExtraSources) {
        foreach ($extra in $ExtraSources) {
            if (-not (Test-Path -LiteralPath $extra)) { throw "Missing source file: $extra" }
            $cscArgs += $extra
        }
    }

    if ($MainClass) {
        $cscArgs += "/main:$MainClass"
    }

    if ($Defines) {
        $cscArgs += ('/define:' + ($Defines -join ';'))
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
    -Sources @('PbeLocaleTool.cs', 'PathDetector.cs') `
    -Defines @('LOCALE')

Build-Tool -DisplayName 'PBE Update Fixer' `
    -SrcDir (Join-Path $PSScriptRoot 'src\UpdateFixer') `
    -OutName $nameFixer `
    -Sources @('PbeFixer.cs') `
    -Defines @('FIXER')

# Combined build: one exe carrying both tools behind two tabs.
# The two standalone modules are compiled in unchanged, /main picks this shell.
$localeSrc = Join-Path $PSScriptRoot 'src\LocaleSwitcher'
$fixSrc = Join-Path $PSScriptRoot 'src\UpdateFixer'

Build-Tool -DisplayName 'PBE Toolkit (combined)' `
    -SrcDir (Join-Path $PSScriptRoot 'src\Combined') `
    -OutName $nameTools `
    -Sources @('PbeToolkit.cs', 'LogHub.cs') `
    -ExtraSources @(
        (Join-Path $localeSrc 'PbeLocaleTool.cs'),
        (Join-Path $localeSrc 'PathDetector.cs'),
        (Join-Path $fixSrc 'PbeFixer.cs')
    ) `
    -MainClass 'PbeToolkit.Program'

# v3: same shell plus the downloader tab, compiled from the extra Downloader.cs
Build-Tool -DisplayName 'PBE Toolkit Pro (combined + downloader)' `
    -SrcDir (Join-Path $PSScriptRoot 'src\Combined') `
    -OutName $nameToolsV3 `
    -Sources @('PbeToolkit.cs', 'Downloader.cs', 'LogHub.cs') `
    -ExtraSources @(
        (Join-Path $localeSrc 'PbeLocaleTool.cs'),
        (Join-Path $localeSrc 'PathDetector.cs'),
        (Join-Path $fixSrc 'PbeFixer.cs')
    ) `
    -MainClass 'PbeToolkit.Program' `
    -Defines @('TOOLKIT_PRO', 'WITH_DOWNLOADER')

# Release assets are uploaded by CI, and GitHub rewrites non-ASCII asset names,
# so keep an ASCII-named copy of every binary next to the localized one.
$assetMap = @(
    @($nameLocale,  'PBE-Locale-Switcher-v1.exe'),
    @($nameFixer,   'PBE-Update-Fixer-v1.exe'),
    @($nameTools,   'PBE-Toolkit-v2.exe'),
    @($nameToolsV3, 'PBE-Toolkit-v3.exe')
)

foreach ($pair in $assetMap) {
    $src = Join-Path $OutDir $pair[0]
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $OutDir $pair[1]) -Force
    }
}
Write-Host "ASCII-named copies written for release assets." -ForegroundColor DarkGray

Write-Host ""
Write-Host "All done. Output directory: $OutDir" -ForegroundColor Cyan