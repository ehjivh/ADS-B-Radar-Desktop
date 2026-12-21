<#
.SYNOPSIS
    ADS-B Radar for Windows を unpackaged（パッケージなし）・自己完結型で publish する。
.DESCRIPTION
    AdsbRadar.Windows.csproj の既定値（WindowsPackageType=MSIX）は変更せず、
    dotnet publish 時のプロパティ上書き（-p:WindowsPackageType=None 等）で出力する。
#>
param(
    [string]$Version = "",
    [string]$Configuration = "Release",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$Platform = "x64",
    [string]$OutputDir = "",
    [string]$IconPath = "",
    [switch]$SkipTests,
    [switch]$SkipAssets
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$AppProj = Join-Path $RepoRoot "src\AdsbRadar.Windows\AdsbRadar.Windows.csproj"
$TestProj = Join-Path $RepoRoot "tests\AdsbRadar.Core.Tests\AdsbRadar.Core.Tests.csproj"
$EnvCs = Join-Path $RepoRoot "src\AdsbRadar.Windows\Services\AppRuntimeEnvironment.cs"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet コマンドが見つかりません。.NET 11 SDK をインストールしてください。"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $env:ADSBRADAR_VERSION
}
if ([string]::IsNullOrWhiteSpace($Version) -and (Test-Path -LiteralPath $EnvCs -PathType Leaf)) {
    $envText = Get-Content -LiteralPath $EnvCs -Raw -Encoding UTF8
    if ($envText -match 'AppVersion\s*=\s*"([^"]+)"') {
        $Version = $Matches[1]
    }
}
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "バージョンを決定できませんでした。-Version または環境変数 ADSBRADAR_VERSION を指定してください。"
}

$Version = $Version.Trim()
if ($Version.StartsWith("v")) {
    $Version = $Version.Substring(1)
}
if ($Version -notmatch '^\d+(\.\d+){1,2}(-[0-9A-Za-z.-]+)?$') {
    throw "バージョン形式が不正です: $Version"
}

$baseParts = ($Version -split '-', 2)[0] -split '\.'
$vMajor = [int]$baseParts[0]
$vMinor = if ($baseParts.Length -ge 2) { [int]$baseParts[1] } else { 0 }
$vPatch = if ($baseParts.Length -ge 3) { [int]$baseParts[2] } else { 0 }
$NumericVersion = "$vMajor.$vMinor.$vPatch.0"

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "dist\windows-unpackaged"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot $OutputDir
}

if (-not $SkipAssets) {
    Write-Host "=== 1. アセット画像の確認・補完 ==="
    $ensureAssetsScript = Join-Path $PSScriptRoot "ensure-assets.ps1"
    if ($PSVersionTable.PSEdition -eq "Core") {
        $winPs = Get-Command powershell.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
        if ($winPs) {
            & $winPs -NoProfile -ExecutionPolicy Bypass -File $ensureAssetsScript
            if ($LASTEXITCODE -ne 0) { throw "ensure-assets.ps1 の実行に失敗しました" }
        }
        else {
            & $ensureAssetsScript
        }
    }
    else {
        & $ensureAssetsScript
    }
}

if (-not $SkipTests) {
    Write-Host "=== 2. AdsbRadar.Core 自己テスト ==="
    dotnet run --project $TestProj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "コア自己テストが失敗しました" }
}

