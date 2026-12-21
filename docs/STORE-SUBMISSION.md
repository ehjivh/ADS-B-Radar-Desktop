# Microsoft Store 提出準備チェックリスト（ADS-B Radar）

## 1. アプリ名予約・Identity 置換

- Partner Center でアプリ名 **`ADS-B Radar`** の予約を試みる（取得できない場合は **`ADS-B Radar for Windows`** を候補とする）。
- `src/AdsbRadar.App/Package.appxmanifest` の以下プレースホルダを、Partner Center の「アプリ ID 管理」に表示される実値へ置き換える。**プレースホルダのままでは `build-store-package.ps1` がエラー停止する。**
  - `Identity/@Name`（現在 `PLACEHOLDER.AdsbRadar`）
  - `Identity/@Publisher`（現在 `CN=PLACEHOLDER-PUBLISHER`）
  - `Properties/PublisherDisplayName`（現在 `PLACEHOLDER`）
- バージョン規則：`Identity/@Version` は `メジャー.マイナー.パッチ.0` とし、Store 初回提出時はメジャー `1` 以上、4 桁目は必ず `0` に固定する（例：`1.0.0.0`）。

## 2. 宣言する機能（Capabilities）と説明

最小限の能力のみを宣言している。位置情報（`location`）およびピクチャライブラリ（`picturesLibrary`）は含めない。

- `internetClient`：航空機データ・地図タイル・推定経路・任意 API 取得のため。
- `rescap:runFullTrust`：WinUI 3 デスクトップアプリ実行のため（Partner Center 申請時に標準理由を記載）。

## 3. パッケージ生成（x64|ARM64 バンドル）

```powershell
.\packaging\build-store-package.ps1 -Platform "x64|ARM64"
```

- 出力：`dist-store\*.msixupload`（未署名。署名は Store 側で行う）と `.sha256`。
- 注：`.NET 11 SDK` 環境での単一プロジェクト MSIX 複数アーキテクチャバンドル（`x64|ARM64`）生成は未検証。CI またはローカル Windows で確認する。

## 4. Windows App Certification Kit（WACK）確認

- 生成したパッケージを Windows 実機上で WACK にかけ、マニフェスト・DLL・機能宣言・クラッシュ・パフォーマンス項目に不合格がないことを確認する。
- `.msixupload` 内または単体 MSIX ビルドを用いて起動・アンインストール確認を行う。

## 5. 外部データ利用条件の提出前再確認

Microsoft Store 配布前に、一次情報で以下の条件を確認し、`NOTICE.md` および `docs/SPEC-WINDOWS.md` の確認日欄を更新する。

- [ ] 国土地理院・最適化ベクトルタイル：出典表記・加工表示・キャッシュ保持条件
- [ ] adsb.fi Open Data：個人・非商用条件と無料 Store 配布の両立
- [ ] adsbdb.com：利用条件・レート制限・無料配布の両立
- [ ] AirLabs：個人利用条件と利用者キー入力型無料アプリの両立
- [ ] OurAirports：URL・CSV 列・パブリックドメイン表記

## 6. プライバシーポリシー・掲載素材・審査メモ

- [ ] `docs/PRIVACY.md` の公開 URL（GitHub Pages 等）を用意し Partner Center へ登録する。
- [ ] `src/AdsbRadar.App/Assets/` へ正式アイコン（プレースホルダではないもの）を配置し、Store 用スクリーンショットを用意する。
- [ ] Store 説明文へ「個人利用向け・商用および施設での公開展示不可」「航空管制・航法・安全判断への利用不可」「データセットは同梱せず利用者が取得」「AirLabs 発着表は利用者自身の API キーが必要（未設定時は近傍推定を表示）」を明記する。
- [ ] 審査メモ（Certification Notes）へ、API キー無しでもレーダー・便詳細・空港近傍推定が動作する旨と、初期状態では地図タイル未取得のため設定画面の「地図タイルの更新」から取得する手順を記載する。
