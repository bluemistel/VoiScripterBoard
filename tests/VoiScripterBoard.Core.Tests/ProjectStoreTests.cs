using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;
using VoiScripterBoard.Core.Storage;

namespace VoiScripterBoard.Core.Tests;

public class ProjectStoreTests
{
    [Fact]
    public void Round_trips_project()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vsb-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var script = new ScriptBook { Name = "第1話" };
            foreach (var l in ScriptImporter.Parse("ト書き,朝\nずんだもん,おはよう\n")) script.Lines.Add(l);
            var scene = new Scene { Name = "アバン" };
            var cut = CutBuilder.Create(script.Lines);
            cut.Time.AddClip(new AudioClip(@"C:\voice\a.wav", 1500));
            cut.Picture.CanvasWidth = 3840;
            cut.Picture.FlatFile = "pictures/x/flat.png";
            scene.Cuts.Add(cut);
            var project = new StoryboardProject { Name = "テスト", Scripts = [script], Scenes = [scene] };
            project.SpeakerColors["ずんだもん"] = "#00FF00";

            ProjectStore.Save(project, folder);
            var loaded = ProjectStore.Load(folder);

            var s = Assert.Single(loaded.Scenes);
            Assert.Equal("アバン", s.Name);
            Assert.Null(s.Lines);
            var sc = Assert.Single(loaded.Scripts);
            Assert.Equal("第1話", sc.Name);
            Assert.Equal(2, sc.Lines.Count);
            Assert.Equal(ScriptLineKind.Dialogue, sc.Lines[1].Kind);
            Assert.Equal(StoryboardProject.CurrentVersion, loaded.Version);
            var c = Assert.Single(s.Cuts);
            Assert.Equal(1, c.Number);
            Assert.Equal("ずんだもん「おはよう」", c.DialogueText);
            Assert.Equal(3840, c.Picture.CanvasWidth);
            Assert.False(c.Picture.IsEmpty);
            Assert.Equal(1500 + 300, c.TotalMs);
            Assert.Equal(sc.Lines.Select(l => l.Id), c.SourceLineIds);
            Assert.Equal("#00FF00", loaded.SpeakerColors["ずんだもん"]);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Old_projects_move_scene_lines_into_scripts()
    {
        // バージョン1: シーンが台本の行（lines）を持っていた
        const string json = """
            {
              "version": 1,
              "name": "旧",
              "scenes": [
                { "id": "s1", "name": "アバン", "lines": [ { "id": "l1", "kind": 0, "speaker": "めたん", "text": "やあ" } ],
                  "cuts": [ { "id": "c1", "sourceLineIds": ["l1"] } ] },
                { "id": "s2", "name": "空", "lines": [], "cuts": [] }
              ]
            }
            """;
        var p = ProjectStore.FromJson(json);

        var script = Assert.Single(p.Scripts);
        Assert.Equal("アバン", script.Name);
        Assert.Equal("l1", Assert.Single(script.Lines).Id);
        Assert.All(p.Scenes, s => Assert.Null(s.Lines));
        Assert.Equal(2, p.Scenes.Count);
        Assert.Equal(StoryboardProject.CurrentVersion, p.Version);

        // 保存し直すと、シーンには lines が書かれない
        using var again = System.Text.Json.JsonDocument.Parse(ProjectStore.ToJson(p));
        Assert.All(again.RootElement.GetProperty("scenes").EnumerateArray(), s => Assert.False(s.TryGetProperty("lines", out _)));
        Assert.Equal(1, again.RootElement.GetProperty("scripts").GetArrayLength());
    }

    [Fact]
    public void Old_timing_defaults_become_automatic()
    {
        // 0.4.0 まで: 余韻と長さはいつも数字で入っていた（既定 300 / 2000）。timingFormat の項目はない
        const string json = """
            {
              "version": 2,
              "scenes": [ { "id": "s1", "name": "A", "cuts": [
                { "id": "c1", "time": { "silenceGapMs": 300, "manualDurationMs": 2000 } },
                { "id": "c2", "time": { "silenceGapMs": 500, "manualDurationMs": 3500 } }
              ] } ]
            }
            """;
        var p = ProjectStore.FromJson(json);
        var cuts = p.AllCuts().ToList();
        Assert.Null(cuts[0].Time.SilenceGapMs);
        Assert.Null(cuts[0].Time.ManualDurationMs);
        Assert.Equal(500, cuts[1].Time.SilenceGapMs);
        Assert.Equal(3500, cuts[1].Time.ManualDurationMs);
        Assert.Equal(StoryboardProject.CurrentTimingFormat, p.TimingFormat);

        // 0.5.0 で保存したものは、手で入れた 300 / 2000 も「手入力」のまま。空は書かない
        cuts[1].Time.SilenceGapMs = 300;
        cuts[1].Time.ManualDurationMs = 2000;
        var saved = ProjectStore.ToJson(p);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(saved, "silenceGapMs").Count);
        var again = ProjectStore.FromJson(saved).AllCuts().ToList();
        Assert.Null(again[0].Time.SilenceGapMs);
        Assert.Equal(300, again[1].Time.SilenceGapMs);
        Assert.Equal(2000, again[1].Time.ManualDurationMs);
    }

    [Fact]
    public void Newer_version_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => ProjectStore.FromJson($$"""{ "version": {{StoryboardProject.CurrentVersion + 1}} }"""));
    }
}
