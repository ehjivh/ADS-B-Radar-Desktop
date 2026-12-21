<#
.SYNOPSIS
    不足している Windows 用アプリアイコン・MSIX ロゴ PNG を正式原画（assets/icon.svg）から生成する。
    すでに PNG が配置されている場合は上書きしない。
.DESCRIPTION
    1. 第 1 手段: Node.js + @resvg/resvg-js（一時ディレクトリへ導入・実行後削除）
    2. 第 2 手段: Python + resvg-py（一時ディレクトリへ導入・実行後削除）
    cairosvg は Windows で Cairo DLL を要するため使用しない。
    いずれの SVG 変換も失敗した場合のみ警告を表示し、従来のモノクロ・プレースホルダ PNG へフォールバックする。
#>
param(
    [string]$AssetsDir = (Join-Path $PSScriptRoot "..\src\AdsbRadar.Windows\Assets"),
    [string]$SvgPath = (Join-Path $PSScriptRoot "..\assets\icon.svg"),
    [switch]$FallbackOnly
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $AssetsDir | Out-Null

$targets = @(
    @{ Name = "StoreLogo.png"; W = 50; H = 50 },
    @{ Name = "LockScreenLogo.scale-200.png"; W = 48; H = 48 },
    @{ Name = "Square44x44Logo.scale-200.png"; W = 88; H = 88 },
    @{ Name = "Square44x44Logo.targetsize-24_altform-unplated.png"; W = 24; H = 24 },
    @{ Name = "Square150x150Logo.scale-200.png"; W = 300; H = 300 },
    @{ Name = "Wide310x150Logo.scale-200.png"; W = 620; H = 300 },
    @{ Name = "SplashScreen.scale-200.png"; W = 1240; H = 600 }
)

function Get-MissingTargets {
    $missing = @()
    foreach ($t in $targets) {
        $p = Join-Path $AssetsDir $t.Name
        if (-not (Test-Path -LiteralPath $p -PathType Leaf) -or ((Get-Item -LiteralPath $p).Length -le 0)) {
            $missing += $t
        }
        else {
            Write-Host "[skip] $p はすでに存在します"
        }
    }
    return $missing
}

function Invoke-ExternalCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )
    # PowerShell 5.1 では外部コマンドの stderr 出力が $ErrorActionPreference="Stop" で例外化するため一時緩和する
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $FilePath @Arguments
        return $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevPref
    }
}

