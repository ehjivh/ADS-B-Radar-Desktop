# ADS-B Radar for Mac 配布手順書

本手順書は、ADS-B Radar for Mac の DMG パッケージ生成・検証・GitHub Releases 配布の手順をまとめたものである。

## 配布方針

- **対象環境**: Apple Silicon Mac（`osx-arm64`）、macOS 13（Ventura）以降
- **配布形態**: 自己完結型 `.app` バンドルと `/Applications` へのシンボリックリンクを含む DMG（利用者に .NET ランタイム導入を求めない）
- **署名方式**: Apple Developer Program 未加入のため **ad-hoc 署名**（`codesign --force --deep --sign -`）を行う。Developer ID 署名・公証・Mac App Store 配布は将来判断
- **配布先**: GitHub Releases（DMG と `.sha256` チェックサムファイルを添付）
- **タグ規則**: `mac-vX.Y.Z`（Windows 版タグ `win-vX.Y.Z` と区別する）
- **Bundle Identifier**: `com.github.ehjivh.adsbradar`（配布後は変更しない）

## 1. ローカル Mac での DMG 生成手順

### 前提

- Apple Silicon Mac（macOS 13 以降）
- .NET 11 SDK がインストールされていること
- macOS 標準ツール（`sips`、`iconutil`、`codesign`、`plutil`、`PlistBuddy`、`hdiutil`、`shasum`、`ditto`、`xattr`、`python3`）が使用できること

### コマンド

リポジトリルートで以下を実行する。

1. Core 自己テストを実行する:

```bash
dotnet run --project tests/AdsbRadar.Core.Tests/AdsbRadar.Core.Tests.csproj -c Release
```

2. `.app` 生成・ad-hoc 署名・DMG 生成・SHA-256 算出を一括実行する:

```bash
chmod +x packaging/macos/*.sh
./packaging/macos/build-dmg.sh
```

バージョンを明示指定する場合:

```bash
./packaging/macos/build-dmg.sh --version 0.1.0 --build-version 1
```

環境変数（`ADSBRADAR_VERSION` / `ADSBRADAR_BUILD_VERSION`）でも指定できる。省略時は `src/AdsbRadar.Mac/AdsbRadar.Mac.csproj` の `<Version>` が使われる。

個別に実行する場合:

```bash
# アイコン（AppIcon.icns）のみ生成
./packaging/macos/build-icon.sh

# .app バンドル生成・ad-hoc 署名のみ実行
./packaging/macos/build-app.sh --version 0.1.0

# 既存の AdsbRadar.app から DMG と .sha256 のみ生成
./packaging/macos/build-dmg.sh --skip-app-build --version 0.1.0
```

> **アイコン原画について**: リポジトリにはバイナリ画像（`.png` / `.icns`）を同梱していない。正式アイコンを使う場合は 1024×1024 px の PNG を `src/AdsbRadar.Mac/Assets/AppIcon.png` に配置する。未配置の場合は `build-icon.sh` が `python3`（標準ライブラリのみ）で 1024×1024 のモノクロ・レーダー風プレースホルダ PNG を一時生成して `.icns` を組み立てる。

### 生成物

`dist/macos/` 配下に以下が出力される。

- `AdsbRadar.app`（ad-hoc 署名済みアプリバンドル）
- `AdsbRadar-<version>-macos-arm64.dmg`
- `AdsbRadar-<version>-macos-arm64.dmg.sha256`

### 検証コマンド

```bash
# 1. Info.plist の整形式確認
plutil -lint dist/macos/AdsbRadar.app/Contents/Info.plist

# 2. 署名の検証
codesign --verify --deep --strict --verbose=2 dist/macos/AdsbRadar.app

# 3. DMG イメージの検証
hdiutil verify dist/macos/AdsbRadar-0.1.0-macos-arm64.dmg

# 4. SHA-256 チェックサムの照合
(cd dist/macos && shasum -a 256 -c AdsbRadar-0.1.0-macos-arm64.dmg.sha256)
```

## 2. GitHub Actions での生成手順

### ワークフロー案の手動配置

