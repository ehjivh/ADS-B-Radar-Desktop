<#
.SYNOPSIS
    Microsoft Store 提出用パッケージ（.msixupload）を生成する。
    Store 提出分は未署名でアップロードし、署名は Store 側が行う。
    実機検証用の自己署名 MSIX は build-msix.ps1 を使う。
.PARAMETER Configuration
    ビルド構成（既定: Release）。
.PARAMETER Platform
    対象プラットフォーム。既定は "x64|ARM64" バンドル。単一プラットフォームも指定可能。
.PARAMETER AllowPlaceholderIdentity
    Package.appxmanifest のプレースホルダ Identity を許容してビルドする（CI 検証用）。
    実提出時は指定せず、Partner Center の実値へ置換してから実行すること。
.PARAMETER SkipTests
    Core 自己テストをスキップする。
#>
param(
    [string]$Configuration = "Release",
    [string]$Platform = "x64|ARM64",
    [switch]$AllowPlaceholderIdentity,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$ManifestPath = Join-Path $RepoRoot "src\AdsbRadar.Windows\Package.appxmanifest"
$manifestRaw = Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8
if (-not $AllowPlaceholderIdentity -and $manifestRaw -match 'PLACEHOLDER') {
    throw "Package.appxmanifest にプレースホルダ値（PLACEHOLDER）が残っています。Partner Center の実値へ置換するか、CI 検証用途でのみ -AllowPlaceholderIdentity を指定してください。"
}

$RawPlatforms = $Platform -split '[|,;]' | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrEmpty($_) }
if ($RawPlatforms.Count -eq 0) {
    throw "プラットフォームが指定されていません。例: x64|ARM64, x64, ARM64"
}

$TargetPlatforms = New-Object System.Collections.Generic.List[string]
$TargetRids = New-Object System.Collections.Generic.List[string]
foreach ($item in $RawPlatforms) {
    $normalized = switch ($item.ToLowerInvariant()) {
        "x64"   { "x64" }
        "arm64" { "ARM64" }
        default { throw "未対応のプラットフォームです: $item（x64、ARM64、または x64|ARM64 を指定してください）" }
    }
    if (-not $TargetPlatforms.Contains($normalized)) {
        $TargetPlatforms.Add($normalized)
        $TargetRids.Add("win-" + $normalized.ToLowerInvariant())
    }
}

$BundlePlatforms = $TargetPlatforms -join "|"
$PrimaryPlatform = $TargetPlatforms[0]
$DistDir = Join-Path $RepoRoot "dist-store"
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

Write-Host "=== 1. プレースホルダ画像の確認・生成 ==="
& (Join-Path $PSScriptRoot "ensure-assets.ps1")

if (-not $SkipTests) {
    Write-Host "=== 2. AdsbRadar.Core 自己テスト ==="
    dotnet run --project (Join-Path $RepoRoot "tests\AdsbRadar.Core.Tests\AdsbRadar.Core.Tests.csproj") -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "コア自己テストが失敗しました" }
}

Write-Host "=== 3. Store 提出用パッケージのビルド ($Configuration / $BundlePlatforms / $($TargetRids -join ', ')) ==="
$AppProj = Join-Path $RepoRoot "src\AdsbRadar.Windows\AdsbRadar.Windows.csproj"

if ($TargetPlatforms.Count -eq 1) {
    $SingleRid = $TargetRids[0]
    dotnet restore $AppProj -r $SingleRid
    if ($LASTEXITCODE -ne 0) { throw "restore に失敗しました ($SingleRid)" }

    $BuildArgs = @(
        "build", $AppProj,
        "-c", $Configuration,
        "-p:Platform=$PrimaryPlatform",
        "-r", $SingleRid,
        "--no-restore",
        "-p:GenerateAppxPackageOnBuild=true",
        "-p:AppxPackageSigningEnabled=false",
        "-p:PackageCertificateKeyFile=",
        "-p:UapAppxPackageBuildMode=StoreUpload",
        "-p:AppxBundle=Always",
        "-p:AppxBundlePlatforms=$BundlePlatforms",
        "-p:AppxPackageDir=$DistDir\AppPackages\"
    )
}
else {
    # 複数 RID バンドル時は -r を付けず 1 回だけ restore し、build でもグローバル -r を指定しない
    # 注: この単一プロジェクト MSIX 複数アーキテクチャバンドル経路は .NET 11 SDK 環境で未検証
    dotnet restore $AppProj
    if ($LASTEXITCODE -ne 0) { throw "restore に失敗しました ($($TargetRids -join ', '))" }

    $BuildArgs = @(
        "build", $AppProj,
        "-c", $Configuration,
        "-p:Platform=$PrimaryPlatform",
        "--no-restore",
        "-p:GenerateAppxPackageOnBuild=true",
        "-p:AppxPackageSigningEnabled=false",
        "-p:PackageCertificateKeyFile=",
        "-p:UapAppxPackageBuildMode=StoreUpload",
        "-p:AppxBundle=Always",
        "-p:AppxBundlePlatforms=$BundlePlatforms",
        "-p:AppxPackageDir=$DistDir\AppPackages\"
    )
}

& dotnet @BuildArgs
if ($LASTEXITCODE -ne 0) { throw "Store 提出用パッケージのビルドに失敗しました" }

$UploadFile = Get-ChildItem -Path $DistDir -Recurse -Filter "*.msixupload" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $UploadFile) {
    throw ".msixupload ファイルが見つかりません"
}
$OutFile = Join-Path $DistDir $UploadFile.Name
if ($UploadFile.FullName -ne $OutFile) {
    Copy-Item $UploadFile.FullName $OutFile -Force
}

$hash = (Get-FileHash -LiteralPath $OutFile -Algorithm SHA256).Hash.ToLowerInvariant()
$shaPath = "$OutFile.sha256"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($shaPath, "$hash  $($UploadFile.Name)`n", $utf8NoBom)

Write-Host "Store 提出用パッケージを出力しました: $OutFile"
Write-Host "チェックサム: $shaPath ($hash)"
Write-Host "対象プラットフォーム: $BundlePlatforms"
