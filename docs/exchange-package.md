# 絵コンテの交換パッケージ（.vsbx）

VoiScripterBoard と VoiScripter で、絵コンテ（台本＋カットの絵）をやり取りするための形式。
互いの保存形式（`.vsboard` / VoiScripter のプロジェクト）は読まず、この形式だけを共通にする（[next-plan.md](next-plan.md) 7章）。

- 形式名 `voiscripter-storyboard`、形式の版 `formatVersion: 1`
- VoiScripterBoard
  - 書く: 書き出し ＞「VoiScripter 用の絵コンテ（.vsbx）」
  - 読む: ファイル ＞「絵コンテのパッケージを読み込む…」、スタート画面の「.vsbx」、台本の欄へのドロップ
- VoiScripter
  - 書く: VoiScripterBoard との共用ファイル（.vsbx）の書き出し（全シーン）
  - 読む: 絵コンテのパッケージを読み込む（vsbx）

## 中身（zip）

```
manifest.json          形式・台本の行・カット
S01_script.csv         シーン 1 の台本（「話者,セリフ」。単体でも VoiScripter の CSV 読み込みで読める）
S02_script.csv         …
images/S01_C001.png    カットの絵。絵のないカットにはない
```

- カットの絵は PNG か JPEG。VoiScripterBoard は PNG（動画サイズ・カメラの開始枠の中）を書く。VoiScripter は区切りの絵を PNG か JPEG で書く（WebP などは PNG にする）。
- zip は圧縮（deflate）と無圧縮（stored）のどちらでもよい。VoiScripter は無圧縮で書く。ZIP64 は使わない。

ファイルの場所は manifest から指すので、読む側は名前の付け方に頼らないこと。

## manifest.json

```jsonc
{
  "format": "voiscripter-storyboard",
  "formatVersion": 1,
  "generator": { "app": "VoiScripterBoard", "version": "1.0.0" },
  "title": "作品名",
  "video": { "width": 1920, "height": 1080, "fps": 30 },
  "speakerColors": { "めたん": "#E07AB0" },
  "scenes": [
    {
      "name": "アバン",
      "voiScripterSceneId": "…",          // VoiScripter のシーンの ID（VoiScripter の JSON から読んだ台本のときだけ）
      "script": "S01_script.csv",
      "lines": [                           // 台本の行（上から順）。カットはこの番号（0 から）を指す
        { "kind": "direction", "speaker": "", "text": "朝の教室", "blockId": "…" },
        { "kind": "dialogue", "speaker": "めたん", "text": "おはよう", "blockId": "…" }
      ],
      "cuts": [
        {
          "number": 1,                     // 表の CUT と同じ（プロジェクト全体の通し番号）
          "firstLine": 0,                  // カットの頭の行。台本の行とつながっていなければ null
          "lines": [0, 1],                 // このカットに使った行
          "image": "images/S01_C001.png",  // 絵がなければ null
          "durationMs": 2300,
          "action": "朝の教室",
          "dialogue": "めたん「おはよう」"
        }
      ]
    }
  ]
}
```

- `generator`・`video`・`voiScripterSceneId` は省略できる。VoiScripter は `video` を書かない。
- `durationMs` が 0 のときは長さ未設定（VoiScripter は 0 を書く）。VoiScripterBoard は読み込むときに `durationMs` を使わず、カットの長さを自分で計算する。
- `kind` は `dialogue`（セリフ）か `direction`（ト書き）。ト書きの `speaker` は空。
- `speaker` は話者名。キャラクター ID は入れない（読む側は話者名でキャラクターを探す）。
- `blockId` は VoiScripter のブロック ID。VoiScripter から来た行だけにある（VoiScripterBoard で足した行にはない）。
- 文の改行は JSON の `\n`。CSV では `\n` の 2 文字にする（VoiScripter の CSV と同じ）。

### シーンの台本の行の決め方（書く側）
- シーンのカットがみな同じ台本の行から作られていれば、その台本を丸ごと入れる。カットに使っていない行も、ブロック ID も入る。
- そうでなければ（コンテが先・複数の台本から作った など）、カットの ACTION（ト書き）と DIALOGUE から行を作る。このときブロック ID はない。

## 版の扱い
- 読む側は知らない項目を無視する。`formatVersion` が知っている版より新しくても、分かる項目だけを読む。
- 項目を足すだけなら版は上げない。意味を変えるときだけ上げる。
- `format` が違うファイルは読まない。

## VoiScripterBoard で読むとき

- シーンごとに、`lines` から台本を、`cuts` からシーン（カット）を作り、絵コンテに追加する。既存の台本・シーンには差し込まない。
- カットの絵は `image` の PNG / JPEG を読み、カットの絵にする。読めなかった絵の数を知らせる。
- `speakerColors` は、まだ色のない話者にだけ使う。
- 絵コンテが空なら、`title` を絵コンテの名前にする。

## VoiScripter で読むとき

1. **どのシーンに差し込むか**（上から順に探す）:
   - `voiScripterSceneId` と同じ ID のシーン
   - 名前が同じシーン。台本が空か、行の半分以上がブロックに対応するときだけ
   - 空の台本のシーンが1つだけのプロジェクト（新規作成直後など）なら、そのシーン
   - どれもなければ、新しいシーンを末尾に追加する
2. **台本が空のシーン**には、`lines`（なければ `script` の CSV）からブロックを作る。既存のブロックの本文・順番は変えない。
3. **行とブロックの対応**:
   - `blockId` があり、台本に同じ ID のブロックがあればそれ。
   - なければ、前の対応より後ろから、話者が同じで本文が近いブロックを探す。
4. **カットの差し込み**: 各カットの `firstLine` の行に対応するブロックの上に区切りを置く。`label` はカット番号（例: `C1`）、`image` があればその絵を置く。
   - 同じブロックにすでに区切りがあれば、その区切りを使う（ID を保つ）。
   - カットに対応しない既存の区切りは消す（差し込み先のシーンの区切りはカットの分だけになる）。
5. `firstLine` が null・対応しないカットは、`dialogue` の最初の行の本文で近いブロックを探す。見つからなければ飛ばして、件数を知らせる。

## VoiScripter で書くとき

- プロジェクトの全シーンを書く（シーンを絞ると、VoiScripterBoard 側のカット番号が変わるため）。
- ストーリーパネルの区切り1つを1カットにする。`firstLine` は区切りの付いたブロック、`lines` は次の区切りの手前までのブロック。どのブロックにも付いていない区切りは書かない。
- `action` はカットのト書き、`dialogue` は「話者「セリフ」」を改行でつないだもの。
- `speakerColors` はキャラクターの背景色。
