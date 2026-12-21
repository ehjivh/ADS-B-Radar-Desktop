# アプリアイコン・アセット

正式アイコンの原画はリポジトリ直下の `assets/icon.svg`（1024×1024）であり、以下の PNG はその原画から生成して配置したものである。`.ico` はビルド生成物のためコミットしない。
ビルドスクリプト（`packaging/ensure-assets.ps1`）は既存ファイルを上書きせず、不足分を `assets/icon.svg` から生成する（第 1 手段: Node.js `@resvg/resvg-js`、第 2 手段: Python `resvg-py`。変換に失敗した場合のみ警告を表示してモノクロ・プレースホルダ PNG へフォールバックする）。

| ファイル名 | 推奨サイズ | 用途 |
|---|---|---|
| `StoreLogo.png` | 50×50 | Store・MSIX ロゴ |
| `LockScreenLogo.scale-200.png` | 48×48 | ロック画面アイコン |
| `Square44x44Logo.scale-200.png` | 88×88 | アプリ一覧・タスクバー |
| `Square44x44Logo.targetsize-24_altform-unplated.png` | 24×24 | タスクバー小サイズ（台紙なし） |
| `Square150x150Logo.scale-200.png` | 300×300 | 中タイル |
| `Wide310x150Logo.scale-200.png` | 620×300 | ワイドタイル |
| `SplashScreen.scale-200.png` | 1240×600 | スプラッシュ画面 |

`Square150x150Logo.scale-200.png` は `packaging/build-icon.ps1` が NSIS インストーラーおよび exe 埋め込み用 `.ico` を生成する際の既定原画としても利用されます。