GitHub App の `workflows` 権限不足のため、ワークフロー案は `packaging/macos/macos-build.yml` および統合版の `packaging/release-build-all.yml` に置かれている。
管理者が手動で `.github/workflows/` へ配置（コピーしてコミット・プッシュ）すること。

```bash
cp packaging/macos/macos-build.yml .github/workflows/macos-build.yml
# Windows / Mac 統合版を使う場合:
cp packaging/release-build-all.yml .github/workflows/release-build-all.yml
```

### 実行と artifact 取得

これらのワークフローは**手動実行（`workflow_dispatch`）のみ**で、`push` / `pull_request` では実行されない。また、GitHub Releases への自動添付は行わない。

1. GitHub リポジトリの **Actions** タブを開く。
2. 左側一覧から **Build ADS-B Radar for Mac**（または統合版の **Build ADS-B Radar (Windows & Mac)**）を選択する。
3. **Run workflow** をクリックし、必要に応じて `version` / `build_version` を入力して実行する。
4. 完了後、サマリ画面下部の **Artifacts** から `AdsbRadar-macOS-arm64` をダウンロード・展開し、`.dmg` と `.sha256` を取得する。
5. 展開先ディレクトリでチェックサムが一致することを確認する:

```bash
shasum -a 256 -c AdsbRadar-<version>-macos-arm64.dmg.sha256
```

## 3. GitHub Releases への添付手順

1. リポジトリの **Releases** → **Draft a new release** を開く。
2. タグを `mac-v<version>`（例: `mac-v0.1.0`）として作成し、リリース対象ブランチを選択する。
3. タイトルに `ADS-B Radar for Mac v<version>` 等を入力する。
4. 取得・検証済みの以下 2 ファイルを添付する:
   - `AdsbRadar-<version>-macos-arm64.dmg`
   - `AdsbRadar-<version>-macos-arm64.dmg.sha256`
5. 下記テンプレートを参考にリリースノートを記入する。
6. 内容・対応 OS・チェックサム値を確認し、公開する。

### リリースノート記載テンプレート

````markdown
## 対応環境

- Apple Silicon Mac（arm64）
- macOS 13（Ventura）以降
- .NET ランタイムの事前導入は不要です（自己完結型）

## インストール方法

1. `AdsbRadar-<version>-macos-arm64.dmg` をダウンロードします。
2. 必要に応じて下のチェックサムでファイルが破損・改ざんされていないことを確認します。
3. DMG を開き、`AdsbRadar.app` を `Applications` フォルダへドラッグしてコピーします。

## 初回起動時の注意（Gatekeeper）

本アプリは Apple Developer Program 未加入の ad-hoc 署名で配布しているため、初回起動時に macOS の警告（「開発元が未確認」等）が表示されます。

以下の手順で起動を許可してください。

1. アプリを一度ダブルクリックして開こうとし、警告ダイアログを表示させて閉じます。
2. **「システム設定」→「プライバシーとセキュリティ」** を開きます。
3. セキュリティ欄に表示された ADS-B Radar の案内で **「このまま開く」** をクリックし、確認画面で開きます。

※ macOS Sequoia（macOS 15）以降では、右クリック（Control＋クリック）→「開く」で警告を回避する方法は使えません。上記「システム設定」からの手順を行ってください。

## SHA-256 チェックサム確認

ダウンロードした DMG と `.sha256` を同じフォルダに置き、ターミナルで次を実行してください。

```bash
shasum -a 256 -c AdsbRadar-<version>-macos-arm64.dmg.sha256
```

`AdsbRadar-<version>-macos-arm64.dmg: OK` と表示されれば一致しています。
````

## 4. Gatekeeper 手順に関する方針

- 公式手順として案内するのは、一度起動を試みて警告を出したうえで「システム設定 → プライバシーとセキュリティ → このまま開く」を押す手順のみとする。
- macOS Sequoia（macOS 15）以降では右クリック→「開く」が利用できない旨を必ず併記する。
- 検疫属性を除去する `xattr` コマンドは公式手順として記載しない。
