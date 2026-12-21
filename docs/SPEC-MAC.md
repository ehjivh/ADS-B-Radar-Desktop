# ADS-B Radar for Mac 仕様書

Mac 版は `AdsbRadar.Core` を Windows 版と共有し、UI・描画・OS 連携のみを新規実装する。画面構成、機能仕様、計算ロジック、データ形式、および非目的・決定事項（D-01〜D-05）は [SPEC-WINDOWS.md](SPEC-WINDOWS.md) を正本とし、本書には Mac 固有の差分のみ記す。

## 1. 技術構成と配布形態

| 項目 | 仕様 |
|---|---|
| 共通ロジック | `src/AdsbRadar.Core`（`net11.0`、Windows 版と共有） |
| Mac アプリ | `src/AdsbRadar.Mac`（Avalonia + Skia、.NET 11） |
| 対象環境 | Apple Silicon（`osx-arm64`）、macOS 13 以降 |
| 配布形態 | ad-hoc 署名 DMG（Gatekeeper 例外手順を配布文書へ明記） |
| 将来判断 | Developer ID 署名・公証、Intel（`osx-x64`）、Mac App Store 配布 |
| CI | Windows との統合手動実行ワークフローに Mac ジョブを含め、DMG と SHA-256 を生成 |

## 2. Windows 版との差分

| 項目 | Windows 版 | Mac 版 |
|---|---|---|
| UI・描画 | WinUI 3 + Win2D | Avalonia + Skia |
| 画面切替・更新 | `1`〜`4`、`F5` | `⌘1`〜`⌘4`（または `1`〜`4`）、`⌘R` |
| フルスクリーン | `F11` / `Esc` | `⌃⌘F` / `Esc` |
| 終了 | 閉じるボタンで確認 | `⌘Q` およびメニューバー「終了」 |
| メニューバー | なし | 「ADS-B Radar／表示／ウィンドウ／ヘルプ」を用意 |
| データ保存先 | アプリデータ配下（MSIX / exe 分岐） | `~/Library/Application Support/AdsbRadarDesktop/` 配下 |
| AirLabs API キー保存 | DPAPI | macOS キーチェーン（`/usr/bin/security` の generic password 経由、シェルは経由しない） |
| アップデート確認 | Store 版は Store 更新／exe は更新確認 | GitHub Releases の更新確認のみ行い、ダウンロード先を開く |

## 3. 互換性と共通ルール

- 設定・空域プロファイルの JSON エクスポート／インポート形式は Windows 版と共通とし、認証情報は含めない。
- `profiles.json` は Kindle 版（`adsbradar.koplugin`）と互換とする。
- テーマはライト／ダーク／自動（OS 連動、既定は自動）。
- 現在地取得（CoreLocation）は v0.1 には含めず、中心座標はプリセット・手入力のみとする。
- 空港データ（OurAirports）は設定画面からの明示操作で取得・抽出してキャッシュする方式を主経路とし、Kindle 版 `airports_jp.json` の手動インポートにも対応する。

## 4. 出典と利用条件

外部データ出典の利用条件および提出・公開前の再確認事項は [SPEC-WINDOWS.md](SPEC-WINDOWS.md#6-出典と利用条件提出前再確認欄) および [NOTICE.md](../NOTICE.md) と共通である。2026-12-21 に確認済みであり、条件明記のもとで公開する。
