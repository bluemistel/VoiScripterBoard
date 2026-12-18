using System.IO;
using System.Text;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;

namespace VoiScripterBoard.App.Tests;

/// <summary>台本（左ペイン、複数読み込み）とシーン（タブ）を別々に扱う。</summary>
public class ScriptsAndScenesTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    [Fact]
    public void New_lines_use_the_last_chosen_speaker() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            // 話者が1人もいないときは聞く（null）
            Assert.Null(vm.SpeakerForNewLine());
            var first = vm.InsertLine(-1, "あかり", "こんにちは");
            // まだ選んでいなければ、最後のセリフの話者
            Assert.Equal("あかり", vm.SpeakerForNewLine());
            var second = vm.InsertLine(-1, "つむぎ", "やあ");
            Assert.Equal("つむぎ", vm.SpeakerForNewLine());

            // バッジで話者を選んだら、それが次の行の話者になる
            vm.SetSpeaker([second], "あかり");
            Assert.Equal("あかり", vm.SpeakerForNewLine());
            vm.SetSpeaker([first], null);
            Assert.Equal(VoiScripterBoard.Core.Models.ScriptLine.DirectionSpeaker, vm.SpeakerForNewLine());
            Assert.True(first.IsDirection);
        }
        finally
        {
            vm.Close();
        }
    });

    [Fact]
    public void Blank_storyboard_starts_with_an_empty_direction_and_cut() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            vm.StartBlankStoryboard();

            var line = Assert.Single(Assert.Single(vm.Project.Scripts).Lines);
            Assert.True(line.IsDirection);
            Assert.Equal("", line.Text);
            var cut = Assert.Single(Assert.Single(vm.Project.Scenes).Cuts);
            Assert.Same(cut, vm.SelectedCut);
            Assert.Equal(1, cut.Number);
            Assert.Equal([line.Id], cut.SourceLineIds);
            Assert.Equal("", cut.ActionText);
            Assert.Equal("", cut.DialogueText);
            // 用意した状態が最初の状態（元に戻すで消えない・何もしなければ保存を聞かない）
            Assert.False(vm.CanUndo);
            Assert.False(vm.IsDirty);

            // 絵コンテに中身があるときは何もしない
            vm.StartBlankStoryboard();
            Assert.Single(vm.Project.Scenes.Single().Cuts);
        }
        finally
        {
            vm.Close();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VoiScripter_project_speakers_use_character_names(bool charactersFirst) => RunSta(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-chars-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var csv = Path.Combine(dir, "characters.csv");
            File.WriteAllText(csv, "ID,名前,アイコン,グループ,背景色\r\nc1,テストA,,,#112233\r\nc2,テストB,,,#445566\r\n", Encoding.UTF8);
            var json = Path.Combine(dir, "project.json");
            File.WriteAllText(json, """
                {"name":"テスト","scenes":[{"id":"s1","name":"アバン","scripts":[{"blocks":[
                  {"id":"b1","characterId":"c1","text":"おはよう"},
                  {"id":"b2","characterId":"c2","text":"こんにちは"}],"characters":[]}]}]}
                """, Encoding.UTF8);

            if (charactersFirst)
            {
                vm.ImportCharacters(csv);
                vm.ImportVoiScripterProject(json);
            }
            else
            {
                vm.ImportVoiScripterProject(json);
                vm.ImportCharacters(csv);
            }

            var lines = vm.Project.Scripts.Single().Lines;
            Assert.Equal(["テストA", "テストB"], lines.Select(l => l.Speaker));
            Assert.Equal("#112233", vm.Project.SpeakerColors["テストA"]);
            Assert.Equal(["c1", "c2"], vm.Project.Characters.Select(c => c.Id));

            if (!charactersFirst)
            {
                // 話者を直したのは1回の操作なので、元に戻すと ID に戻る
                vm.Undo();
                Assert.Equal(["c1", "c2"], vm.Project.Scripts.Single().Lines.Select(l => l.Speaker));
                Assert.Empty(vm.Project.Characters);
            }
        }
        finally
        {
            vm.Close();
            Directory.Delete(dir, true);
        }
    });

    [Fact]
    public void Scripts_and_scenes_are_separate() => RunSta(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-scripts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var a = Path.Combine(dir, "作品_アバン_full.csv");
            var b = Path.Combine(dir, "作品_本編_full.csv");
            var c = Path.Combine(dir, "第2稿.csv");
            File.WriteAllText(a, "ト書き,朝の教室\nずんだもん,おはよう\n", Encoding.UTF8);
            File.WriteAllText(b, "めたん,こんにちは\nめたん,元気？\n", Encoding.UTF8);
            File.WriteAllText(c, "ずんだもん,書き直したセリフ\n", Encoding.UTF8);

            // 最初の読み込み: 台本ごとに同じ名前のシーンもできる
            vm.ImportScripts([a, b]);
            Assert.Equal(["アバン", "本編"], vm.Project.Scripts.Select(s => s.Name));
            Assert.Equal(["アバン", "本編"], vm.Project.Scenes.Select(s => s.Name));
            Assert.Equal("アバン", vm.SelectedScript!.Name);
            Assert.Equal(2, vm.ScriptItems.Count);

            // ＋ でシーンを作る
            Assert.Equal("シーン3", vm.NextSceneName());
            var scene = vm.AddScene("Cパート");
            Assert.Same(scene, vm.SelectedScene);
            Assert.Equal(3, vm.Project.Scenes.Count);

            // 別の台本に切り替えて、今のシーンにカットを作る
            vm.SelectedScript = vm.Project.Scripts[1];
            Assert.Equal("めたん", vm.ScriptItems[0].Line.Speaker);
            var cut = vm.CreateCut(vm.ScriptItems.Take(2))!;
            Assert.Same(cut, Assert.Single(scene.Cuts));
            Assert.Equal("C1", vm.ScriptItems[0].UsedLabel);

            // 2回目以降の読み込みは台本だけが増える
            vm.ImportScripts([c]);
            Assert.Equal(3, vm.Project.Scripts.Count);
            Assert.Equal(3, vm.Project.Scenes.Count);
            Assert.Equal("第2稿", vm.SelectedScript!.Name);
            Assert.Equal("", vm.ScriptItems[0].UsedLabel);

            // 台本を外してもカットは残る。元に戻すと台本も戻る
            vm.SelectedScript = vm.Project.Scripts[1];
            vm.RemoveScript(vm.Project.Scripts[1]);
            Assert.Equal(2, vm.Project.Scripts.Count);
            Assert.Single(vm.Project.Scenes[2].Cuts);
            vm.Undo();
            Assert.Equal(3, vm.Project.Scripts.Count);
            Assert.Equal("第2稿", vm.SelectedScript!.Name); // 見ていた台本のまま
            vm.SelectedScript = vm.Project.Scripts[1];
            Assert.Equal("本編", vm.SelectedScript.Name);
            Assert.Equal("C1", vm.ScriptItems[0].UsedLabel);
        }
        finally
        {
            vm.Close();
            Directory.Delete(dir, true);
        }
    });

    [Fact]
    public void Creating_a_cut_without_a_scene_makes_one() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var script = new Core.Models.ScriptBook { Name = "台本A" };
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ" });
            vm.Project.Scripts.Add(script);
            vm.SelectedScript = script;
            Assert.Null(vm.SelectedScene);

            vm.CreateCut(vm.ScriptItems);

            var scene = Assert.Single(vm.Project.Scenes);
            Assert.Equal("台本A", scene.Name);
            Assert.Single(scene.Cuts);
        }
        finally
        {
            vm.Close();
        }
    });

    [Fact]
    public void Lines_can_be_added_to_an_existing_cut() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var script = new Core.Models.ScriptBook { Name = "台本A" };
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ" });
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Direction, Text = "振り向く" });
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "ずんだもん", Text = "「おはよう」" });
            vm.Project.Scripts.Add(script);
            vm.SelectedScript = script;

            var cut = vm.CreateCut([vm.ScriptItems[0]])!;
            Assert.True(vm.AppendToSelectedCut(vm.ScriptItems.Skip(1)));
            Assert.Equal("めたん「やあ」\nずんだもん「おはよう」", cut.DialogueText);
            Assert.Equal("振り向く", cut.ActionText);
            Assert.All(vm.ScriptItems, i => Assert.Equal("C1", i.UsedLabel));

            // 同じ行はもう一度足さない
            Assert.False(vm.AppendToSelectedCut(vm.ScriptItems));
            Assert.Equal(3, cut.SourceLineIds.Count);

            // 元に戻す 1 回で、足す前に戻る
            vm.Undo();
            var restored = Assert.Single(vm.Project.Scenes[0].Cuts);
            Assert.Equal("めたん「やあ」", restored.DialogueText);
            Assert.Equal("", restored.ActionText);
            Assert.Equal("", vm.ScriptItems[2].UsedLabel);
        }
        finally
        {
            vm.Close();
        }
    });

    [Fact]
    public void Script_lines_can_be_edited_and_undone() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            // 台本がなくても、行を足せば台本ができる
            var first = vm.InsertLine(0, "めたん", "やあ");
            Assert.Equal("台本1", vm.SelectedScript!.Name);
            var direction = vm.InsertLine(0, null, "朝の教室");
            var second = vm.InsertLine(5, "ずんだもん", "おはよう");   // 範囲外は最後
            Assert.Equal(["朝の教室", "やあ", "おはよう"], vm.ScriptItems.Select(i => i.Text));
            Assert.True(vm.ScriptItems[0].IsDirection);
            Assert.Contains("ずんだもん", vm.SpeakerCandidates());

            // カットを作ってから台本を直すと「台本と違う」になり、台本に合わせられる
            var cut = vm.CreateCut(vm.ScriptItems.Skip(1))!;
            Assert.False(cut.DiffersFromScript);
            vm.EditLineText(first, "やあ、元気？\r\n");
            Assert.Equal("やあ、元気？", first.Text);
            Assert.True(cut.DiffersFromScript);
            Assert.True(vm.UpdateDialogueFromScript(cut));
            Assert.Equal("めたん「やあ、元気？」\nずんだもん「おはよう」", cut.DialogueText);
            Assert.False(cut.DiffersFromScript);

            // 話者を変える・並べ替える・消す
            vm.SetSpeaker([second], "つむぎ");
            Assert.Equal("つむぎ", second.Speaker);
            Assert.True(cut.DiffersFromScript);
            Assert.True(vm.MoveLines([second], -1));
            Assert.Equal(["朝の教室", "おはよう", "やあ、元気？"], vm.ScriptItems.Select(i => i.Text));
            Assert.False(vm.MoveLines([direction], -1));
            vm.DeleteLines([direction]);
            Assert.Equal(2, vm.ScriptItems.Count);

            // 元に戻すと1つずつ戻る
            vm.Undo();
            Assert.Equal(3, vm.ScriptItems.Count);
            vm.Undo();
            Assert.Equal(["朝の教室", "やあ、元気？", "おはよう"], vm.ScriptItems.Select(i => i.Text));
            vm.Undo();
            Assert.Equal("ずんだもん", vm.ScriptItems[2].Line.Speaker);
        }
        finally
        {
            vm.Close();
        }
    });

    [Fact]
    public void Script_is_made_from_scene_cuts() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            vm.AddScene("Aパート");
            vm.InsertEmptyCutCommand.Execute(null);
            vm.InsertEmptyCutCommand.Execute(null);
            var cuts = vm.SelectedScene!.Cuts;
            cuts[0].ActionText = "朝の教室";
            cuts[0].DialogueText = "めたん「やあ」";
            cuts[1].DialogueText = "ずんだもん「おはよう」\nめたん「早いのね」";

            var script = vm.CreateScriptFromCuts(includeAction: true)!;
            Assert.Equal("Aパート", script.Name);
            Assert.Same(script, vm.SelectedScript);
            Assert.Equal(["朝の教室", "やあ", "おはよう", "早いのね"], vm.ScriptItems.Select(i => i.Text));
            Assert.Equal(["C1", "C1", "C2", "C2"], vm.ScriptItems.Select(i => i.UsedLabel));
            Assert.All(cuts, c => Assert.False(c.DiffersFromScript));

            // 書き出す行（台本を作らずに、カットの順で）
            Assert.Equal(3, vm.LinesFromSceneCuts(includeAction: false).Count);

            // 同じ名前の台本があれば名前を変える
            Assert.Equal("Aパート（2）", vm.CreateScriptFromCuts(includeAction: false)!.Name);
        }
        finally
        {
            vm.Close();
        }
    });

    private static void WriteVoice(string dir, string name, string text, double seconds)
    {
        var format = new NAudio.Wave.WaveFormat(48000, 16, 1);
        using (var writer = new NAudio.Wave.WaveFileWriter(Path.Combine(dir, name + ".wav"), format))
        {
            var bytes = new byte[(int)(format.AverageBytesPerSecond * seconds)];
            writer.Write(bytes, 0, bytes.Length);
        }
        File.WriteAllText(Path.Combine(dir, name + ".txt"), text, Encoding.UTF8);
    }

    [Fact]
    public void Voices_are_assigned_from_a_folder_and_can_be_undone() => RunSta(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-voices-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vm = new MainViewModel(new AppSettings());
        try
        {
            WriteVoice(dir, "20261017_100000_001_めたん_やあ", "やあ、元気？", 1.0);
            WriteVoice(dir, "20261017_100100_002_ずんだもん_おはよう", "おはようなのだ！", 0.5);
            WriteVoice(dir, "20261017_100200_003_ずんだもん_アドリブ", "にゃあ！", 0.4);

            var script = new Core.Models.ScriptBook { Name = "台本" };
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ、元気？" });
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "ずんだもん", Text = "おはようなのだ" });
            script.Lines.Add(new Core.Models.ScriptLine { Kind = Core.Models.ScriptLineKind.Dialogue, Speaker = "ずんだもん", Text = "にゃあ" });
            vm.Project.Scripts.Add(script);
            vm.SelectedScript = script;
            var cut = vm.CreateCut(vm.ScriptItems)!;

            var assign = new VoiceAssignViewModel(vm, dir);
            assign.Rescan();
            Assert.Equal(3, assign.Rows.Count);
            Assert.All(assign.Rows, r => Assert.Equal(Core.Voice.MatchLevel.Exact, r.Level));   // 「！」の違いは一致とみなす
            Assert.Empty(assign.Unassigned);
            Assert.True(assign.Rows[1].TextDiffers);   // ただし文としては違う
            Assert.False(assign.Rows[0].TextDiffers);
            // 候補は同じ話者の音声だけ
            Assert.Equal([null, "おはようなのだ！", "にゃあ！"], assign.Rows[1].Choices.Select(c => c.File?.Text).OrderBy(t => t is null ? 0 : 1).ThenBy(t => t));

            // 同じ音声を別の行で選ぶと、前の行は「なし」になり、字幕と音声がずれる
            assign.Rows[1].Selected = assign.Rows[1].Choices.First(c => c.File?.Text == "にゃあ！");
            Assert.Null(assign.Rows[2].Selected.File);
            Assert.Equal(["おはようなのだ！"], assign.Unassigned.Select(f => f.Text));
            assign.Rows[1].Selected = assign.Rows[1].Choices[0];
            assign.Rows[2].Selected = assign.Rows[2].Choices.First(c => c.File?.Text == "にゃあ！");
            Assert.True(assign.Rows[2].Misaligned);
            Assert.Equal("ずれ", assign.Rows[2].Status);
            assign.Rows[1].Selected = assign.Rows[1].Choices.First(c => c.File?.Text == "おはようなのだ！");
            Assert.False(assign.Rows[2].Misaligned);

            assign.UpdateText = true;
            var plans = assign.BuildPlan();
            Assert.Empty(vm.ApplyVoiceAssignment(plans));
            Assert.Equal(3, cut.Time.Clips.Count);
            Assert.InRange(cut.TotalMs, 1000 + 500 + 400 + 3 * 300 - 10, 1000 + 500 + 400 + 3 * 300 + 10);
            Assert.Equal("めたん「やあ、元気？」\nずんだもん「おはようなのだ！」\nずんだもん「にゃあ！」", cut.DialogueText);
            Assert.Equal("おはようなのだ！", script.Lines[1].Text);
            Assert.False(cut.DiffersFromScript);

            // 元に戻す 1 回で、割り当てる前に戻る
            vm.Undo();
            var restored = vm.Project.AllCuts().Single();
            Assert.Empty(restored.Time.Clips);
            Assert.Equal("おはようなのだ", vm.Project.Scripts[0].Lines[1].Text);

            // 音声がもうあるカットを置き換えない設定なら、そのカットは外す
            restored.Time.AddClip(new Core.Models.AudioClip("x.wav", 100));
            var again = new VoiceAssignViewModel(vm, dir) { ReplaceExisting = false };
            again.Rescan();
            Assert.Empty(again.BuildPlan());
        }
        finally
        {
            vm.Close();
            Directory.Delete(dir, true);
        }
    });
}
