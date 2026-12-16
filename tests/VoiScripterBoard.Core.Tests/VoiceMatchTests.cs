using System.Text;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Voice;

namespace VoiScripterBoard.Core.Tests;

/// <summary>音声フォルダ（音声＋同じ名前の txt）の読み取りと、台詞との突き合わせ。</summary>
public class VoiceMatchTests
{
    private static void Voice(string dir, string name, string text, Encoding? encoding = null)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".wav"), [0]);
        File.WriteAllText(Path.Combine(dir, name + ".txt"), text, encoding ?? new UTF8Encoding(false));
    }

    [Fact]
    public void Folder_is_scanned_with_speakers_from_file_names()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var dir = Path.Combine(Path.GetTempPath(), "vsb-voice-" + Guid.NewGuid().ToString("N"));
        try
        {
            Voice(dir, "20261017_120000_002_四国めたん_ノーマル_こんにちは", "こんにちは");
            Voice(Path.Combine(dir, "123456"), "20261017_110000_001_123456_ずんだもん_おはよう", "おはようなのだ");
            Voice(dir, "メモ_ずんだもん", "シフトJISの台詞", Encoding.GetEncoding(932));
            File.WriteAllBytes(Path.Combine(dir, "txtなし - コピー.wav"), [0]);
            File.WriteAllText(Path.Combine(dir, "関係ない.txt"), "x");

            var speakers = new[] { "めたん", "四国めたん", "ずんだもん" };
            var all = VoiceFolder.Scan(dir, speakers, includeSubfolders: true);
            Assert.Equal(3, all.Files.Count);
            Assert.Equal(["txtなし - コピー.wav"], all.WithoutText.Select(Path.GetFileName));
            // ファイル名の日時の順（日時のないファイルは更新日時。今日なので最後）
            Assert.Equal(["おはようなのだ", "こんにちは", "シフトJISの台詞"], all.Files.Select(f => f.Text));
            Assert.Equal(["ずんだもん", "四国めたん", "ずんだもん"], all.Files.Select(f => f.Speaker));

            var top = VoiceFolder.Scan(dir, speakers, includeSubfolders: false);
            Assert.Equal(2, top.Files.Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("今週は｜DX〈デラックス〉なお弁当がもう残ってないよ。", "今週はDXなお弁当がもう残ってないよ")]
    [InlineData("もう全部だよぅ！", "もう全部だよぅ")]
    [InlineData("そらがきれいーーー。", "そらがきれい")]
    [InlineData("ＡＢＣ　１２３…？", "ABC123")]
    [InlineData("1行目\\n2行目", "1行目2行目")]
    public void Text_is_normalized_for_matching(string text, string expected) =>
        Assert.Equal(expected, VoiceMatcher.Normalize(text));

    private static VoiceFile File_(string text, string speaker, string stamp) => new($"{stamp}.wav", text, speaker, stamp);

    [Fact]
    public void Lines_get_the_closest_voice_and_newer_takes_win()
    {
        var cut1 = new Cut { DialogueText = "めたん「やあ、元気？」\nずんだもん「そうなの？」" };
        var cut2 = new Cut { DialogueText = "めたん「そうなの？」\nずんだもん「録っていない台詞なのだ」\nめたん「今週は｜DX〈デラックス〉が残ってない」" };
        var files = new[]
        {
            File_("やあ、元気？", "めたん", "1"),
            File_("そうなの？", "ずんだもん", "2"),
            File_("そうなの？", "めたん", "3"),
            File_("今週はDXが残ってない", "めたん", "4"),
            File_("今週はDXが残ってない", "めたん", "5"),   // 録り直し（新しい）
            File_("にゃあ！", "ずんだもん", "6"),              // アドリブ
        };
        var matches = VoiceMatcher.Match(VoiceMatcher.TargetsFromCuts([cut1, cut2]), files);

        Assert.Equal(["1", "2", "3", null, "5"], matches.Select(m => m.File?.SortKey));
        Assert.Equal([MatchLevel.Exact, MatchLevel.Exact, MatchLevel.Exact, MatchLevel.None, MatchLevel.Exact], matches.Select(m => m.Level));
        Assert.Equal([0, 1, 0, 1, 2], matches.Select(m => m.Target.LineIndex));
    }

    [Fact]
    public void Rewritten_lines_are_matched_as_needing_a_check()
    {
        var cut = new Cut { DialogueText = "めたん「雨が降りそうだから傘を持っていきなさいよ」\nめたん「まぁ、そうね」" };
        var files = new[]
        {
            File_("雨が降りそうだから傘を持っていけば？", "めたん", "1"),
            File_("全然ちがう台詞です", "めたん", "2"),
        };
        var matches = VoiceMatcher.Match(VoiceMatcher.TargetsFromCuts([cut]), files);
        Assert.Equal(MatchLevel.Check, matches[0].Level);
        Assert.Equal("1", matches[0].File!.SortKey);
        Assert.Equal(MatchLevel.None, matches[1].Level);   // 似ていない音声は割り当てない
    }

    [Fact]
    public void Similarity_is_symmetric_and_bounded()
    {
        Assert.Equal(1, VoiceMatcher.Similarity("あいう", "あいう"));
        Assert.Equal(0, VoiceMatcher.Similarity("あいう", ""));
        Assert.Equal(VoiceMatcher.Similarity("あいうえ", "あうえお"), VoiceMatcher.Similarity("あうえお", "あいうえ"));
        Assert.InRange(VoiceMatcher.Similarity("あいうえ", "あうえお"), 0.74, 0.76);
    }
}
