# ADS-B Radar Desktop インストール・アンインストール手順

## Windows 版

### 動作環境

- Windows 10 バージョン 1809（ビルド 17763）以降、または Windows 11
- 対応アーキテクチャ：`x64` / `ARM64`
- 外部データ取得のためインターネット接続が必要

## 配布形態の比較

| 形態 | インストール権限 | 署名・警告 | 自動更新 | アンインストール時のユーザーデータ |
|---|---|---|---|---|
| インストーラー exe（NSIS） | ユーザー単位（管理者不要） | 未署名のため SmartScreen 警告あり | なし（アプリ内で更新確認のみ） | 保持される（`%LocalAppData%\AdsbRadarDesktop`） |
| 自己署名 MSIX（検証用） | 証明書の信頼登録に管理者権限が必要 | 事前信頼登録なしでは導入不可 | なし | Windows の仕様により削除される場合がある |
| Microsoft Store（将来公開） | 管理者不要 | Store 署名済み | Store 自動更新 | Windows の仕様により削除される |

## インストーラー exe（NSIS）の導入

1. GitHub Releases から対応するアーキテクチャの `AdsbRadar-<version>-windows-<arch>-setup.exe` と同名の `.sha256` をダウンロードする。
2. PowerShell で SHA-256 を検証する（必要に応じて）：
   ```powershell
   Get-FileHash .\AdsbRadar-0.1.0-windows-x64-setup.exe -Algorithm SHA256
   Get-Content  .\AdsbRadar-0.1.0-windows-x64-setup.exe.sha256
   ```
3. `setup.exe` を実行する。未署名バイナリのため Microsoft Defender SmartScreen の「Windows によって PC が保護されました」が表示された場合は、配布元を確認したうえで「詳細情報」→「実行」を押す。
4. 既定では `%LocalAppData%\Programs\AdsbRadar` へユーザー単位でインストールされる。

### アンインストール（exe 版）

Windows の「設定」→「アプリ」→「インストールされているアプリ」から「ADS-B Radar」を選んでアンインストールする。設定・空域プロファイル・キャッシュ・暗号化保存された API キーは `%LocalAppData%\AdsbRadarDesktop` に保持される。完全削除する場合は、アンインストール後に同フォルダを手動削除する。

## MSIX 版の導入（自己署名・検証用）

1. 配布元から `.msix` と公開鍵証明書 `.cer` を取得する。
2. 証明書（`.cer`）の Subject が `Package.appxmanifest` の `Identity/@Publisher` と一致していることを確認する。
3. 管理者 PowerShell で信頼されたルート証明機関へ登録する（実機検証用途に限定）：
   ```powershell
   Import-Certificate -FilePath .\AdsbRadarWindows.cer -CertStoreLocation Cert:\LocalMachine\Root
   Add-AppxPackage -Path .\AdsbRadar.Windows_0.1.0.0_x64.msix
   ```
4. 検証終了後は、アプリをアンインストールしたうえで登録した証明書も「証明書の管理」から削除すること。

### アンインストール（MSIX 版）

スタートメニューまたは「設定」→「アプリ」→「インストールされているアプリ」からアンインストールする。MSIX パッケージ領域の `LocalFolder` は通常削除されるため、必要な設定・プロファイルは事前に設定画面から JSON エクスポートしておくこと。

## Mac 版

### 動作環境

- Apple Silicon Mac（`arm64`）
- macOS 13（Ventura）以降
- .NET ランタイムの事前導入は不要（自己完結型アプリバンドル）
- 外部データ取得のためインターネット接続が必要

### DMG 版の導入

1. GitHub Releases から `AdsbRadar-<version>-macos-arm64.dmg` と同名の `.sha256` をダウンロードし、同じフォルダに置く。
2. ターミナルで SHA-256 チェックサムを検証する（必要に応じて）：
   ```sh
   shasum -a 256 -c AdsbRadar-0.1.0-macos-arm64.dmg.sha256
   ```
   `AdsbRadar-0.1.0-macos-arm64.dmg: OK` と表示されれば一致している。
3. DMG を開き、`AdsbRadar.app` を `Applications`（アプリケーション）フォルダへドラッグしてコピーする。

### 初回起動時の注意（Gatekeeper）

Mac 版は Apple Developer Program 未加入のため ad-hoc 署名で配布している。初回起動時に macOS の警告（「開発元が未確認」等）が表示された場合は、以下の手順で起動を許可する。

1. `AdsbRadar.app` を一度ダブルクリックして起動を試み、警告ダイアログを表示させて閉じる。
2. **「システム設定」→「プライバシーとセキュリティ」** を開く。
3. セキュリティ欄に表示された ADS-B Radar の案内で **「このまま開く」** をクリックし、確認画面で開く。

※ macOS Sequoia（macOS 15）以降では、右クリック（Control＋クリック）→「開く」で警告を回避する方法は使えない。必ず上記「システム設定」からの手順を行うこと。

### アンインストール（Mac 版）

1. アプリを終了したうえで、`/Applications/AdsbRadar.app` をゴミ箱へ移動する。
2. 設定・空域プロファイル・地図タイルキャッシュ・ログは `~/Library/Application Support/AdsbRadarDesktop/` に保持される。完全に削除する場合は同フォルダを手動で削除する。
3. AirLabs API キーを保存している場合は、設定画面の「取得」タブから削除するか、「キーチェーンアクセス」でサービス名 `com.github.ehjivh.adsbradar`（アカウント `airlabs_api_key`）の項目を削除する。

## 注意

- 本アプリは個人利用向けであり、商用利用および施設での公開展示には使用しないこと。
- 地図タイル・航空機データ・路線データ・空港データセットはインストーラーに同梱しない。起動後に利用者の明示操作または定期取得で各出典から直接取得する。
