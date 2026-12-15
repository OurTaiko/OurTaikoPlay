# OurTaikoPlay

> [!NOTE]
> TJADBのDiscordで、このプロジェクトを公式の『太鼓の達人』シリーズの単なる「海賊版」模倣品だと主張している人を見かけました。その理屈でいくと、世の中に存在する『太鼓の達人』シミュレーターの中で、「模倣品」や「海賊版」と見なされないものは果たして一つでもあるのでしょうか？その発言は、OpenTaiko、YataiDON、TaikoUnityといったオープンソースのプロジェクトから、TaikoNautsやTNDEのようなクローズドソースのものまで、現存するすべての『太鼓の達人』シミュレーターをまとめて貶めることになります。もしそれほどまでに「海賊版」を問題視するのであれば、いっそゲームセンターへ行けばよいのではないでしょうか？わざわざスマホやPCに何かをダウンロードしてインストールする必要など、どこにあるのでしょうか？そもそも、ゲームセンターには公式のライセンスを受けた筐体がたくさんあるはずですよね？

[![Release](https://img.shields.io/github/v/release/OurTaiko/OurTaikoPlay?label=release)](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

[简体中文](README.md) · [English](README.en.md) · **日本語**

OurTaikoPlay は [OurTaiko](https://net.ourtaiko.org) コミュニティの太鼓ゲームクライアントで、Windows、macOS、Linux、Android、iPhone／iPad に対応しています。手元の `.tja` 譜面と、コミュニティがオンライン曲庫に投稿した譜面をあそべます。ログインすると成績がサイトに同期され、オンラインでいっしょに演奏できます。

## ダウンロード

- Windows と macOS は [RhythmHub ランチャー](https://rhythmhub.sparkbarry.com/) でのインストールがおすすめです。ゲームを自動で更新します。
- パッケージは Releases にあります：[最新の正式版](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)、または最新の変更が入っていて不安定なこともある [nightly](https://github.com/OurTaiko/OurTaikoPlay/releases/tag/nightly)。
- iPhone／iPad は TestFlight でインストールします。入口は[ダウンロードページ](https://www.ourtaiko.org/play/#download)にあります。

| プラットフォーム | ファイル | インストール |
| --- | --- | --- |
| Windows（x64） | `OurTaikoPlay-<バージョン>-Windows-x64.zip` | 書き込みできるフォルダーに展開し（`Program Files` は避ける）、`OurTaikoPlay.exe` を実行 |
| macOS | `OurTaikoPlay-<バージョン>-macOS-universal.zip` | 展開した `OurTaikoPlay.app` を開く。ブロックされたら[よくある質問](#よくある質問)へ |
| Linux（x64） | `OurTaikoPlay-<バージョン>-Linux-x64.tar.gz` | 書き込みできるフォルダーに展開し、`OurTaikoPlay` を実行 |
| Android（ARM64） | `OurTaikoPlay-<バージョン>-Android-arm64.apk` | ダウンロードしてインストール |

アップデートは新しいゲームファイルで上書きするだけです。Windows・Linux・macOS では曲・成績・設定がゲームファイルと同じ場所にあるので、ゲームフォルダーを上書き・削除する前に `Songs/`、`Skins/` とセーブファイルをバックアップしてください。

## モード

| モード | 内容 |
| --- | --- |
| 演奏ゲーム | 好きな曲をあそべます。選曲中に 2 人目が太鼓をたたくと参加できます |
| 段位道場 | 課題曲（最大 3 曲）を続けて演奏し、課題を達成すると段位認定 |
| 練習モード | 開始小節・速度・分岐を選んで練習できます |
| ゴーストバトル | ほかのプレイヤーの演奏記録と同じ譜面で対決します |
| マルチ演奏 | 最大 5 人で同じ曲を演奏。アカウントが必要です |
| ストーリー | あそぶほど進む物語 |

スコアのルールは [Documentation/Scoring.md](Documentation/Scoring.md)（中国語）を参照してください。

## 操作方法

| 場面 | 操作 | 初期キー |
| --- | --- | --- |
| 演奏 | 左／右 ドン | `F` / `J` |
| 演奏 | 左／右 カッ | `D` / `K` |
| 選曲・メニュー | 左右移動 | `D` / `K` または `←` / `→` |
| 選曲・メニュー | 決定 | `F` / `J` または `Enter` |
| メニュー | 戻る | `Esc` |
| 演奏 | 一時停止／再開 | `Space` または `Esc` |
| 演奏 | やり直し | `F1` |
| Windows | 全画面切り替え | `Alt` + `Enter` |

キーは「ゲーム設定 → キー設定」で変更でき、1P・2P・メニューにそれぞれ設定があります。太鼓コントローラー、マウス、画面のタッチ太鼓にも対応しています。おにと裏おにの両方がある曲は、おにの難易度カードで右を 10 回続けて入力すると切り替わります。

## アカウントとマルチ演奏

ログインしなくても、ゲストとしてローカル曲とオンライン曲をあそべます。OurTaiko アカウントでログインすると、オンライン曲の成績が [net.ourtaiko.org](https://net.ourtaiko.org) に同期され、マルチ演奏もあそべます。ログインは太鼓をたたいて参加するときに行い、このデバイスのブラウザーかスマートフォンの QR コード読み取りで確認します。

マルチ演奏では、公開ルームに入る、プライベートルームを作って 5 けたのルーム番号を友だちに伝える、ルーム番号で参加する、のいずれかを選びます。全員がオンライン曲庫から 1 曲ずつ選び、抽選で演奏する曲が決まります。

[net.ourtaiko.org](https://net.ourtaiko.org) では[譜面の投稿](https://net.ourtaiko.org/upload)、Web 版の[譜面エディター](https://net.ourtaiko.org/edit)での譜面作り、[段位コース](https://net.ourtaiko.org/dans)の閲覧と作成ができます。

## 楽曲とデータ

- **オンライン曲**：選ぶと自動でダウンロードされ、`cache/` に保存されます。一度あそんだ曲はサーバーにつながらないときも演奏できます。
- **ローカル楽曲**：`.tja` 譜面と音源を `Songs/`（初回起動時に作成）に置きます。`box.def` によるフォルダー分類に対応しています。
- **スキンパック**：`Skins/` の下のフォルダーに置き、「ゲーム設定」で選ぶと次回の起動から反映されます。[Documentation/SkinPacks.md](Documentation/SkinPacks.md)（中国語）を参照。

| プラットフォーム | データフォルダー |
| --- | --- |
| Windows / Linux | ゲームの実行ファイルと同じフォルダー（書き込みできないときはシステムのアプリデータフォルダー） |
| macOS | `OurTaikoPlay.app` の中（右クリック →「パッケージの内容を表示」） |
| iPhone／iPad | 「ファイル」App →「この iPhone／iPad 内」→ OurTaikoPlay |
| Android | `Android/data/` の下のこのゲームのフォルダー |

`settings.json` はシステム設定、`player.json` はプレイヤー情報、`scores.sqlite3` はローカル成績とキャッシュ索引です。

## よくある質問

**いつも早すぎる・遅すぎる判定になる**：演奏後の判定詳細ページにオフセットの提案が表示され、ボタンひとつで調整できます。「ゲーム設定」の「オフセット A（音）」と「オフセット B（判定）」で直接変えることもできます。A は曲に対して譜面をずらし、B は判定のタイミングをずらします。

**macOS で「開けません」と表示される**：Finder で `OurTaikoPlay.app` を右クリックして「開く」を選ぶか、「システム設定 → プライバシーとセキュリティ」で「このまま開く」を選んでください。

## フィードバック

[Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose) のフォームから報告してください。先に既存の issue を検索し、1 つの issue には 1 つの問題だけを書きます。譜面に関する場合は曲名と難易度、できれば `.tja` を添えてください。

## 謝辞

- [TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay)：ゲームアーキテクチャ設計の参考、[ManagedBass フォーク](https://github.com/TeamMajdata/ManagedBass)のメンテナンス。
- [YataiDON](https://github.com/Yonokid/YataiDON)、[OpenTaiko](https://github.com/0auBSQ/OpenTaiko)：視覚効果と譜面解析の参考。3D どんちゃんは YataiDON からの移植です。

## ライセンスと開発

コードは [GNU GPL v3](LICENSE) で公開しています。外部ライブラリ、フォント、画像、音声はそれぞれのライセンスに従います（[NOTICE](NOTICE) を参照）。ソースからの起動、ビルド、コードの貢献は [CONTRIBUTING.md](CONTRIBUTING.md)（中国語）を参照してください。
