using System.Text;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.Core.Tests;

public class ScriptImporterTests
{
    // VoiScripter の CSV 出力そのままの例（CRLF、引用符付きセル、\n、ト書き、3列目プリセット）
    private const string VoiScripterCsv =
        "ト書き,教室。夕方。\r\n" +
        "ずんだもん,こんにちはなのだ\r\n" +
        "\"四国めたん\",\"「待って、まだ話は\"\"終わって\"\"ない」\"\r\n" +
        "ずんだもん,1行目\\n2行目,ずんだもん（喜び）\r\n";

    [Fact]
    public void Parses_VoiScripter_csv_output()
    {
        var lines = ScriptImporter.Parse(VoiScripterCsv);

        Assert.Equal(4, lines.Count);
        Assert.Equal(ScriptLineKind.Direction, lines[0].Kind);
        Assert.Equal("教室。夕方。", lines[0].Text);
        Assert.Equal("", lines[0].Speaker);

        Assert.Equal(ScriptLineKind.Dialogue, lines[1].Kind);
        Assert.Equal("ずんだもん", lines[1].Speaker);
        Assert.Equal("こんにちはなのだ", lines[1].Text);

        Assert.Equal("四国めたん", lines[2].Speaker);
        Assert.Equal("「待って、まだ話は\"終わって\"ない」", lines[2].Text);

        Assert.Equal("1行目\n2行目", lines[3].Text);
        Assert.Equal("ずんだもん（喜び）", lines[3].Preset);
    }

    [Fact]
    public void Line_without_comma_is_direction()
    {
        var lines = ScriptImporter.Parse("夜の公園\nずんだもん,ここはどこなのだ\n");
        Assert.Equal(ScriptLineKind.Direction, lines[0].Kind);
        Assert.Equal("夜の公園", lines[0].Text);
        Assert.Equal(ScriptLineKind.Dialogue, lines[1].Kind);
    }

    [Fact]
    public void Custom_direction_speaker_name()
    {
        var options = new ScriptImportOptions { DirectionSpeakerNames = ["ト書き", "N"] };
        var lines = ScriptImporter.Parse("N,ナレーション文\n", options);
        Assert.Equal(ScriptLineKind.Direction, lines[0].Kind);
        Assert.Equal("ナレーション文", lines[0].Text);
    }

    [Fact]
    public void Comma_inside_unquoted_dialogue_keeps_only_first_two_columns_as_speaker_and_text()
    {
        // VoiScripter は「,」を含むセルを必ず引用符で囲むので、3列目はプリセット名として扱う
        var lines = ScriptImporter.Parse("ずんだもん,\"えっ、そうなのだ\"\n");
        Assert.Equal("えっ、そうなのだ", lines[0].Text);
    }

    [Fact]
    public void Skips_blank_rows()
    {
        var lines = ScriptImporter.Parse("\r\n,\r\nずんだもん,a\r\n\r\n");
        Assert.Single(lines);
    }

    [Fact]
    public void Reads_shift_jis_when_not_utf8()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(932).GetBytes("ずんだもん,テスト");
        Assert.Equal("ずんだもん,テスト", ScriptImporter.ReadText(bytes));
    }

    [Fact]
    public void Reads_utf8_with_bom()
    {
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("ト書き,朝")).ToArray();
        Assert.Equal("ト書き,朝", ScriptImporter.ReadText(bytes));
    }

    [Theory]
    [InlineData("myproj_第1話アバン_full", "myproj_第1話アバン")]
    [InlineData("myproj_all_scenes", "myproj")]
    [InlineData("台本", "台本")]
    public void Scene_name_from_single_file(string file, string expected) =>
        Assert.Equal(expected, ScriptImporter.SceneNameFromFileName(file));

    [Fact]
    public void Scene_names_strip_common_project_prefix()
    {
        var names = ScriptImporter.SceneNamesForFiles(["my_proj_アバン_full", "my_proj_Aパート_full", "my_proj_Bパート_full"]);
        Assert.Equal(["アバン", "Aパート", "Bパート"], names);
    }
}

public class CutBuilderTests
{
    [Fact]
    public void Splits_selection_into_action_and_dialogue()
    {
        var lines = ScriptImporter.Parse("ト書き,ドアが開く\nずんだもん,ただいまなのだ\nめたん,「おかえり」\nト書き,振り向く\n");
        var cut = CutBuilder.Create(lines);

        Assert.Equal("ドアが開く\n振り向く", cut.ActionText);
        Assert.Equal("ずんだもん「ただいまなのだ」\nめたん「おかえり」", cut.DialogueText);
        Assert.Equal(lines.Select(l => l.Id), cut.SourceLineIds);
    }
}

public class CutTimingTests
{
    private static readonly TimingDefaults Timing = new(LineWaitMs: 2000, SilenceGapMs: 300);

