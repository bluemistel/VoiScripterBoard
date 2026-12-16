# 絵コンテの交換パッケージ（.vsbx）

VoiScripterBoard と VoiScripter で、絵コンテ（台本＋カットの絵）をやり取りするための形式。
互いの保存形式（`.vsboard` / VoiScripter のプロジェクト）は読まず、この形式だけを共通にする（[next-plan.md](next-plan.md) 7章）。

- 形式名 `voiscripter-storyboard`、形式の版 `formatVersion: 1`
- 書く: VoiScripterBoard（書き出し ＞「VoiScripter 用の絵コンテ（.vsbx）」）
- 読む: VoiScripterBoard（ファイル ＞「絵コンテのパッケージを読み込む…」、台本の欄へのドロップ）。VoiScripter 側は未実装（下の「VoiScripter で読むとき」）

## 中身（zip）

```
manifest.json          形式・台本の行・カット
S01_script.csv         シーン 1 の台本（「話者,セリフ」。単体でも VoiScripter の CSV 読み込みで読める）
S02_script.csv         …
images/S01_C001.png    カットの絵（動画サイズ・カメラの開始枠の中）。絵のないカットにはない
```

ファイルの場所は manifest から指すので、読む側は名前の付け方に頼らないこと。

## manifest.json

```jsonc
{
  "format": "voiscripter-storyboard",
  "formatVersion": 1,
  "generator": { "app": "VoiScripterBoard", "version": "0.8.0" },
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

- `kind` は `dialogue`（セリフ）か `direction`（ト書き）。ト書きの `speaker` は空。
- `blockId` は VoiScripter のブロック ID。VoiScripter から来た行だけにある（VoiScripterBoard で足した行にはない）。
- 文の改行は JSON の `\n`。CSV では `\n` の 2 文字にする（VoiScripter の CSV と同じ）。

### シーンの台本の行の決め方（書く側）
- シーンのカットがみな同じ台本の行から作られていれば、その台本を丸ごと入れる。カットに使っていない行も、ブロック ID も入る。
- そうでなければ（コンテが先・複数の台本から作った など）、カットの ACTION（ト書き）と DIALOGUE から行を作る。このときブロック ID はない。

## 版の扱い
- 読む側は知らない項目を無視する。`formatVersion` が知っている版より新しくても、分かる項目だけを読む。
- 項目を足すだけなら版は上げない。意味を変えるときだけ上げる。
- `format` が違うファイルは読まない。

## VoiScripter で読むとき（実装の案）

VoiScripter 側に足すのは「絵コンテのパッケージを読み込む」だけ。

1. **どの台本に差し込むか**: `voiScripterSceneId` が開いているプロジェクトのシーンにあればそのシーン、なければ今開いている台本。
2. **行とブロックの対応**:
   - `blockId` があり、台本に同じ ID のブロックがあればそれ。
   - なければ順番と本文の近さで合わせる（話者が同じで本文が近いブロックを、前の対応より後ろから探す）。
3. **カットの差し込み**: 各カットの `firstLine` の行に対応するブロックを `anchorBlockId` にして、`storySegments` に区切りを足す。`image` があればその画像を置き、`label` はカット番号（例: `C1`）にする。同じブロックにすでに区切りがあれば、画像だけ置き換える。
4. **台本がまだないとき**: `lines`（または `script` の CSV）から台本を作ってから、3 を行う。
5. `firstLine` が null のカットは、`dialogue` の最初の行の本文で近いブロックを探す。見つからなければ飛ばして、件数を知らせる。

### VoiScripter → VoiScripterBoard（逆向き、余力があれば）
VoiScripter のストーリーボードを同じ形式で書き出せば、VoiScripterBoard の「絵コンテのパッケージを読み込む」でそのまま読める。
区切りごとにカットを 1 つ作り、`firstLine` は区切りの `anchorBlockId` のブロック、`lines` は次の区切りの手前までのブロックにする。
