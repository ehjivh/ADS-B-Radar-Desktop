<#
.SYNOPSIS
    ADS-B Radar for Windows の unpackaged publish・NSIS インストーラー exe 生成・SHA-256 算出を一括実行する。
#>
param(
    [string]$Version = "",
    [string]$Configuration = "Release",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$Platform = "x64",
    [string]$PublishDir = "",
    [string]$OutputDir = "",
    [string]$IconPath = "",
    [switch]$SkipTests,
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$EnvCs = Join-Path $RepoRoot "src\AdsbRadar.Windows\Services\AppRuntimeEnvironment.cs"
$TestProj = Join-Path $RepoRoot "tests\AdsbRadar.Core.Tests\AdsbRadar.Core.Tests.csproj"
$BuildIconScript = Join-Path $PSScriptRoot "build-icon.ps1"
$BuildUnpackagedScript = Join-Path $PSScriptRoot "build-unpackaged.ps1"
$NsiScript = Join-Path $PSScriptRoot "installer\AdsbRadar.nsi"
$LicenseFile = Join-Path $RepoRoot "LICENSE"

function Find-MakeNsis {
    $cmd = Get-Command makensis.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $cmdNoExt = Get-Command makensis -ErrorAction SilentlyContinue
    if ($cmdNoExt) { return $cmdNoExt.Source }

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        $candidates += (Join-Path ${env:ProgramFiles(x86)} "NSIS\makensis.exe")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        $candidates += (Join-Path $env:ProgramFiles "NSIS\makensis.exe")
    }
    $candidates += "C:\ProgramData\chocolatey\bin\makensis.exe"

    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            return $path
        }
    }
    return $null
}

function ConvertTo-NsisEscapedPath {
    param([Parameter(Mandatory = $true)][string]$Value)
    return $Value.Replace('$', '$$')
}

# 1. バージョン決定・検証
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

$Arch = if ($RuntimeIdentifier -match '^win-(.+)$') { $Matches[1] } else { $RuntimeIdentifier }

if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $PublishDir = Join-Path $RepoRoot "dist\windows-unpackaged"
}
elseif (-not [System.IO.Path]::IsPathRooted($PublishDir)) {
    $PublishDir = Join-Path $RepoRoot $PublishDir
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "dist\windows"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot $OutputDir
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

# 2. makensis.exe の確認
$MakeNsis = Find-MakeNsis
if (-not $MakeNsis) {
    Write-Host "エラー: NSIS（makensis.exe）が見つかりません。" -ForegroundColor Red
    Write-Host "  winget install NSIS.NSIS または choco install nsis -y で導入してください。"
    throw "makensis.exe が見つかりません。"
}
Write-Host "[info] makensis: $MakeNsis"

# 3. Core 自己テスト
if (-not $SkipTests) {
    Write-Host "=== 1. AdsbRadar.Core 自己テスト ==="
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "dotnet コマンドが見つかりません。.NET 11 SDK をインストールしてください。"
    }
    dotnet run --project $TestProj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "コア自己テストが失敗しました" }
}

$TempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("adsbradar-installer-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $TempDir | Out-Null

try {
    # 4. アイコン準備
    Write-Host "=== 2. アプリアイコン (.ico) の準備 ==="
    if (-not [string]::IsNullOrWhiteSpace($IconPath)) {
        if (-not (Test-Path -LiteralPath $IconPath -PathType Leaf)) {
            throw "指定されたアイコンファイルが見つかりません: $IconPath"
        }
        $ResolvedIconPath = (Resolve-Path -LiteralPath $IconPath).Path
    }
    else {
        $ResolvedIconPath = Join-Path $TempDir "AdsbRadar.ico"
        & $BuildIconScript -OutputIco $ResolvedIconPath
    }

    # 5. unpackaged publish
    if (-not $SkipPublish) {
        Write-Host "=== 3. unpackaged publish ==="
        $publishParams = @{
            Version           = $Version
            Configuration     = $Configuration
            RuntimeIdentifier = $RuntimeIdentifier
            Platform          = $Platform
            OutputDir         = $PublishDir
            IconPath          = $ResolvedIconPath
            SkipTests         = $true
        }
        & $BuildUnpackagedScript @publishParams
    }

    $PublishDir = (Resolve-Path -LiteralPath $PublishDir).Path
    $ExePath = Join-Path $PublishDir "AdsbRadar.Windows.exe"
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "publish 出力に AdsbRadar.Windows.exe が見つかりません: $ExePath"
    }

    # 6. install-files.nsh / uninstall-files.nsh 生成（UTF-8 BOM、$ -> $$ エスケープ）
    Write-Host "=== 4. NSIS ファイル一覧の生成 ==="
    $InstallNsh = Join-Path $TempDir "install-files.nsh"
    $UninstallNsh = Join-Path $TempDir "uninstall-files.nsh"

    $allFiles = Get-ChildItem -LiteralPath $PublishDir -Recurse -File | Sort-Object FullName
    $allDirs = Get-ChildItem -LiteralPath $PublishDir -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending

    $installLines = New-Object System.Collections.Generic.List[string]
    $uninstallLines = New-Object System.Collections.Generic.List[string]

    $grouped = $allFiles | Group-Object {
        $parent = $_.Directory.FullName
        if ($parent.Length -le $PublishDir.Length) { "" }
        else { $parent.Substring($PublishDir.Length).TrimStart('\', '/') }
    } | Sort-Object Name

    foreach ($group in $grouped) {
        $relDir = $group.Name
        if ([string]::IsNullOrEmpty($relDir)) {
            $installLines.Add('SetOutPath "$INSTDIR"')
        }
        else {
            $escapedDir = ConvertTo-NsisEscapedPath $relDir
            $installLines.Add("SetOutPath `"`$INSTDIR\$escapedDir`"")
        }
        foreach ($file in $group.Group) {
            $escapedSrc = ConvertTo-NsisEscapedPath $file.FullName
            $installLines.Add("File `"$escapedSrc`"")
        }
    }

    foreach ($file in $allFiles) {
        $relPath = $file.FullName.Substring($PublishDir.Length).TrimStart('\', '/')
        $escapedRel = ConvertTo-NsisEscapedPath $relPath
        $uninstallLines.Add("Delete `"`$INSTDIR\$escapedRel`"")
    }
    foreach ($dir in $allDirs) {
        $relDir = $dir.FullName.Substring($PublishDir.Length).TrimStart('\', '/')
        $escapedRel = ConvertTo-NsisEscapedPath $relDir
        $uninstallLines.Add("RMDir `"`$INSTDIR\$escapedRel`"")
    }

    $utf8Bom = New-Object System.Text.UTF8Encoding($true)
    [System.IO.File]::WriteAllLines($InstallNsh, $installLines, $utf8Bom)
    [System.IO.File]::WriteAllLines($UninstallNsh, $uninstallLines, $utf8Bom)
    Write-Host "[gen]  対象ファイル数: $($allFiles.Count) / サブディレクトリ数: $($allDirs.Count)"

    # 7. makensis 実行
    $SetupName = "AdsbRadar-$Version-windows-$Arch-setup.exe"
    $SetupPath = Join-Path $OutputDir $SetupName
    $ShaName = "$SetupName.sha256"
    $ShaPath = Join-Path $OutputDir $ShaName

    if (Test-Path -LiteralPath $SetupPath) { Remove-Item -LiteralPath $SetupPath -Force }
    if (Test-Path -LiteralPath $ShaPath) { Remove-Item -LiteralPath $ShaPath -Force }

    Write-Host "=== 5. NSIS インストーラー生成: $SetupName ==="
    $nsisArgs = @(
        "/INPUTCHARSET", "UTF8",
        "/V3",
        "/DAPP_VERSION=$Version",
        "/DAPP_VERSION_NUMERIC=$NumericVersion",
        "/DPUBLISH_DIR=$PublishDir",
        "/DOUTPUT_FILE=$SetupPath",
        "/DAPP_ICON=$ResolvedIconPath",
        "/DINSTALL_FILES_NSH=$InstallNsh",
        "/DUNINSTALL_FILES_NSH=$UninstallNsh"
    )
    if (Test-Path -LiteralPath $LicenseFile -PathType Leaf) {
        $nsisArgs += "/DLICENSE_FILE=$LicenseFile"
    }
    $nsisArgs += $NsiScript

    & $MakeNsis @nsisArgs
    if ($LASTEXITCODE -ne 0) { throw "makensis によるインストーラー生成に失敗しました" }

    $setupInfo = Get-Item -LiteralPath $SetupPath
    if ($setupInfo.Length -le 0) { throw "生成されたインストーラーが空です: $SetupPath" }

    # 8. SHA-256 チェックサム算出・照合
    Write-Host "=== 6. SHA-256 チェックサムの生成・照合 ==="
    $hash = (Get-FileHash -LiteralPath $SetupPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($ShaPath, "$hash  $SetupName`n", $utf8NoBom)

    $verifyHash = (([System.IO.File]::ReadAllText($ShaPath, $utf8NoBom)).Trim() -split '\s+')[0].ToLowerInvariant()
    if ($verifyHash -ne $hash) {
        throw "SHA-256 チェックサムの照合に失敗しました。"
    }

    Write-Host "=== 完了 ==="
    Write-Host "インストーラー : $SetupPath ($($setupInfo.Length) bytes)"
    Write-Host "チェックサム   : $ShaPath"
    Write-Host "SHA-256        : $hash"
}
finally {
    if (Test-Path -LiteralPath $TempDir) {
        Remove-Item -LiteralPath $TempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
