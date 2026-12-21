# ADS-B Radar Desktop

任意の中心座標、または登録済みのプリセット空域を中心として、周囲の航空機をデスクトップのレーダー画面に表示するアプリである。Kindle ADS-B Radar（`adsbradar.koplugin` v1.2.5）のデスクトップ版として、共通ロジックを `AdsbRadar.Core`（.NET 11）で共有し、Windows（WinUI 3 + Win2D）と Mac（Avalonia + Skia）のネイティブ UI で提供する構成とする。

背景地図は国土地理院・最適化ベクトルタイルから取得・簡略化してローカルキャッシュし、航空機データは adsb.fi から取得する。

## 現在の実装状況

- **Phase 0 + Phase 1（Core・自己テスト・仕様）**：実装済み。
- **Phase 2（Windows 版 WinUI 3 + Win2D・パッケージング・ドキュメント）**：`src/AdsbRadar.Windows/`、`packaging/`、`docs/` に実装済み。ただし Linux 環境で作成したため、.NET 11 / WinUI 3 のビルド、自己テスト実行、Win2D 実機描画、外部 API 実通信、MSIX / NSIS / Store バンドル生成、ARM64 動作確認は **未検証** である。
- **Phase 3（Mac 版 Avalonia + Skia・パッケージング・統合 CI 案）**：`src/AdsbRadar.Mac/`、`packaging/macos/`、`packaging/release-build-all.yml` に実装済み。ただし Linux 環境で作成したため、.NET 11 / Avalonia 12.2.1 のビルド、自己テスト実行、macOS 実機描画・キーチェーン連携・外部 API 実通信・DMG 生成・ad-hoc 署名検証・CI 実行は **未検証** である。
- **CI ワークフロー配置**：GitHub App の `workflows` 権限不足のため、各ワークフロー案は `packaging/` 配下（`windows-build.yml`、`macos/macos-build.yml`、`release-build-all.yml`）に置いている。`.github/workflows/` への配置は管理者の手動作業とする。

## 画面と主な機能

画面は「レーダー」「便詳細」「空港発着」「設定」の 4 画面構成とする。

- **レーダー**：空域プロファイル（組み込み 8 件＋任意座標の登録・編集・複製・削除・既定設定）、航空図配色の地図塗り分け（海・陸地・海岸線・行政界・河川・鉄道破線・道路）と航空図風の空港・滑走路記号、破線・低不透明度の切りのよい距離リングとレンジ数値（北東 45 度軸）、外周外側の北表示、レンジ 10／30／50／100／200 km（選択レンジはアクセント色表示）、高度色塗りの航空機記号（飛行中は針路三角形＋速度ベクトル線、地上機は灰色四角、直近航跡点列）と半透明ピル枠の 3 段ラベル（コールサイン・高度・速度、衝突回避＋引き出し線）、選択中のマゼンタ二重枠と右ペイン概要、取得時刻・経過秒数、地図未取得時の案内、出典常設。クリックで選択、再クリック（またはダブルクリック）で便詳細を開く。
- **便詳細**：角丸 6px カードと 1px 区切り線の一覧、位置の桁切替（小数第 3 位／第 6 位）、昇降率とデータ鮮度の意味色表示、高度履歴スパークライン（欠測区間は線を引かない、連続区間の下側をアクセント色グラデーション塗り、縦軸は実データ範囲＋上下 10%／最小幅 1,000 ft 余白、枠外に最高・最低・現在高度）、adsbdb 推定経路（出発→到着の弧線図、照会中表示・中止・10 分メモリ内キャッシュ）、「経路を再照会」「テレメトリ更新」。
- **空港発着**：既定は KIX。空港一覧検索または IATA 直接入力で切り替える。AirLabs API キー設定時かつ利用 ON 時は発着表（実効時刻ソート、現在−10 分基準、異常時刻ガード ±6 時間、コードシェア集約既定 ON、状態・遅延の色チップ表示、30 分以上遅延の赤系反転バッジ、時刻併記、5 分キャッシュ、セッション内照会回数、自動更新は ON 時のみ 10 分ごと）を表示する。キー未設定または利用 OFF 時は adsb.fi 近傍推定（半径 30 km、到着・出発・地上チップ）へフォールバックし、注意色の帯で推定表示である旨と理由を明記する。
- **設定**：3 タブ（空域・表示／取得／地図・キャッシュ・情報）。プロファイル CRUD、テーマ（ライト航空図／ダーク夜間航空図／モノクロ／自動の 4 択）、ラベル最大数、地上機表示、単位（ft・kt／m・km/h）、地図レイヤー、取得間隔、AirLabs API キー登録（Windows は DPAPI、Mac はキーチェーン保護）と関連項目（字下げ表示）、地図更新（範囲選択・進捗・中止・ETag 差分）、キャッシュ管理（容量・削除・破損検証・上限 100 MB）、空港データ取得・インポート、設定・プロファイルの JSON エクスポート／インポート（API キー除外）、出典・利用条件、版・端末情報（Windows は MSIX / exe、Mac は .app / 直接実行を表示）、アップデート確認。

## デスクトップでの操作・保存方針