function Invoke-SvgRenderWithNode {
    param(
        [Parameter(Mandatory = $true)][string]$SvgFullPath,
        [Parameter(Mandatory = $true)][array]$MissingItems,
        [Parameter(Mandatory = $true)][string]$OutAssetsDir
    )

    $nodeCmd = Get-Command node.exe -ErrorAction SilentlyContinue
    if (-not $nodeCmd) { $nodeCmd = Get-Command node -ErrorAction SilentlyContinue }
    $npmCmd = Get-Command npm.cmd -ErrorAction SilentlyContinue
    if (-not $npmCmd) { $npmCmd = Get-Command npm -ErrorAction SilentlyContinue }
    if (-not $nodeCmd -or -not $npmCmd) {
        return "node または npm が見つかりません"
    }

    $tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("adsbradar-resvg-js-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
    try {
        Write-Host "[info] Node.js (@resvg/resvg-js) を一時ディレクトリへ導入して SVG を変換します..."
        $npmExit = Invoke-ExternalCommand -FilePath $npmCmd.Source -Arguments @(
            "install", "--no-save", "--no-audit", "--no-fund", "--prefix", $tempDir, "@resvg/resvg-js"
        )
        if ($npmExit -ne 0) {
            return "npm install @resvg/resvg-js が終了コード $npmExit で失敗しました"
        }

        $manifestPath = Join-Path $tempDir "targets.json"
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $targetsJson = ConvertTo-Json -InputObject @($MissingItems | ForEach-Object {
                [PSCustomObject]@{ name = $_.Name; w = $_.W; h = $_.H }
            }) -Depth 3
        [System.IO.File]::WriteAllText($manifestPath, $targetsJson, $utf8NoBom)

        $scriptPath = Join-Path $tempDir "render-svg.cjs"
        $nodeScript = @'
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require('@resvg/resvg-js');

const [, , svgPath, targetsPath, outDir] = process.argv;
const svgText = fs.readFileSync(svgPath, 'utf8');
const targets = JSON.parse(fs.readFileSync(targetsPath, 'utf8'));

function extractSvgInner(svg) {
  const openEnd = svg.indexOf('>');
  const closeStart = svg.lastIndexOf('</svg>');
  if (openEnd === -1 || closeStart === -1 || closeStart <= openEnd) {
    throw new Error('SVG のルート要素を解析できません');
  }
  return svg.slice(openEnd + 1, closeStart);
}

const innerSvg = extractSvgInner(svgText);

for (const t of targets) {
  const outPath = path.join(outDir, t.name);
  let resvg;
  if (t.w === t.h) {
    resvg = new Resvg(svgText, { fitTo: { mode: 'width', value: t.w } });
  } else {
    const iconSize = Math.round(Math.min(t.w, t.h) * 0.72);
    const ox = (t.w - iconSize) / 2;
    const oy = (t.h - iconSize) / 2;
    const scale = iconSize / 1024;
    const wrapped = `<svg xmlns="http://www.w3.org/2000/svg" width="${t.w}" height="${t.h}" viewBox="0 0 ${t.w} ${t.h}"><g transform="translate(${ox}, ${oy}) scale(${scale})">${innerSvg}</g></svg>`;
    resvg = new Resvg(wrapped, { fitTo: { mode: 'original' } });
  }
  const rendered = resvg.render();
  if (rendered.width !== t.w || rendered.height !== t.h) {
    throw new Error(`出力サイズが一致しません: ${t.name} (${rendered.width}x${rendered.height}, 期待 ${t.w}x${t.h})`);
  }
  const pngBuffer = rendered.asPng();
  if (!pngBuffer || pngBuffer.length === 0) {
    throw new Error(`空の PNG が生成されました: ${t.name}`);
  }
  fs.writeFileSync(outPath, pngBuffer);
  console.log(`[svg:node] ${outPath} (${t.w}x${t.h}, ${pngBuffer.length} bytes)`);
}
'@
        [System.IO.File]::WriteAllText($scriptPath, $nodeScript, $utf8NoBom)

        $nodeExit = Invoke-ExternalCommand -FilePath $nodeCmd.Source -Arguments @(
            $scriptPath, $SvgFullPath, $manifestPath, $OutAssetsDir
        )
        if ($nodeExit -ne 0) {
            return "node SVG 変換スクリプトが終了コード $nodeExit で失敗しました"
        }
        return ""
    }
    catch {
        return "Node.js (@resvg/resvg-js) 実行中に例外が発生しました: $($_.Exception.Message)"
    }
    finally {
        if (Test-Path -LiteralPath $tempDir) {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-SvgRenderWithPython {
    param(
        [Parameter(Mandatory = $true)][string]$SvgFullPath,
        [Parameter(Mandatory = $true)][array]$MissingItems,
        [Parameter(Mandatory = $true)][string]$OutAssetsDir
    )

    $pyCmd = $null
    $pyBaseArgs = @()
    foreach ($candidate in @("python.exe", "python", "py.exe", "py", "python3")) {
        $found = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($found) {
            $pyCmd = $found.Source
            if ($candidate -like "py*") {
                $pyBaseArgs = @("-3")
            }
            break
        }
    }
    if (-not $pyCmd) {
        return "python / py / python3 が見つかりません"
    }

    $tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("adsbradar-resvg-py-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
    $prevPythonPath = $env:PYTHONPATH
    try {
        Write-Host "[info] Python (resvg-py) を一時ディレクトリへ導入して SVG を変換します..."
        $pipArgs = $pyBaseArgs + @("-m", "pip", "install", "--quiet", "--disable-pip-version-check", "--target", $tempDir, "resvg-py")
        $pipExit = Invoke-ExternalCommand -FilePath $pyCmd -Arguments $pipArgs
        if ($pipExit -ne 0) {
            return "pip install resvg-py が終了コード $pipExit で失敗しました"
        }

        $manifestPath = Join-Path $tempDir "targets.json"
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $targetsJson = ConvertTo-Json -InputObject @($MissingItems | ForEach-Object {
                [PSCustomObject]@{ name = $_.Name; w = $_.W; h = $_.H }
            }) -Depth 3
        [System.IO.File]::WriteAllText($manifestPath, $targetsJson, $utf8NoBom)

        $scriptPath = Join-Path $tempDir "render-svg.py"
        $pyScript = @'
import json
import os
import sys
import resvg_py

svg_path, targets_path, out_dir = sys.argv[1], sys.argv[2], sys.argv[3]
with open(svg_path, "r", encoding="utf-8") as f:
    svg_text = f.read()
with open(targets_path, "r", encoding="utf-8") as f:
    targets = json.load(f)

def extract_svg_inner(svg):
    open_end = svg.find(">")
    close_start = svg.rfind("</svg>")
    if open_end == -1 or close_start == -1 or close_start <= open_end:
        raise ValueError("SVG のルート要素を解析できません")
    return svg[open_end + 1:close_start]

inner_svg = extract_svg_inner(svg_text)

for t in targets:
    name = t["name"]
    w = int(t["w"])
    h = int(t["h"])
    out_path = os.path.join(out_dir, name)
    if w == h:
        png_bytes = resvg_py.svg_to_bytes(svg_string=svg_text, width=w, height=h)
    else:
        icon_size = round(min(w, h) * 0.72)
        ox = (w - icon_size) / 2.0
        oy = (h - icon_size) / 2.0
        scale = icon_size / 1024.0
        wrapped = (
            f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">'
            f'<g transform="translate({ox}, {oy}) scale({scale})">{inner_svg}</g></svg>'
        )
        png_bytes = resvg_py.svg_to_bytes(svg_string=wrapped, width=w, height=h)
    if not png_bytes:
        raise RuntimeError(f"空の PNG が生成されました: {name}")
    with open(out_path, "wb") as f:
        f.write(png_bytes)
    print(f"[svg:python] {out_path} ({w}x{h}, {len(png_bytes)} bytes)")
'@
        [System.IO.File]::WriteAllText($scriptPath, $pyScript, $utf8NoBom)

        $env:PYTHONPATH = if ([string]::IsNullOrEmpty($prevPythonPath)) { $tempDir } else { "$tempDir$([IO.Path]::PathSeparator)$prevPythonPath" }
        $runArgs = $pyBaseArgs + @($scriptPath, $SvgFullPath, $manifestPath, $OutAssetsDir)
        $pyExit = Invoke-ExternalCommand -FilePath $pyCmd -Arguments $runArgs
        if ($pyExit -ne 0) {
            return "python SVG 変換スクリプトが終了コード $pyExit で失敗しました"
        }
        return ""
    }
    catch {
        return "Python (resvg-py) 実行中に例外が発生しました: $($_.Exception.Message)"
    }
    finally {
        $env:PYTHONPATH = $prevPythonPath
        if (Test-Path -LiteralPath $tempDir) {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$missingBefore = Get-MissingTargets
if ($missingBefore.Count -eq 0) {
    Write-Host "[info] すべての PNG アセットが配置済みのため処理を終了します。"
    return
}

$fallbackReason = ""
if (-not $FallbackOnly) {
    if (-not (Test-Path -LiteralPath $SvgPath -PathType Leaf)) {
        $fallbackReason = "原画 SVG が見つかりません: $SvgPath"
    }
    else {
        $resolvedSvg = (Resolve-Path -LiteralPath $SvgPath).Path
        $resolvedAssets = (Resolve-Path -LiteralPath $AssetsDir).Path

        $nodeErr = Invoke-SvgRenderWithNode -SvgFullPath $resolvedSvg -MissingItems $missingBefore -OutAssetsDir $resolvedAssets
        $remaining = @($missingBefore | Where-Object {
                $p = Join-Path $resolvedAssets $_.Name
                -not (Test-Path -LiteralPath $p -PathType Leaf) -or ((Get-Item -LiteralPath $p).Length -le 0)
            })
        if ($remaining.Count -eq 0) {
            Write-Host "[info] assets/icon.svg から不足 PNG をすべて生成しました（Node.js / @resvg/resvg-js）。"
            return
        }

        Write-Host "[info] Node.js 経路で未生成ファイルが残ったため Python 経路を試みます（理由: $nodeErr）。"
        $pyErr = Invoke-SvgRenderWithPython -SvgFullPath $resolvedSvg -MissingItems $remaining -OutAssetsDir $resolvedAssets
        $remaining = @($remaining | Where-Object {
                $p = Join-Path $resolvedAssets $_.Name
                -not (Test-Path -LiteralPath $p -PathType Leaf) -or ((Get-Item -LiteralPath $p).Length -le 0)
            })
        if ($remaining.Count -eq 0) {
            Write-Host "[info] assets/icon.svg から不足 PNG をすべて生成しました（Python / resvg-py）。"
            return
        }

        $fallbackReason = "Node: $nodeErr / Python: $pyErr"
    }
}
else {
    $fallbackReason = "powershell.exe 経由のフォールバック実行"
}

Write-Warning "assets/icon.svg からの PNG 生成に失敗したため、従来のモノクロ・プレースホルダ PNG へフォールバックします（理由: $fallbackReason）。"

try {
    Add-Type -AssemblyName System.Drawing -ErrorAction Stop
}
catch {
    if ($PSVersionTable.PSEdition -eq "Core") {
        $winPs = Get-Command powershell.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
        if ($winPs) {
            Write-Host "[info] System.Drawing を読み込めないため powershell.exe へ委譲します。"
            & $winPs -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -AssetsDir $AssetsDir -SvgPath $SvgPath -FallbackOnly
            if ($LASTEXITCODE -ne 0) {
                throw "powershell.exe 経由でのフォールバック生成に失敗しました（終了コード: $LASTEXITCODE）"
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
    if ((Test-Path -LiteralPath $Path -PathType Leaf) -and ((Get-Item -LiteralPath $Path).Length -gt 0)) {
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
        Write-Host "[gen:fallback] $Path (${Width}x${Height})"
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

foreach ($t in $targets) {
    New-PlaceholderPng -Path (Join-Path $AssetsDir $t.Name) -Width $t.W -Height $t.H
}
