#!/usr/bin/env bash
# ADS-B Radar for Mac .app バンドル生成・ad-hoc 署名スクリプト
# 自己完結型 osx-arm64 で dotnet publish し、AdsbRadar.app を組み立てて ad-hoc 署名・検証する。

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

MAC_PROJECT_DIR="$REPO_ROOT/src/AdsbRadar.Mac"
MAC_CSPROJ="$MAC_PROJECT_DIR/AdsbRadar.Mac.csproj"
INFO_PLIST_SRC="$MAC_PROJECT_DIR/Info.plist"
ICON_SRC="$MAC_PROJECT_DIR/Assets/AppIcon.png"
BUILD_ICON_SCRIPT="$SCRIPT_DIR/build-icon.sh"
PLIST_BUDDY="/usr/libexec/PlistBuddy"

VERSION="${ADSBRADAR_VERSION:-}"
BUILD_VERSION="${ADSBRADAR_BUILD_VERSION:-}"
CONFIGURATION="Release"
RID="osx-arm64"
OUTPUT_DIR="$REPO_ROOT/dist/macos"

usage() {
    cat <<EOF
使い方: $(basename "$0") [オプション]

オプション:
  --version <ver>         表示バージョン（CFBundleShortVersionString）。
                          省略時は環境変数 ADSBRADAR_VERSION、次に csproj の <Version> を使用。
  --build-version <ver>   ビルドバージョン（CFBundleVersion）。
                          省略時は環境変数 ADSBRADAR_BUILD_VERSION、次に表示バージョンの数値部を使用。
  --configuration <cfg>   ビルド構成（既定: Release）
  --rid <rid>             ランタイム識別子（既定: osx-arm64）
  --output-dir <dir>      出力ディレクトリ（既定: dist/macos）
  -h, --help              このヘルプを表示する
EOF
}

die() {
    echo "エラー: $*" >&2
    exit 1
}

read_csproj_version() {
    sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' "$MAC_CSPROJ" | head -n 1 | tr -d '[:space:]'
}

set_plist_string() {
    local plist_path="$1"
    local key="$2"
    local value="$3"
    if ! "$PLIST_BUDDY" -c "Set :${key} ${value}" "$plist_path" >/dev/null 2>&1; then
        if ! "$PLIST_BUDDY" -c "Add :${key} string ${value}" "$plist_path" >/dev/null; then
            die "Info.plist へのキー書き込みに失敗しました: $key"
        fi
    fi
}

while [ "$#" -gt 0 ]; do
    case "$1" in
        --version)
            [ "$#" -ge 2 ] || die "--version には値が必要です。"
            VERSION="$2"
            shift 2
            ;;
        --build-version)
            [ "$#" -ge 2 ] || die "--build-version には値が必要です。"
            BUILD_VERSION="$2"
            shift 2
            ;;
        --configuration)
            [ "$#" -ge 2 ] || die "--configuration には値が必要です。"
            CONFIGURATION="$2"
            shift 2
            ;;
        --rid)
            [ "$#" -ge 2 ] || die "--rid には値が必要です。"
            RID="$2"
            shift 2
            ;;
        --output-dir)
            [ "$#" -ge 2 ] || die "--output-dir には値が必要です。"
            OUTPUT_DIR="$2"
            shift 2
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            usage >&2
            die "不明なオプションです: $1"
            ;;
    esac
done

if [ "$(uname -s)" != "Darwin" ]; then
    die "このスクリプトは macOS 上でのみ実行できます（codesign / plutil / sips / iconutil 等が必要です）。"
fi

command -v dotnet >/dev/null 2>&1 || die "dotnet コマンドが見つかりません。.NET 11 SDK をインストールしてください。"
command -v codesign >/dev/null 2>&1 || die "codesign コマンドが見つかりません。Xcode Command Line Tools を確認してください。"
command -v plutil >/dev/null 2>&1 || die "plutil コマンドが見つかりません。"
command -v sips >/dev/null 2>&1 || die "sips コマンドが見つかりません。"
command -v iconutil >/dev/null 2>&1 || die "iconutil コマンドが見つかりません。"
command -v xattr >/dev/null 2>&1 || die "xattr コマンドが見つかりません。"
[ -x "$PLIST_BUDDY" ] || die "PlistBuddy が見つかりません: $PLIST_BUDDY"

[ -f "$MAC_CSPROJ" ] || die "プロジェクトファイルが見つかりません: $MAC_CSPROJ"
[ -f "$INFO_PLIST_SRC" ] || die "Info.plist が見つかりません: $INFO_PLIST_SRC"
[ -f "$BUILD_ICON_SCRIPT" ] || die "アイコン生成スクリプトが見つかりません: $BUILD_ICON_SCRIPT"

