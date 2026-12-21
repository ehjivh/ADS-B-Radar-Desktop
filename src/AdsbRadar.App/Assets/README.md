# アプリアイコン・アセット

このディレクトリにはバイナリ画像（`.png` / `.ico`）をコミットしません。
ビルドスクリプト（`packaging/ensure-assets.ps1`）を実行すると、不足している以下のプレースホルダ PNG が自動生成されます。

正式なアイコンを配置した場合は、`ensure-assets.ps1` は既存ファイルを上書きせずそのまま使用します。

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
