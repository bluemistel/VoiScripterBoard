# VoiScripterBoard

台本がすでにある前提で絵コンテを作る Windows 用ツール（WPF / .NET 11）。

- 「話者,セリフ」形式の台本（VoiScripter の CSV / TXT 出力を想定）を読み込む
- 台本の行を範囲選択してカットを作る（ト書き → ACTION、セリフ → DIALOGUE に `話者「セリフ」` で転記）
- カットは日本の絵コンテと同じく縦に並ぶ（CUT / PICTURE / ACTION / DIALOGUE / TIME）
- PICTURE は libmypaint のブラシで描く。キャンバスを横長・縦長にしてパン用の絵にもできる
- TIME に音声ファイルをドロップすると長さを記録（複数可、セリフごとの無音は既定 300ms）

現在はフェーズ1（台本 → カット → 描画 → TIME）まで。書き出し（画像・動画・YMM4 の .ymmp）とカメラワークは次のフェーズで作る。

## ビルド

必要なもの: .NET 11 SDK、Visual Studio 2022 Build Tools（C++ と CMake。libmypaint のラッパー DLL を作るときだけ）

```powershell
# libmypaint のラッパー DLL（初回のみ。libmypaint 1.6.1 と json-c のソースを取得して静的リンクする）
native\mypaint-shim\build.cmd

dotnet build VoiScripterBoard.slnx
dotnet test VoiScripterBoard.slnx
dotnet run --project src\VoiScripterBoard.App
```

`build.cmd` は Windows SDK 10.0.26100.0 を使う。別の SDK を使うときは `set VSB_WINSDK=10.0.xxxxx.0` を指定する。

## 構成

| フォルダ | 内容 |
|---|---|
| `src/VoiScripterBoard.Core` | モデル、台本の読み込み（VoiScripter の CSV・キャラクター設定・プロジェクト JSON）、TIME 計算、保存、YMM4 の .ymmp 書き出し（`Ymmp/`、雛形は `Ymmp/Templates/`）、カメラ枠の換算、PDF 書き出し |
| `src/VoiScripterBoard.Paint` | libmypaint の P/Invoke、レイヤー、アンドゥ、キャンバスサイズ変更、PNG 入出力 |
| `src/VoiScripterBoard.App` | WPF の画面。配色は VoiScripter のトークン（`Themes/Light.xaml`・`Dark.xaml`） |
| `native/mypaint-shim` | libmypaint を包む C の DLL（`vsb_mypaint.dll`） |
| `third_party/mypaint-brushes` | ブラシプリセット（CC0） |
| `samples` | サンプル台本（VoiScripter 形式）とキャラクター設定。YMM4 のサンプル .ymmp を置くと、ymmp の構造テストがそれと比べる（.ymmp は Git で管理しない） |

## プロジェクトの保存形式

フォルダに保存する。`project.vsb.json`（台本・カット・TIME）と `pictures/{カットId}/layer_N.png, flat.png`（絵）。

## 書き出し

ヘッダーの「書き出し…」から、対象のシーンを選んで書き出す。

- **YMM4 プロジェクト（.ymmp）**: 下から、カットの絵・場面切り替え（クロスフェードがあるとき）・字幕（DIALOGUE）・音声の順にレイヤーを分け、TIME の長さで並べる。セリフの行数と音声の数が同じなら、字幕は1行ずつ音声に合わせる。カットの絵は ymmp の隣の「（名前）_カット画像」フォルダにコピーして参照する。横長・縦長のキャンバスは、中央の 16:9 の枠が画面いっぱいになる位置と拡大率で置く。タイムラインは1本につなげるか、シーンごとに分ける。
- **カットの画像（PNG）**: 1カット1枚、動画サイズ。カメラ枠の中を切り出す。
- **絵コンテシート（PDF / PNG）**: A4 縦・1ページ5カット。シーンごとに改ページし、TIME は「秒+コマ」で書く。PDF はページを画像で埋め込むので、文字は選択できない。

## カメラワーク・場面転換・プレビュー

- **カメラと場面転換**: PICTURE の「カメラ・転換」（または行の右クリック）で開く。キャンバス上で開始枠（赤）と終了枠（青）を動かし、動きが止まる位置（カットの長さに対する割合）と動き方（等速・減速・加速・加減速）を決める。よく使う動き（全体・ズームイン／アウト・上下左右のパン）も選べる。場面転換は、入り（なし・フェードイン・前のカットからクロスフェード）と終わりのフェードアウト。CUT 欄には PAN / T.U. / T.B. / F.I. / F.O. / O.L. の略語が出る。
- **動きの計算**: YMM4 と同じく、位置（X・Y）と拡大率をそれぞれ補間する。プレビュー・動画・ymmp で同じ動きになる。ymmp では動きの終わりにキーフレームを1つ置き、動き方は `直線移動` / `Sine_Out` / `Sine_In` / `Sine_InOut` にする。フェードは `InOutFadeEffect`、クロスフェードは次のカットの頭に置く場面切り替えアイテム（絵と字幕の間のレイヤー）。
- **プレビュー**（F5）: 音声・字幕付きで再生する。Space で再生／一時停止、← → でカット移動。
- **動画（MP4）**: フレームを描いて FFmpeg に渡す（H.264 / AAC）。FFmpeg は PATH か設定の場所から探し、見つからなければ ffmpeg.exe を選ぶ画面を出す。

アイテムの雛形はユーザー提供のサンプル（YMM4 4.58）から取り出したもの。場面切り替えの `TransitionType` に `Version=4.58.0.0` が入っている。

## サードパーティ

- libmypaint 1.6.1（ISC）、json-c 0.18（MIT）: `vsb_mypaint.dll` に静的リンク。ライセンス文は DLL と同じフォルダに置く
- mypaint-brushes 2.0.2（CC0）
- NAudio（MIT）、CommunityToolkit.Mvvm（MIT）
