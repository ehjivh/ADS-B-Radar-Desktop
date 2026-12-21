<#
.SYNOPSIS
    不足している MSIX ロゴ PNG をモノクロ・レーダー風のプレースホルダ画像として生成する。
    すでに正式アイコンが配置されている場合は上書きしない。
#>
param(
    [string]$AssetsDir = (Join-Path $PSScriptRoot "..\src\AdsbRadar.Windows\Assets")
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $AssetsDir | Out-Null

try {
    Add-Type -AssemblyName System.Drawing -ErrorAction Stop
}
catch {
    if ($PSVersionTable.PSEdition -eq "Core") {
        $winPs = Get-Command powershell.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
        if ($winPs) {
            Write-Host "[info] System.Drawing を読み込めないため powershell.exe へ委譲します。"
            & $winPs -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -AssetsDir $AssetsDir
            if ($LASTEXITCODE -ne 0) {
                throw "powershell.exe 経由でのアセット生成に失敗しました（終了コード: $LASTEXITCODE）"
            }
            return
        }
    }
    throw "System.Drawing アセンブリを読み込めません。Windows PowerShell 5.1 で実行してください。"
}

function New-PlaceholderPng {
    param(
        [string]$Path,
        [int]$Width,
        [int]$Height
    )
    if (Test-Path -LiteralPath $Path) {
        Write-Host "[skip] $Path はすでに存在します"
        return
    }
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $bg = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        $fg = [System.Drawing.Color]::FromArgb(255, 0, 0, 0)
        $gray = [System.Drawing.Color]::FromArgb(255, 140, 140, 140)
        $g.Clear($bg)

        $minDim = [Math]::Min($Width, $Height)
        $cx = [float]($Width / 2.0)
        $cy = [float]($Height / 2.0)
        $rOuter = [float]($minDim * 0.38)
        $rInner = [float]($minDim * 0.20)
        $penWOuter = [Math]::Max(1.5, [float]($minDim * 0.04))
        $penWInner = [Math]::Max(1.0, [float]($minDim * 0.02))

        $outerPen = New-Object System.Drawing.Pen($fg, $penWOuter)
        $innerPen = New-Object System.Drawing.Pen($gray, $penWInner)
        $brush = New-Object System.Drawing.SolidBrush($fg)
        try {
            $g.DrawEllipse($outerPen, $cx - $rOuter, $cy - $rOuter, $rOuter * 2, $rOuter * 2)
            $g.DrawEllipse($innerPen, $cx - $rInner, $cy - $rInner, $rInner * 2, $rInner * 2)

            # 北東向き針路三角形（航空機イメージ）
            $pts = @(
                (New-Object System.Drawing.PointF(($cx + $rOuter * 0.42), ($cy - $rOuter * 0.42))),
                (New-Object System.Drawing.PointF(($cx - $rOuter * 0.28), ($cy + $rOuter * 0.02))),
                (New-Object System.Drawing.PointF(($cx - $rOuter * 0.02), ($cy + $rOuter * 0.28)))
            )
            $g.FillPolygon($brush, $pts)
        }
        finally {
            $outerPen.Dispose()
            $innerPen.Dispose()
            $brush.Dispose()
        }

        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Host "[gen]  $Path (${Width}x${Height})"
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$targets = @(
    @{ Name = "StoreLogo.png"; W = 50; H = 50 },
    @{ Name = "LockScreenLogo.scale-200.png"; W = 48; H = 48 },
    @{ Name = "Square44x44Logo.scale-200.png"; W = 88; H = 88 },
    @{ Name = "Square44x44Logo.targetsize-24_altform-unplated.png"; W = 24; H = 24 },
    @{ Name = "Square150x150Logo.scale-200.png"; W = 300; H = 300 },
    @{ Name = "Wide310x150Logo.scale-200.png"; W = 620; H = 300 },
    @{ Name = "SplashScreen.scale-200.png"; W = 1240; H = 600 }
)

foreach ($t in $targets) {
    New-PlaceholderPng -Path (Join-Path $AssetsDir $t.Name) -Width $t.W -Height $t.H
}
