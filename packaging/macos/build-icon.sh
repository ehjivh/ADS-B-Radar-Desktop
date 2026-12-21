#!/usr/bin/env bash
# ADS-B Radar for Mac アイコン（AppIcon.icns）生成スクリプト
# macOS 上で sips と iconutil を使い、原画 PNG から 16〜1024px の .iconset を作成して .icns を生成する。
# 既定の原画 PNG（src/AdsbRadar.Mac/Assets/AppIcon.png）が存在しない場合は、
# 標準ライブラリの python3 で 1024x1024 モノクロ・レーダー風のプレースホルダ PNG を一時生成する。

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

DEFAULT_INPUT="$REPO_ROOT/src/AdsbRadar.Mac/Assets/AppIcon.png"
DEFAULT_OUTPUT="$REPO_ROOT/src/AdsbRadar.Mac/Assets/AppIcon.icns"

usage() {
    cat <<EOF
使い方: $(basename "$0") [入力PNG] [出力ICNS]

オプション:
  -h, --help  このヘルプを表示する

既定値:
  入力PNG : src/AdsbRadar.Mac/Assets/AppIcon.png
            （未配置の場合は 1024x1024 モノクロ・レーダー風のプレースホルダを一時生成）
  出力ICNS: src/AdsbRadar.Mac/Assets/AppIcon.icns
EOF
}

die() {
    echo "エラー: $*" >&2
    exit 1
}

if [ "$#" -gt 0 ]; then
    case "$1" in
        -h|--help)
            usage
            exit 0
            ;;
    esac
fi

if [ "$#" -gt 2 ]; then
    usage >&2
    die "引数が多すぎます。"
fi

USE_DEFAULT_INPUT=0
if [ "$#" -eq 0 ] || [ -z "${1:-}" ]; then
    INPUT_PNG="$DEFAULT_INPUT"
    USE_DEFAULT_INPUT=1
else
    INPUT_PNG="$1"
fi
OUTPUT_ICNS="${2:-$DEFAULT_OUTPUT}"

if [ "$(uname -s)" != "Darwin" ]; then
    die "このスクリプトは macOS 上でのみ実行できます（sips / iconutil が必要です）。"
fi

command -v sips >/dev/null 2>&1 || die "sips コマンドが見つかりません。macOS 標準環境で実行してください。"
command -v iconutil >/dev/null 2>&1 || die "iconutil コマンドが見つかりません。Xcode Command Line Tools 等を確認してください。"

TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/adsbradar-icon-XXXXXX")"
cleanup() {
    rm -rf "$TMP_DIR"
}
trap cleanup EXIT

generate_placeholder_png() {
    local dest="$1"
    command -v python3 >/dev/null 2>&1 || die "プレースホルダ生成に必要な python3 コマンドが見つかりません。"
    python3 - "$dest" <<'PY'
import math
import struct
import sys
import zlib

out_path = sys.argv[1]
size = 1024
cx = cy = size / 2.0
r_outer = size * 0.38
r_outer_w = size * 0.022
r_inner = size * 0.21
r_inner_w = size * 0.011
dot_r = size * 0.018

# 北東向き針路三角形（航空機イメージ）
tri = [
    (cx + r_outer * 0.44, cy - r_outer * 0.44),
    (cx - r_outer * 0.28, cy + r_outer * 0.02),
    (cx - r_outer * 0.02, cy + r_outer * 0.28),
]

def point_in_tri(px, py):
    (x1, y1), (x2, y2), (x3, y3) = tri
    d1 = (px - x2) * (y1 - y2) - (x1 - x2) * (py - y2)
    d2 = (px - x3) * (y2 - y3) - (x2 - x3) * (py - y3)
    d3 = (px - x1) * (y3 - y1) - (x3 - x1) * (py - y1)
    has_neg = (d1 < 0) or (d2 < 0) or (d3 < 0)
    has_pos = (d1 > 0) or (d2 > 0) or (d3 > 0)
    return not (has_neg and has_pos)

rows = bytearray()
for y in range(size):
    rows.append(0)  # PNG filter type 0 (None)
    dy = y - cy
    for x in range(size):
        dx = x - cx
        dist = math.hypot(dx, dy)
        gray = 255
        if abs(dist - r_inner) <= r_inner_w:
            gray = 140
        if abs(dist - r_outer) <= r_outer_w:
            gray = 0
        if dist <= dot_r:
            gray = 0
        # 十字の薄い方位線
        if dist <= r_outer and (abs(dx) <= 3 or abs(dy) <= 3):
            gray = min(gray, 180)
        if point_in_tri(x, y):
            gray = 0
        rows.extend((gray, gray, gray, 255))

def chunk(tag, data):
    return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
idat = zlib.compress(bytes(rows), level=6)
png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")

with open(out_path, "wb") as f:
    f.write(png)
PY
}