    [Fact]
    public void Total_is_sum_of_clips_plus_gap_per_clip()
    {
        var cut = new Cut { DialogueText = "めたん「やあ」\nずんだもん「おはよう」" };
        cut.Time.AddClip(new AudioClip("a.wav", 1200));
        cut.Time.AddClip(new AudioClip("b.wav", 800));
        Assert.Equal(1200 + 800 + 300 * 2, CutTiming.TotalMs(cut, Timing));

        // このカットだけ余韻を変える
        cut.Time.SilenceGapMs = 100;
        Assert.Equal(1200 + 800 + 100 * 2, CutTiming.TotalMs(cut, Timing));
    }

    [Fact]
    public void Lines_without_audio_wait_per_line()
    {
        var cut = new Cut { DialogueText = "めたん「やあ」\n\nずんだもん「おはよう」\nめたん「元気？」" };
        Assert.Equal(3 * 2000, CutTiming.TotalMs(cut, Timing));
        Assert.Equal(3 * 1500, CutTiming.TotalMs(cut, new TimingDefaults(1500, 300)));

        // 音声が台詞より少なければ、残りの台詞は待ち時間
        cut.Time.AddClip(new AudioClip("a.wav", 1000));
        Assert.Equal(1000 + 300 + 2 * 2000, CutTiming.TotalMs(cut, Timing));

        // 台詞のないカット（ACTION だけ）は待ち時間 1 つ分
        Assert.Equal(2000, CutTiming.TotalMs(new Cut { ActionText = "朝の教室" }, Timing));
    }

    [Fact]
    public void Manual_duration_when_no_audio()
    {
        var cut = new Cut { DialogueText = "a\nb" };
        cut.Time.ManualDurationMs = 2500;
        Assert.Equal(2500, CutTiming.TotalMs(cut, Timing));
        Assert.Equal([1250L, 1250L], CutTiming.Slots(cut, Timing).Select(s => s.DurationMs));
        cut.Time.ManualDurationMs = null;
        Assert.Equal(4000, CutTiming.TotalMs(cut, Timing));
    }

    [Fact]
    public void Total_changes_are_notified()
    {
        var cut = new Cut();
        var changes = 0;
        cut.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Cut.TotalMs)) changes++; };
        cut.DialogueText = "a\nb";
        cut.Time.AddClip(new AudioClip("a.wav", 500));
        cut.Time.SilenceGapMs = 0;
        cut.Time = new CutTime();
        Assert.True(changes >= 4);
    }

    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(2300, "0:02.3")]
    [InlineData(65400, "1:05.4")]
    public void Format(long ms, string expected) => Assert.Equal(expected, CutTiming.Format(ms));
}

public class VoiScripterDataTests
{
    [Fact]
    public void Reads_character_colors()
    {
        var csv = "ID,名前,アイコン,グループ,背景色,無効プロジェクト\r\n1,ずんだもん,,VOICEVOX,#a3e635,\r\n2,めたん,,VOICEVOX,#f9a,\r\n";
        var chars = VoiScripterData.ParseCharactersCsv(csv);
        Assert.Equal(2, chars.Count);
        Assert.Equal("#A3E635", chars[0].Color);
        Assert.Equal("#FF99AA", chars[1].Color);
    }

    [Fact]
    public void Reads_project_json_scenes()
    {
        var json = """
        {"id":"p","name":"テスト","scenes":[
          {"id":"s1","name":"アバン","scripts":[{"id":"x","title":"","blocks":[
            {"id":"b1","characterId":"","emotion":"normal","text":"朝"},
            {"id":"b2","characterId":"c1","emotion":"normal","text":"おはよう"}],
            "characters":[{"id":"c1","name":"ずんだもん","backgroundColor":"#00ff00"}]}]},
          {"id":"s2","name":"本編","scripts":[{"id":"y","title":"","blocks":[
            {"id":"b3","characterId":"c2","emotion":"normal","text":"こんにちは"}],"characters":[]}]}
        ]}
        """;
        var known = new[] { new CharacterInfo("c2", "めたん", "#FF0000") };
        var (name, scenes, chars) = VoiScripterData.ParseProjectJson(json, known);

        Assert.Equal("テスト", name);
        Assert.Equal(["アバン", "本編"], scenes.Select(s => s.Name));
        Assert.Equal(ScriptLineKind.Direction, scenes[0].Lines[0].Kind);
        Assert.Equal("ずんだもん", scenes[0].Lines[1].Speaker);
        Assert.Equal("めたん", scenes[1].Lines[0].Speaker);
        Assert.Contains(chars, c => c.Name == "ずんだもん" && c.Color == "#00FF00");
        // ブロックの ID を残す（行の Id は別に作るので、同じ JSON を2回読んでもぶつからない）
        Assert.Equal(["b1", "b2"], scenes[0].Lines.Select(l => l.BlockId));
        Assert.NotEqual("b1", scenes[0].Lines[0].Id);
    }
}
