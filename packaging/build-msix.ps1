<#
.SYNOPSIS
    ADS-B Radar for Windows の自己テスト・Release ビルド・MSIX 生成・署名を行うスクリプト。
.PARAMETER PfxPath
    署名に使用する PFX 証明書のパス。省略時、-CreateSelfSignedCert を指定すると一時自己署名証明書を生成する。
.PARAMETER PfxPassword
    PFX 証明書のパスワード。
.PARAMETER CreateSelfSignedCert
    Package.appxmanifest の Publisher と同一 Subject の自己署名証明書を dist/ に生成して署名する。
#>
param(
    [string]$Configuration = "Release",
    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [switch]$CreateSelfSignedCert,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$Platform = switch ($Platform.ToLowerInvariant()) {
    "x64"   { "x64" }
    "arm64" { "ARM64" }
    default { throw "未対応のプラットフォームです: $Platform（x64 または ARM64 を指定してください）" }
}
$RuntimeIdentifier = "win-" + $Platform.ToLowerInvariant()
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$DistDir = Join-Path $RepoRoot "dist"
$ManifestPath = Join-Path $RepoRoot "src\AdsbRadar.Windows\Package.appxmanifest"
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

Write-Host "=== 1. プレースホルダ画像の確認・生成 ==="
& (Join-Path $PSScriptRoot "ensure-assets.ps1")

if (-not $SkipTests) {
    Write-Host "=== 2. AdsbRadar.Core 自己テスト ==="
    dotnet run --project (Join-Path $RepoRoot "tests\AdsbRadar.Core.Tests\AdsbRadar.Core.Tests.csproj") -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "コア自己テストが失敗しました" }
}

if ([string]::IsNullOrEmpty($PfxPath) -and $CreateSelfSignedCert) {
    [xml]$manifest = Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8
    $Subject = $manifest.Package.Identity.Publisher
    if ([string]::IsNullOrWhiteSpace($Subject)) {
        throw "Package.appxmanifest から Identity.Publisher を取得できませんでした。"
    }
    Write-Host "=== 3. 自己署名証明書の生成（$Subject） ==="
    $CertPassword = if ([string]::IsNullOrEmpty($PfxPassword)) { [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) } else { $PfxPassword }
    $SecurePass = ConvertTo-SecureString -String $CertPassword -Force -AsPlainText
    $Cert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject $Subject `
        -KeyUsage DigitalSignature `
        -FriendlyName "ADS-B Radar Self-Signed" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
        -NotAfter (Get-Date).AddYears(3)

    $PfxPath = Join-Path $DistDir "AdsbRadarWindows.pfx"
    $CerPath = Join-Path $DistDir "AdsbRadarWindows.cer"
    Export-PfxCertificate -Cert $Cert -FilePath $PfxPath -Password $SecurePass | Out-Null
    Export-Certificate -Cert $Cert -FilePath $CerPath | Out-Null
    $PfxPassword = $CertPassword
    Write-Host "公開鍵証明書を出力しました: $CerPath"
}

Write-Host "=== 4. MSIX パッケージのビルド ($Configuration / $Platform / $RuntimeIdentifier) ==="
$AppProj = Join-Path $RepoRoot "src\AdsbRadar.Windows\AdsbRadar.Windows.csproj"
dotnet restore $AppProj -r $RuntimeIdentifier
if ($LASTEXITCODE -ne 0) { throw "restore に失敗しました" }

# パッケージは未署名で生成し、後段で signtool により署名する
# （MSBuild 経由の証明書取り込みはパスワード付き PFX で失敗するため使わない）
$BuildArgs = @(
    "build", $AppProj,
    "-c", $Configuration,
    "-p:Platform=$Platform",
    "-r", $RuntimeIdentifier,
    "--no-restore",
    "-p:GenerateAppxPackageOnBuild=true",
    "-p:UapAppxPackageBuildMode=SideloadOnly",
    "-p:AppxPackageDir=$DistDir\AppPackages\",
    "-p:AppxPackageSigningEnabled=false",
    "-p:PackageCertificateKeyFile="
)
& dotnet @BuildArgs
if ($LASTEXITCODE -ne 0) { throw "MSIX ビルドに失敗しました" }

$MsixFile = Get-ChildItem -Path $DistDir -Recurse -Filter "*.msix" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $MsixFile) {
    throw ".msix ファイルが見つかりません"
}

$OutMsix = Join-Path $DistDir $MsixFile.Name
if ($MsixFile.FullName -ne $OutMsix) {
    Copy-Item $MsixFile.FullName $OutMsix -Force
}

if (-not [string]::IsNullOrEmpty($PfxPath) -and (Test-Path -LiteralPath $PfxPath)) {
    Write-Host "=== 5. signtool で MSIX へ署名 ==="
    $SignTool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
    if (-not $SignTool) {
        $KitsRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
        $ArchOrder = if ($env:PROCESSOR_ARCHITECTURE -eq "ARM64") {
            @("arm64", "x64", "x86")
        }
        else {
            @("x64", "x86")
        }
        foreach ($arch in $ArchOrder) {
            $SignTool = Get-ChildItem -Path $KitsRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -like "*\$arch\signtool.exe" } |
                Sort-Object FullName -Descending |
                Select-Object -First 1 -ExpandProperty FullName
            if ($SignTool) { break }
        }
    }
    if (-not $SignTool) {
        throw "signtool.exe が見つかりません。Windows SDK を確認してください。"
    }
    $SignArgs = @("sign", "/fd", "SHA256", "/f", $PfxPath)
    if (-not [string]::IsNullOrEmpty($PfxPassword)) {
        $SignArgs += @("/p", $PfxPassword)
    }
    $SignArgs += $OutMsix
    & $SignTool @SignArgs
    if ($LASTEXITCODE -ne 0) { throw "signtool 署名に失敗しました" }
    Write-Host "署名完了: $OutMsix"
}
else {
    Write-Host "証明書が未指定のため未署名 MSIX を出力しました: $OutMsix"
}
