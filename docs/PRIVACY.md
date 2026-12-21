# プライバシーポリシー（ADS-B Radar for Windows）

最終更新日：2026-12-21

## 1. 個人情報の収集と位置情報

- 本アプリは、利用者の氏名・メールアドレス・端末識別子・操作履歴を開発者または第三者へ送信しない。
- 本アプリは **OS の位置情報 API（GPS・Wi-Fi 測位等）を使用しない**。レーダーの中心座標は、組み込みプリセットまたは利用者が手入力した座標のみを使う。
- 航空機データの問い合わせ時は、指定座標を小数第 3 位（約 100 m 精度）へ丸めて送信し、正確な範囲への絞り込みはアプリ内で行う。

## 2. 外部通信先

本アプリが直接通信する外部サービスは以下のとおり。開発者が運営する中継サーバーは存在しない。

| 通信先 | 用途 | 送信する内容 | タイミング |
|---|---|---|---|
| 国土地理院 最適化ベクトルタイル（`cyberjapandata.gsi.go.jp`） | 背景地図タイル取得 | タイル座標（`z/x/y`）、`If-None-Match` | 設定画面で地図更新を実行したときのみ |
| adsb.fi Open Data（`opendata.adsb.fi`） | 周囲の航空機一覧 | 小数第 3 位に丸めた中心緯度・経度、取得半径 | レーダー画面・空港近傍推定の更新時 |
| adsbdb.com（`api.adsbdb.com`） | 推定経路照会 | コールサイン | 便詳細表示時・空港近傍推定表示時 |
| AirLabs（`airlabs.co`） | 空港発着時刻表 | IATA 空港コード、発着区分、利用者自身の API キー | キー登録済みかつ「AirLabs API を使う」ON 時のみ |
| OurAirports（`davidmegginson.github.io`） | 日本の空港・滑走路データ | なし（静的 CSV 取得） | 設定画面で「取得して更新」を押したときのみ |
| GitHub Releases（`api.github.com`） | 更新確認 | なし | exe 版で「アップデート確認」を押したときのみ |

## 3. API キーの保護

- AirLabs API キーは利用者が任意で設定するものであり、Windows の **DPAPI（`CurrentUser` スコープ）** で暗号化してローカルファイル（`secrets.dpapi`）に保存する。
- API キーは画面表示・診断ログ・設定バックアップ JSON のいずれにも含めない。
- 取得した経路・発着表データはメモリ内キャッシュ（経路 10 分、発着表 5 分）にのみ保持し、ディスク保存・再配布しない。

## 4. ローカル保存データと削除方法

保存先：
- インストーラー exe 版：`%LocalAppData%\AdsbRadarDesktop`
- MSIX 版：アプリの `LocalFolder`

保存内容：設定（`settings.json`）、空域プロファイル（`profiles.json`）、地図タイルキャッシュ（`tiles\`）、背景索引（`backgrounds\`）、空港データ（`airports_jp.json`）、暗号化済み API キー（`secrets.dpapi`）、診断ログ（`adsbradar.log`）。

削除方法：
- 設定画面のキャッシュ管理・API キー削除から個別に削除できる。
- 全データを削除する場合は、exe 版では上記フォルダを手動削除し、MSIX 版ではアプリをアンインストールする。

## 5. お問い合わせ

本ポリシーおよびアプリに関する問い合わせは、GitHub リポジトリ（`https://github.com/ehjivh/ADS-B-Radar-Desktop`）の Issues で受け付ける。
