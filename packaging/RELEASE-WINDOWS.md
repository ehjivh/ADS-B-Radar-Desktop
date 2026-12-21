# Windows 版ビルド・配布手順

## ローカルビルド

前提：Windows 10/11、.NET 11 SDK、Windows SDK。NSIS インストーラー作成時は NSIS 3（`makensis.exe`）。

```powershell
# 自己テスト
dotnet run --project tests\AdsbRadar.Core.Tests\AdsbRadar.Core.Tests.csproj -c Release

# unpackaged 自己完結 + NSIS インストーラー exe（x64）
.\packaging\build-installer.ps1 -Platform x64 -RuntimeIdentifier win-x64

# 自己署名 MSIX（実機 sideload 検証用）
.\packaging\build-msix.ps1 -Platform x64 -CreateSelfSignedCert

# Microsoft Store 提出用バンドル（x64|ARM64、実提出前に Package.appxmanifest の PLACEHOLDER を置換）
.\packaging\build-store-package.ps1 -Platform "x64|ARM64"
```

## CI ワークフロー案の配置と実行

`packaging/windows-build.yml` を `.github/workflows/windows-build.yml` へ手動配置すると、GitHub Actions の Actions タブから手動実行（`workflow_dispatch`）できる。

- `build_store_package` を `false`（既定）で実行すると、x64 / ARM64 の `setup.exe` と `.sha256` のみを生成する。
- `build_store_package` を `true` にしたときだけ、Store 用バンドル（`.msixupload`）と `.sha256` も生成する。
- 自動リリース作成は行わない。artifact を確認のうえ手動で GitHub Releases へ添付する。

## Windows 実機確認チェックリスト

1. インストール・アンインストール（ユーザー単位、管理者権限不要）
2. 起動・ウィンドウリサイズ・F11 フルスクリーン・Esc 解除・数字キー 1〜4・F5 更新
3. ライト／ダーク／自動（OS 連動）テーマ切替とモノクロ高コントラスト視認性
4. レーダー：空域切替、レンジ 10/30/50/100/200 km 切替と反転表示、クリック選択・再クリックで便詳細
5. 地図タイル更新（国土地理院）：進捗表示、中止、ETag 差分、100 MB 上限と破損検証
6. 空港データ取得（OurAirports）および JSON 手動インポート、10 km 滑走路表示
7. 便詳細：位置 3/6 桁切替、高度履歴スパークライン（欠測区間）、adsbdb 推定経路と中止
8. 空港発着：AirLabs キー未設定時の近傍推定フォールバック、キー設定時の発着表・30分遅延反転バッジ・コードシェア集約
9. AirLabs キーが DPAPI 保存され、画面・ログ・エクスポートに含まれないこと
10. 設定・プロファイル JSON のエクスポート／インポート（Kindle 版 `profiles.json` 互換確認）
11. MSIX 版の起動・データ保存先分岐・アップデート確認メッセージ
12. ARM64 実機（所持環境がある場合）での起動と描画