- ウィンドウサイズは可変とし、下部タブを維持する。数字キー `1`〜`4` で画面切替、`F5`（Mac は `⌘R`）で更新、Windows は `F11`（Mac は `⌃⌘F`）でフルスクリーン切替、`Esc` で解除する。
- テーマはライト（航空図）／ダーク（夜間図）／モノクロ（Kindle 版継承の白黒）／自動（OS 連動）の 4 択とし、既定は自動とする。配色値の正本は `AdsbRadar.Core` に置き、両 OS で一致させる。記号・文字・枠でも区別でき、色だけに頼らない設計を維持する。数値は等幅数字（tabular figures）、角丸は 6px 程度に統一する。
- 取得間隔は単一設定（既定 20 秒、10／15／20／30／60 秒）。
- AirLabs API キーは設定画面から入力し、Windows は DPAPI、Mac は macOS キーチェーン（`/usr/bin/security` 経由）で保護保存する。表示・ログ・バックアップには含めない。
- 空港データ（OurAirports）は設定画面からの明示操作で取得・抽出してキャッシュする方式を主経路とし、Kindle 版 `airports_jp.json` の手動インポートにも対応する。
- 設定と空域プロファイルは JSON でエクスポート／インポートでき（認証情報は除外）、`profiles.json` は Kindle 版と互換である。
- 現在地取得（位置情報 API）は含めず、中心座標はプリセットまたは手入力とする。

## リポジトリ構成

```text
ADS-B-Radar-Desktop/
├── AdsbRadar.sln
├── README.md
├── LICENSE
├── NOTICE.md
├── docs/
│   ├── SPEC-WINDOWS.md       # デスクトップ共通仕様の正本
│   ├── SPEC-MAC.md           # Mac 版差分仕様
│   ├── INSTALL.md            # Windows / Mac 導入・削除手順
│   ├── PRIVACY.md            # プライバシーポリシー
│   └── STORE-SUBMISSION.md   # Microsoft Store 提出準備
├── packaging/
│   ├── ensure-assets.ps1     # SVG からのロゴ PNG 生成・フォールバック（Windows）
│   ├── build-icon.ps1        # NSIS 互換 .ico 生成
│   ├── build-msix.ps1        # 自己署名 MSIX 生成
│   ├── build-store-package.ps1 # Store 用バンドル生成
│   ├── build-unpackaged.ps1  # unpackaged 自己完結 publish
│   ├── build-installer.ps1   # NSIS インストーラー生成
│   ├── installer/AdsbRadar.nsi
│   ├── windows-build.yml     # Windows CI ワークフロー案（.github/workflows/ 配置前）
│   ├── release-build-all.yml # Windows / Mac 統合 CI ワークフロー案（配置前）
│   ├── RELEASE-WINDOWS.md    # Windows ビルド・配布・実機確認手順
│   └── macos/
│       ├── build-icon.sh     # AppIcon.icns 生成（未配置時プレースホルダ生成）
│       ├── build-app.sh      # AdsbRadar.app 生成・ad-hoc 署名
│       ├── build-dmg.sh      # DMG・SHA-256 生成
│       ├── macos-build.yml   # Mac CI ワークフロー案（.github/workflows/ 配置前）
│       └── RELEASE-MAC.md    # Mac ビルド・配布・Gatekeeper 手順
├── src/
│   ├── AdsbRadar.Core/       # net11.0 共通ライブラリ（外部 NuGet なし）
│   ├── AdsbRadar.Windows/        # Windows 版 WinUI 3 + Win2D アプリ
│   └── AdsbRadar.Mac/        # Mac 版 Avalonia + Skia アプリ
├── tests/
│   └── AdsbRadar.Core.Tests/ # コンソール形式の自己テスト
└── tools/
    └── extract_airports.py   # OurAirports 空港・滑走路データ抽出
```

## ビルドとテスト

.NET 11 SDK が必要である（Windows アプリのビルドは Windows 環境 + Windows SDK、Mac アプリのビルド・DMG 生成は Apple Silicon macOS 環境が必要）。

```sh
dotnet build AdsbRadar.sln
dotnet run --project tests/AdsbRadar.Core.Tests
```

自己テストは外部テストフレームワークに依存せず、全件成功で終了コード `0`、1 件でも失敗すると非ゼロで終了する。テストはモック通信とコード内生成フィクスチャのみを使用し、実通信は行わない。

パッケージング（MSIX / Store バンドル / NSIS インストーラー / Mac DMG）および導入・配布手順は以下を参照すること。

- [docs/INSTALL.md](docs/INSTALL.md)
- [packaging/RELEASE-WINDOWS.md](packaging/RELEASE-WINDOWS.md)
- [packaging/macos/RELEASE-MAC.md](packaging/macos/RELEASE-MAC.md)
- [docs/PRIVACY.md](docs/PRIVACY.md)
- [docs/STORE-SUBMISSION.md](docs/STORE-SUBMISSION.md)

## 空港データ抽出スクリプト

PC 側で OurAirports の CSV から日本国内の空港・滑走路 JSON を生成する場合は、次を実行する。

```sh
python3 tools/extract_airports.py
```

生成した `airports_jp.json` はリポジトリへコミットしないこと（`.gitignore` 対象）。

## データ出典と制限事項

このリポジトリに含まれるのはコードとドキュメントのみであり、地図タイル、航空機データ、路線データ、空港データセット、API キー、証明書・秘密鍵、バイナリアイコン画像は同梱しない。各出典の条件と 2026-12-21 の確認記録は [NOTICE.md](NOTICE.md) にまとめている。

- 個人利用向けである。商用利用および施設での公開展示には使用しない。
- 表示はスナップショット更新であり、遅延・欠測・推定を含むため、航空管制・航法・安全判断には使用しない。
- ISS 表示、降水ナウキャスト、天体オーバーレイは含めない。
- 地図タイルは国土地理院タイルの範囲内でのみ生成できる。範囲外の座標では距離リングと航空機のみを表示する。

## ライセンス

MIT License。[LICENSE](LICENSE) を参照すること。ライセンスの対象はコードとドキュメントのみであり、各データ出典にはそれぞれの条件が適用される。
