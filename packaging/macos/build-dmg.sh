#!/usr/bin/env bash
# ADS-B Radar for Mac DMG 生成・SHA-256 チェックサム出力スクリプト
# 既定で build-app.sh を呼び出して .app をビルド・署名したあと、DMG と .sha256 を生成する。

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

MAC_CSPROJ="$REPO_ROOT/src/AdsbRadar.Mac/AdsbRadar.Mac.csproj"
BUILD_APP_SCRIPT="$SCRIPT_DIR/build-app.sh"

VERSION="${ADSBRADAR_VERSION:-}"
BUILD_VERSION="${ADSBRADAR_BUILD_VERSION:-}"
CONFIGURATION="Release"
RID="osx-arm64"
OUTPUT_DIR="$REPO_ROOT/dist/macos"
SKIP_APP_BUILD=0
APP_PATH=""

usage() {
    cat <<EOF
使い方: $(basename "$0") [オプション]

既定では build-app.sh を実行して AdsbRadar.app を生成・ad-hoc 署名し、
その後に /Applications へのシンボリックリンクを含む DMG と .sha256 を生成します。

オプション:
  --version <ver>         表示バージョン（既定: ADSBRADAR_VERSION または csproj の <Version>）
  --build-version <ver>   ビルドバージョン（既定: ADSBRADAR_BUILD_VERSION または表示バージョンの数値部）
  --configuration <cfg>   ビルド構成（既定: Release）
  --rid <rid>             ランタイム識別子（既定: osx-arm64）
  --output-dir <dir>      出力ディレクトリ（既定: dist/macos）
  --skip-app-build        .app ビルドを省略し、既存の AdsbRadar.app から DMG を作成する
  --app-path <path>       --skip-app-build 時に使用する既存の AdsbRadar.app のパス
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
        --skip-app-build)
            SKIP_APP_BUILD=1
            shift
            ;;
        --app-path)
            [ "$#" -ge 2 ] || die "--app-path には値が必要です。"
            APP_PATH="$2"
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
    die "このスクリプトは macOS 上でのみ実行できます（hdiutil / shasum / codesign / ditto が必要です）。"
fi

command -v hdiutil >/dev/null 2>&1 || die "hdiutil コマンドが見つかりません。"
command -v shasum >/dev/null 2>&1 || die "shasum コマンドが見つかりません。"
command -v codesign >/dev/null 2>&1 || die "codesign コマンドが見つかりません。"
command -v ditto >/dev/null 2>&1 || die "ditto コマンドが見つかりません。"

[ -f "$MAC_CSPROJ" ] || die "プロジェクトファイルが見つかりません: $MAC_CSPROJ"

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

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

if [ "$SKIP_APP_BUILD" -eq 0 ]; then
    [ -f "$BUILD_APP_SCRIPT" ] || die "build-app.sh が見つかりません: $BUILD_APP_SCRIPT"
    if [ -n "$BUILD_VERSION" ]; then
        bash "$BUILD_APP_SCRIPT" \
            --version "$VERSION" \
            --build-version "$BUILD_VERSION" \
            --configuration "$CONFIGURATION" \
            --rid "$RID" \
            --output-dir "$OUTPUT_DIR"
    else
        bash "$BUILD_APP_SCRIPT" \
            --version "$VERSION" \
            --configuration "$CONFIGURATION" \
            --rid "$RID" \
            --output-dir "$OUTPUT_DIR"
    fi
    APP_PATH="$OUTPUT_DIR/AdsbRadar.app"
else
    if [ -z "$APP_PATH" ]; then
        APP_PATH="$OUTPUT_DIR/AdsbRadar.app"
    fi
fi

if [ ! -d "$APP_PATH" ]; then
    die "AdsbRadar.app が見つかりません: $APP_PATH"
fi
APP_PATH="$(cd "$APP_PATH" && pwd)"

echo "=== 署名の確認 ==="
if ! codesign --verify --deep --strict "$APP_PATH"; then
    die "対象アプリの署名検証に失敗しました: $APP_PATH"
fi

case "$RID" in
    osx-*)
        PLATFORM_SUFFIX="macos-${RID#osx-}"
        ;;
    *)
        PLATFORM_SUFFIX="$RID"
        ;;
esac

DMG_NAME="AdsbRadar-${VERSION}-${PLATFORM_SUFFIX}.dmg"
DMG_PATH="$OUTPUT_DIR/$DMG_NAME"
SHA_NAME="${DMG_NAME}.sha256"
SHA_PATH="$OUTPUT_DIR/$SHA_NAME"

TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/adsbradar-dmg-XXXXXX")"
cleanup() {
    rm -rf "$TMP_DIR"
}
trap cleanup EXIT

STAGE_DIR="$TMP_DIR/stage"
mkdir -p "$STAGE_DIR"

echo "=== DMG ステージング ==="
if ! ditto "$APP_PATH" "$STAGE_DIR/AdsbRadar.app"; then
    die "AdsbRadar.app のステージングコピーに失敗しました。"
fi
ln -s /Applications "$STAGE_DIR/Applications"

echo "=== DMG の生成: $DMG_NAME ==="
rm -f "$DMG_PATH" "$SHA_PATH"
if ! hdiutil create \
    -volname "ADS-B Radar ${VERSION}" \
    -srcfolder "$STAGE_DIR" \
    -ov \
    -format UDZO \
    -imagekey zlib-level=9 \
    "$DMG_PATH"; then
    die "hdiutil create による DMG 生成に失敗しました。"
fi

echo "=== DMG の検証 ==="
if ! hdiutil verify "$DMG_PATH"; then
    die "hdiutil verify による DMG 検証に失敗しました: $DMG_PATH"
fi

echo "=== SHA-256 チェックサムの生成・照合 ==="
(
    cd "$OUTPUT_DIR"
    shasum -a 256 "$DMG_NAME" > "$SHA_NAME"
    shasum -a 256 -c "$SHA_NAME"
)

echo "=== 完了 ==="
echo "DMG            : $DMG_PATH"
echo "チェックサム   : $SHA_PATH"
echo "SHA-256        : $(cat "$SHA_PATH")"