if [ -z "$VERSION" ]; then
    VERSION="$(read_csproj_version)"
fi
VERSION="${VERSION#v}"

if [ -z "$VERSION" ]; then
    die "バージョンを決定できませんでした。--version、ADSBRADAR_VERSION、または AdsbRadar.Mac.csproj の <Version> を設定してください。"
fi

if ! printf '%s' "$VERSION" | grep -Eq '^[0-9]+(\.[0-9]+){1,2}(-[0-9A-Za-z.-]+)?$'; then
    die "バージョン形式が不正です: $VERSION（例: 0.1.0, 1.0.0-beta.1）"
fi

if [ -z "$BUILD_VERSION" ]; then
    BUILD_VERSION="${VERSION%%-*}"
fi

if ! printf '%s' "$BUILD_VERSION" | grep -Eq '^[0-9]+(\.[0-9]+){0,2}$'; then
    die "ビルドバージョン形式が不正です: $BUILD_VERSION（数値とドットのみで指定してください。例: 0.1.0 または 1）"
fi

case "$CONFIGURATION" in
    Release|Debug)
        ;;
    *)
        die "構成が不正です: $CONFIGURATION（Release または Debug を指定してください）"
        ;;
esac

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/adsbradar-publish-XXXXXX")"
cleanup() {
    rm -rf "$TMP_DIR"
}
trap cleanup EXIT

PUBLISH_DIR="$TMP_DIR/publish"
APP_DIR="$OUTPUT_DIR/AdsbRadar.app"
CONTENTS_DIR="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

echo "=== 1. dotnet publish ($CONFIGURATION / $RID / v$VERSION) ==="
if ! dotnet publish "$MAC_CSPROJ" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained true \
    -p:Version="$VERSION" \
    -o "$PUBLISH_DIR"; then
    die "dotnet publish に失敗しました。"
fi

[ -f "$PUBLISH_DIR/AdsbRadar.Mac" ] || die "publish 出力に実行ファイル AdsbRadar.Mac が見つかりません: $PUBLISH_DIR"

echo "=== 2. AdsbRadar.app バンドルの組み立て ==="
rm -rf "$APP_DIR"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"

cp -R "$PUBLISH_DIR"/. "$MACOS_DIR/"
# CopyToOutputDirectory で MacOS/ に混入する Info.plist は Contents/Info.plist 側を正本とするため除去する
rm -f "$MACOS_DIR/Info.plist"
chmod +x "$MACOS_DIR/AdsbRadar.Mac"

printf 'APPL????' > "$CONTENTS_DIR/PkgInfo"

echo "=== 3. アプリアイコン (AppIcon.icns) の生成 ==="
if [ -f "$ICON_SRC" ]; then
    ICON_ARG="$ICON_SRC"
else
    ICON_ARG=""
fi
if ! bash "$BUILD_ICON_SCRIPT" "$ICON_ARG" "$RESOURCES_DIR/AppIcon.icns"; then
    die "AppIcon.icns の生成に失敗しました。"
fi

echo "=== 4. Info.plist の配置とバージョン反映 ==="
cp "$INFO_PLIST_SRC" "$CONTENTS_DIR/Info.plist"
set_plist_string "$CONTENTS_DIR/Info.plist" "CFBundleShortVersionString" "$VERSION"
set_plist_string "$CONTENTS_DIR/Info.plist" "CFBundleVersion" "$BUILD_VERSION"

if ! plutil -lint "$CONTENTS_DIR/Info.plist"; then
    die "Info.plist の整形式チェックに失敗しました。"
fi

echo "=== 5. ad-hoc 署名と検証 ==="
# ビルド成果物に付着した Finder 情報や resource fork 起因の codesign 失敗を防ぐため、署名前に清掃する
xattr -cr "$APP_DIR"

if ! codesign --force --deep --sign - "$APP_DIR"; then
    die "codesign による ad-hoc 署名に失敗しました。"
fi

if ! codesign --verify --deep --strict --verbose=2 "$APP_DIR"; then
    die "codesign による署名検証に失敗しました。"
fi

echo "=== 完了 ==="
echo "アプリバンドル : $APP_DIR"
echo "バージョン     : $VERSION (CFBundleVersion: $BUILD_VERSION)"
echo "構成 / RID     : $CONFIGURATION / $RID"
echo "署名           : ad-hoc 署名済み（codesign --verify 合格）"