if [ ! -f "$INPUT_PNG" ]; then
    if [ "$USE_DEFAULT_INPUT" -eq 1 ]; then
        INPUT_PNG="$TMP_DIR/AppIcon-placeholder.png"
        echo "情報: 原画アイコンが未配置のため、1024x1024 モノクロ・レーダー風のプレースホルダ PNG を一時生成します。"
        generate_placeholder_png "$INPUT_PNG"
    else
        die "入力 PNG ファイルが見つかりません: $INPUT_PNG"
    fi
fi

WIDTH="$(sips -g pixelWidth "$INPUT_PNG" 2>/dev/null | awk '/pixelWidth:/ {print $2; exit}')"
HEIGHT="$(sips -g pixelHeight "$INPUT_PNG" 2>/dev/null | awk '/pixelHeight:/ {print $2; exit}')"

if [ -z "$WIDTH" ] || [ -z "$HEIGHT" ]; then
    die "入力 PNG の解像度を取得できませんでした: $INPUT_PNG"
fi

echo "原画アイコン: $INPUT_PNG (${WIDTH}x${HEIGHT})"

if [ "$WIDTH" -ne "$HEIGHT" ]; then
    echo "警告: 原画が正方形ではありません (${WIDTH}x${HEIGHT})。リサイズ時に縦横比が変わる可能性があります。" >&2
fi

if [ "$WIDTH" -lt 1024 ] || [ "$HEIGHT" -lt 1024 ]; then
    echo "注意: 原画解像度が 1024px 未満のため、icon_512x512@2x.png (1024x1024) への拡大時にわずかな画質劣化が生じる可能性があります。" >&2
fi

ICONSET_DIR="$TMP_DIR/AppIcon.iconset"
mkdir -p "$ICONSET_DIR"

generate_size() {
    local filename="$1"
    local px="$2"
    if ! sips -s format png -z "$px" "$px" "$INPUT_PNG" --out "$ICONSET_DIR/$filename" >/dev/null; then
        die "アイコンサイズの生成に失敗しました: $filename (${px}x${px})"
    fi
}

echo "iconset を生成中 (16〜1024px)..."
generate_size "icon_16x16.png" 16
generate_size "icon_16x16@2x.png" 32
generate_size "icon_32x32.png" 32
generate_size "icon_32x32@2x.png" 64
generate_size "icon_128x128.png" 128
generate_size "icon_128x128@2x.png" 256
generate_size "icon_256x256.png" 256
generate_size "icon_256x256@2x.png" 512
generate_size "icon_512x512.png" 512
generate_size "icon_512x512@2x.png" 1024

OUTPUT_DIR="$(dirname "$OUTPUT_ICNS")"
mkdir -p "$OUTPUT_DIR"

echo "icns を生成中: $OUTPUT_ICNS"
if ! iconutil -c icns "$ICONSET_DIR" -o "$OUTPUT_ICNS"; then
    die "iconutil による icns 生成に失敗しました: $OUTPUT_ICNS"
fi

if [ ! -s "$OUTPUT_ICNS" ]; then
    die "生成された icns ファイルが空、または存在しません: $OUTPUT_ICNS"
fi

echo "完了: $OUTPUT_ICNS"
