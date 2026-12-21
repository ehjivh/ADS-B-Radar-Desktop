# Microsoft Store 提出準備チェックリスト（ADS-B Radar）

## 1. アプリ名予約・Identity 置換

- Partner Center でアプリ名 **`ADS-B Radar`** の予約を試みる（取得できない場合は **`ADS-B Radar for Windows`** を候補とする）。
- `src/AdsbRadar.Windows/Package.appxmanifest` の以下プレースホルダを、Partner Center の「アプリ ID 管理」に表示される実値へ置き換える。**プレースホルダのままでは `build-store-package.ps1` がエラー停止する。**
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

2026-12-21 に一次情報で確認済みである（詳細は `NOTICE.md`）。無料配布（広告・課金なし）、データ同梱・再配布なし、各利用者の端末から直接取得、出典とリンク明示、個人・非商用のみ・施設での公開展示不可の条件明記で公開し、提供元への事前照会は行わない（2026-12-21 決定）。

- [x] 国土地理院・最適化ベクトルタイル：PDL1.0、出典と加工の明記
- [x] adsb.fi Open Data：個人・非商用のみ、出典と https://adsb.fi/ へのリンク、1回／秒まで（本アプリは10秒以上間隔）
- [x] adsbdb.com：路線データ（David Taylor / Jim Mason）は複製・出版・他DB組込不可。表示と10分メモリキャッシュのみ
- [x] AirLabs：無料プランは月1,000クエリ・個人利用。利用者自身のキー使用、保存・再配布なし
- [x] OurAirports：パブリックドメイン

Store 説明文へそのまま入れる条件文：

> 本アプリは個人・非商用利用向けです。商用利用および施設での公開展示には使用できません。表示は遅延・欠測・推定を含み、航空管制・航法・安全判断には使用できません。地図・航空機・路線・空港データは同梱しておらず、各出典（国土地理院 最適化ベクトルタイル、adsb.fi https://adsb.fi/ 、adsbdb.com、AirLabs、OurAirports）から利用者の端末で直接取得します。空港発着表には利用者自身の AirLabs API キーが必要です（未設定時は近傍航空機からの推定表示となります）。

## 6. プライバシーポリシー・掲載素材・審査メモ

- [ ] `docs/PRIVACY.md` の公開 URL（GitHub Pages 等）を用意し Partner Center へ登録する。
- [ ] `src/AdsbRadar.Windows/Assets/` へ正式アイコン（プレースホルダではないもの）を配置し、Store 用スクリーンショットを用意する。
- [ ] Store 説明文へ「個人利用向け・商用および施設での公開展示不可」「航空管制・航法・安全判断への利用不可」「データセットは同梱せず利用者が取得」「AirLabs 発着表は利用者自身の API キーが必要（未設定時は近傍推定を表示）」を明記する。
- [ ] 審査メモ（Certification Notes）へ、API キー無しでもレーダー・便詳細・空港近傍推定が動作する旨と、初期状態では地図タイル未取得のため設定画面の「地図タイルの更新」から取得する手順を記載する。
