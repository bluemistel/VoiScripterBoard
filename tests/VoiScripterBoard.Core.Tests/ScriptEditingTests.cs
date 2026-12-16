using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.Core.Tests;

/// <summary>台本の編集・書き出し・カットから台本を作る・台本とカットのずれ。</summary>
public class ScriptEditingTests
{
    [Fact]
    public void Speaker_can_be_changed_to_direction_and_back()
    {
        var line = new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ", Preset = "めたん（喜）" };
        line.SetSpeaker("ト書き");
        Assert.True(line.IsDirection);
        Assert.Equal("", line.Speaker);
        Assert.Null(line.Preset);
        line.SetSpeaker(" ずんだもん ");
        Assert.False(line.IsDirection);
        Assert.Equal("ずんだもん", line.Speaker);
        line.SetSpeaker(null);
        Assert.True(line.IsDirection);
    }

    [Fact]
    public void Export_matches_voiscripter_csv_and_reads_back()
    {
        var lines = new[]
        {
            new ScriptLine { Kind = ScriptLineKind.Direction, Text = "朝の教室" },
            new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ、元気？" },
            new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "ずんだもん", Text = "1行目\n2行目" },
            new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "\"引用\",だよ" },
        };
        var csv = ScriptExporter.ToCsv(lines);
        Assert.Equal("ト書き,朝の教室\r\nめたん,やあ、元気？\r\nずんだもん,1行目\\n2行目\r\nめたん,\"\"\"引用\"\",だよ\"", csv);

        var back = ScriptImporter.Parse(csv);
        Assert.Equal(lines.Select(l => (l.Kind, l.Speaker, l.Text)), back.Select(l => (l.Kind, l.Speaker, l.Text)));
    }

    [Fact]
    public void Script_is_made_from_cuts()
    {
        var c1 = new Cut { ActionText = "朝の教室\n\nカメラは窓から", DialogueText = "めたん「やあ」\nずんだもん「おはよう」" };
        var c2 = new Cut { DialogueText = "（心の声）どうしよう" };
        var (lines, links) = ScriptSync.FromCuts([c1, c2], includeAction: true);

        Assert.Equal(
            [(ScriptLineKind.Direction, "", "朝の教室"), (ScriptLineKind.Direction, "", "カメラは窓から"),
             (ScriptLineKind.Dialogue, "めたん", "やあ"), (ScriptLineKind.Dialogue, "ずんだもん", "おはよう"),
             (ScriptLineKind.Dialogue, "", "（心の声）どうしよう")],
            lines.Select(l => (l.Kind, l.Speaker, l.Text)));
        Assert.Equal(lines.Take(4).Select(l => l.Id), links[c1]);
        Assert.Equal([lines[4].Id], links[c2]);

        var dialogueOnly = ScriptSync.FromCuts([c1, c2], includeAction: false).Lines;
        Assert.Equal(3, dialogueOnly.Count);

        // つないだ行から作った DIALOGUE は元と同じ（話者のない行もそのまま）
        var byId = lines.ToDictionary(l => l.Id);
        c1.SourceLineIds = links[c1];
        c2.SourceLineIds = links[c2];
        Assert.False(ScriptSync.DiffersFromScript(c1, byId));
        Assert.False(ScriptSync.DiffersFromScript(c2, byId));
    }

    [Fact]
    public void Differences_from_the_script_are_found()
    {
        var line = new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ" };
        var byId = new Dictionary<string, ScriptLine> { [line.Id] = line };
        var cut = new Cut { DialogueText = "めたん「やあ」\r\n", SourceLineIds = [line.Id] };
        Assert.False(ScriptSync.DiffersFromScript(cut, byId));

        line.Text = "やあ、元気？";
        Assert.True(ScriptSync.DiffersFromScript(cut, byId));
        Assert.Equal("めたん「やあ、元気？」", ScriptSync.DialogueFromScript(cut, byId));

        // 台本の行が見つからない・カットに台本の行がないときは比べない
        Assert.False(ScriptSync.DiffersFromScript(cut, new Dictionary<string, ScriptLine>()));
        Assert.False(ScriptSync.DiffersFromScript(new Cut { DialogueText = "x" }, byId));
    }
}
