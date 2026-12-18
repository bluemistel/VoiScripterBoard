namespace VoiScripterBoard.App.Services;

/// <summary>更新履歴の1項目。Children は入れ子の箇条書き。</summary>
public sealed record ChangeItem(string Text, IReadOnlyList<ChangeItem>? Children = null)
{
    public static implicit operator ChangeItem(string text) => new(text);
}

/// <summary>1つの版の更新内容。</summary>
public sealed record ChangeEntry(string Version, string Date, IReadOnlyList<ChangeItem> Items);

/// <summary>
/// 設定の「更新履歴」に出す内容（アプリに埋め込む。新しい版を先頭に足す）。
/// 記録はリリース（1.0.0）から始める。それまでの開発中の版は載せない。
/// </summary>
public static class Changelog
{
    public static IReadOnlyList<ChangeEntry> Entries { get; } =
    [
        new("1.0.0", "2026/12/19",
        [
            new("台本から絵コンテを作る",
            [
                "VoiScripter の台本（CSV / TXT / プロジェクト JSON）を読み込み、行を選んでカットにする",
                "VoiScripter のキャラクター設定から話者名と色を読み込む",
                "起動時のスタート画面から台本・絵コンテのパッケージを読み込む",
                "台本の行の追加・編集・並べ替え、カットから台本を作る",
                "話者の色の変更",
            ]),
            new("絵を描く",
            [
                "ブラシ・消しゴム・範囲・図形のツール、レイヤー、画像の取り込み",
                "カスタム色とスポイト",
                "キャンバスの大きさの変更、表示の回転と反転",
            ]),
            new("音声とタイミング",
            [
                "音声のドロップ、音声フォルダからの自動の割り当て",
                "台詞ごとの字幕と長さ",
            ]),
            new("書き出し",
            [
                "YMM4 プロジェクト（.ymmp）・動画（MP4）・絵コンテシート（PDF / PNG）・カットの画像・台本",
            ]),
            new("VoiScripter との連携",
            [
                "VoiScripter と絵コンテ（台本とカットの絵）を .vsbx で共有",
            ]),
        ]),
    ];
}