Write-Host "=== 3. 出力先の初期化: $OutputDir ==="
if (Test-Path -LiteralPath $OutputDir) {
    Remove-Item -LiteralPath $OutputDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$TempIconPath = ""
$EffectiveIconPath = ""
try {
    if (-not [string]::IsNullOrWhiteSpace($IconPath) -and (Test-Path -LiteralPath $IconPath -PathType Leaf)) {
        $EffectiveIconPath = (Resolve-Path -LiteralPath $IconPath).Path
    }
    elseif (-not $SkipAssets) {
        $TempIconPath = Join-Path ([System.IO.Path]::GetTempPath()) ("adsbradar-icon-" + [Guid]::NewGuid().ToString("N") + ".ico")
        $buildIconScript = Join-Path $PSScriptRoot "build-icon.ps1"
        & $buildIconScript -OutputIco $TempIconPath
        if (Test-Path -LiteralPath $TempIconPath -PathType Leaf) {
            $EffectiveIconPath = $TempIconPath
        }
    }

    Write-Host "=== 4. dotnet publish (unpackaged / $Configuration / $RuntimeIdentifier / v$Version) ==="
    $publishArgs = @(
        "publish", $AppProj,
        "-c", $Configuration,
        "-r", $RuntimeIdentifier,
        "--self-contained", "true",
        "-p:Platform=$Platform",
        "-p:WindowsPackageType=None",
        "-p:WindowsAppSDKSelfContained=true",
        "-p:SelfContained=true",
        "-p:EnableMsixTooling=true",
        "-p:GenerateAppxPackageOnBuild=false",
        "-p:AppxPackage=false",
        "-p:AppxPackageSigningEnabled=false",
        "-p:PublishSingleFile=false",
        "-p:Version=$Version",
        "-p:AssemblyVersion=$NumericVersion",
        "-p:FileVersion=$NumericVersion",
        "-p:InformationalVersion=$Version",
        "-o", $OutputDir
    )

    if (-not [string]::IsNullOrWhiteSpace($EffectiveIconPath)) {
        $publishArgs += "-p:ApplicationIcon=$EffectiveIconPath"
        Write-Host "[info] ApplicationIcon を適用: $EffectiveIconPath"
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "unpackaged publish に失敗しました" }

    # 単体 unpackaged 実行でも MainWindow の AppWindow.SetIcon が参照できるよう AdsbRadar.ico を配置する
    if (-not [string]::IsNullOrWhiteSpace($EffectiveIconPath) -and (Test-Path -LiteralPath $EffectiveIconPath -PathType Leaf)) {
        Copy-Item -LiteralPath $EffectiveIconPath -Destination (Join-Path $OutputDir "AdsbRadar.ico") -Force
        Write-Host "[info] AdsbRadar.ico を出力先へ配置しました: $(Join-Path $OutputDir "AdsbRadar.ico")"
    }
}
finally {
    if (-not [string]::IsNullOrWhiteSpace($TempIconPath) -and (Test-Path -LiteralPath $TempIconPath)) {
        Remove-Item -LiteralPath $TempIconPath -Force -ErrorAction SilentlyContinue
    }
}

# unpackaged 実行時、WinUI は exe と同フォルダの resources.pri から XAML を解決する。
# publish 出力の resources.pri は Windows App SDK 側の小さい pri で上書きされている場合があり、
# そのままだと起動時に "Cannot locate resource from 'ms-appx:///Views/MainWindow.xaml'" で落ちる。
# アプリ本体の pri（AdsbRadar.Windows.pri）を resources.pri として必ず配置し直す。
$priDest = Join-Path $OutputDir "resources.pri"
$appPri = Join-Path $OutputDir "AdsbRadar.Windows.pri"
if (Test-Path -LiteralPath $appPri -PathType Leaf) {
    Copy-Item -LiteralPath $appPri -Destination $priDest -Force
    Write-Host "[info] resources.pri をアプリ本体の pri で置き換えました: $appPri"
}
else {
    $objDir = Join-Path $RepoRoot "src\AdsbRadar.Windows\obj"
    $priSource = Get-ChildItem -LiteralPath $objDir -Filter "AdsbRadar.Windows.pri" -File -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Length -gt 0 } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($null -ne $priSource) {
        Copy-Item -LiteralPath $priSource.FullName -Destination $priDest -Force
        Write-Host "[info] resources.pri を obj から補いました: $($priSource.FullName)"
    }
    else {
        throw "アプリ本体の pri（AdsbRadar.Windows.pri）が見つかりません。XAML リソースを解決できません。"
    }
}

$assetsOutDir = Join-Path $OutputDir "Assets"
if (-not (Test-Path -LiteralPath $assetsOutDir -PathType Container)) {
    $assetsSrcDir = Join-Path $RepoRoot "src\AdsbRadar.Windows\Assets"
    if (Test-Path -LiteralPath $assetsSrcDir -PathType Container) {
        Copy-Item -LiteralPath $assetsSrcDir -Destination $assetsOutDir -Recurse -Force
        Write-Host "[info] Assets をソースから補いました: $assetsSrcDir"
    }
}

Write-Host "=== 5. publish 出力の整合性検証 ==="
$requiredFiles = @(
    "AdsbRadar.Windows.exe",
    "AdsbRadar.Windows.dll",
    "AdsbRadar.Core.dll",
    "Microsoft.Graphics.Canvas.dll",
    "Microsoft.UI.Xaml.dll",
    "Microsoft.WindowsAppRuntime.dll",
    "resources.pri"
)

foreach ($relPath in $requiredFiles) {
    $fullPath = Join-Path $OutputDir $relPath
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "publish 出力に必須ファイルが見つかりません: $relPath ($fullPath)"
    }
    if ((Get-Item -LiteralPath $fullPath).Length -le 0) {
        throw "publish 出力の必須ファイルが空です: $relPath ($fullPath)"
    }
}

$requiredAssets = @(
    "Assets\StoreLogo.png",
    "Assets\Square150x150Logo.scale-200.png",
    "Assets\Square44x44Logo.scale-200.png"
)
foreach ($assetRel in $requiredAssets) {
    $assetFull = Join-Path $OutputDir $assetRel
    if (-not (Test-Path -LiteralPath $assetFull -PathType Leaf)) {
        throw "publish 出力に必須アセットが見つかりません: $assetRel ($assetFull)"
    }
}

$dllCount = (Get-ChildItem -LiteralPath $OutputDir -Filter "*.dll" -File -ErrorAction SilentlyContinue | Measure-Object).Count
Write-Host "=== 完了 ==="
Write-Host "バージョン : $Version ($NumericVersion)"
Write-Host "出力先     : $OutputDir"
Write-Host "DLL 件数   : $dllCount"
