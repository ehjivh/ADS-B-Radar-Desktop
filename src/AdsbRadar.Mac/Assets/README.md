# Mac 版アプリアイコン・アセット

正式アイコンの原画はリポジトリ直下の `assets/icon.svg`（1024×1024）であり、`AppIcon.png` はその原画から生成して配置したものである。`.icns` はビルド生成物のためコミットしない。

## 正式アイコンの配置手順

1. 正方形（推奨: **1024×1024 px**、透過または白背景）の PNG 原画を用意します。
2. ファイル名を `AppIcon.png` として、このディレクトリ（`src/AdsbRadar.Mac/Assets/AppIcon.png`）へ配置します。
3. macOS 上で `./packaging/macos/build-icon.sh`（または `./packaging/macos/build-app.sh` / `./packaging/macos/build-dmg.sh`）を実行すると、`sips` と `iconutil` を使って `AppIcon.icns` が生成されます。

## 未配置時の動作

`src/AdsbRadar.Mac/Assets/AppIcon.png` が存在しない状態で `packaging/macos/build-icon.sh` を実行した場合、macOS 標準の `python3`（標準ライブラリのみ）で 1024×1024 のモノクロ・レーダー風プレースホルダ PNG を一時ディレクトリへ自動生成し、そこから `.icns` を組み立てます。

正式な `AppIcon.png` を配置すれば、プレースホルダではなくその原画が優先して使われます。
