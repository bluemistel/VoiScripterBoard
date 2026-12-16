using System.IO.Compression;
using System.Text;
using VoiScripterBoard.Core.Exchange;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Tests;

/// <summary>VoiScripter との交換パッケージ（.vsbx）。</summary>
public class ExchangePackageTests
{
    private static readonly byte[] FakePng = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    /// <summary>VoiScripter から来た台本（ブロック ID 付き）と、その行から作ったカット2つ（1つ目だけ絵がある）。</summary>
    private static (StoryboardProject Project, ScriptBook Script, Scene Scene) LinkedProject()
    {
        var project = new StoryboardProject { Name = "テスト作品" };
        project.SpeakerColors["めたん"] = "#E07AB0";
        var script = new ScriptBook { Name = "アバン", SourceSceneId = "scene-1" };
        script.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Direction, Text = "朝の教室", BlockId = "b1" });
        script.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "おはよう", BlockId = "b2" });
        script.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "つむぎ", Text = "いい天気", BlockId = "b3" });
        script.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "使っていない行", BlockId = "b4" });
        project.Scripts.Add(script);
        var scene = new Scene { Name = "アバン" };
        scene.Cuts.Add(new Cut { ActionText = "朝の教室", DialogueText = "めたん「おはよう」", SourceLineIds = [script.Lines[0].Id, script.Lines[1].Id] });
        scene.Cuts.Add(new Cut { DialogueText = "つむぎ「いい天気」", SourceLineIds = [script.Lines[2].Id] });
        project.Scenes.Add(scene);
        project.Renumber();
        return (project, script, scene);
    }

    [Fact]
    public void Linked_scene_uses_the_whole_script_with_block_ids()
    {
        var (project, _, scene) = LinkedProject();
        var (manifest, files) = StoryboardPackage.Build(project, [scene], c => c.Number == 1 ? FakePng : null);

        Assert.Equal(PackageManifest.FormatName, manifest.Format);
        Assert.Equal("テスト作品", manifest.Title);
        Assert.Equal("#E07AB0", manifest.SpeakerColors["めたん"]);
        var ps = Assert.Single(manifest.Scenes);
        Assert.Equal("scene-1", ps.VoiScripterSceneId);
        // カットに使っていない行も入る
        Assert.Equal(["b1", "b2", "b3", "b4"], ps.Lines.Select(l => l.BlockId));
        Assert.Equal(PackageLine.Direction, ps.Lines[0].Kind);
        Assert.Equal("", ps.Lines[0].Speaker);
        Assert.Equal(0, ps.Cuts[0].FirstLine);
        Assert.Equal([0, 1], ps.Cuts[0].Lines);
        Assert.Equal(2, ps.Cuts[1].FirstLine);
        Assert.Equal("images/S01_C001.png", ps.Cuts[0].Image);
        Assert.Null(ps.Cuts[1].Image);
        Assert.Equal(FakePng, files["images/S01_C001.png"]);
        // 台本の CSV（「話者,セリフ」、BOM 付き）
        var csv = Encoding.UTF8.GetString(files[ps.Script]).TrimStart('﻿');
        Assert.StartsWith("ト書き,朝の教室\r\nめたん,おはよう", csv);
    }

    [Fact]
    public void Unlinked_scene_makes_lines_from_the_cuts_without_changing_them()
    {
        var project = new StoryboardProject();
        var scene = new Scene { Name = "コンテが先" };
        var cut = new Cut { ActionText = "雨", DialogueText = "めたん「傘ある？」\nつむぎ「ない」" };
        scene.Cuts.Add(cut);
        project.Scenes.Add(scene);
        project.Renumber();

        var (manifest, _) = StoryboardPackage.Build(project, [scene], _ => null);
        var ps = manifest.Scenes[0];
        Assert.Equal(["雨", "傘ある？", "ない"], ps.Lines.Select(l => l.Text));
        Assert.Equal(["", "めたん", "つむぎ"], ps.Lines.Select(l => l.Speaker));
        Assert.Equal(0, ps.Cuts[0].FirstLine);
        Assert.Equal([0, 1, 2], ps.Cuts[0].Lines);
        Assert.Empty(cut.SourceLineIds);
        Assert.Null(ps.VoiScripterSceneId);
    }

    [Fact]
    public void Write_read_and_back_to_project()
    {
        var (project, _, scene) = LinkedProject();
        var (manifest, files) = StoryboardPackage.Build(project, [scene], c => FakePng,
            new PackageGenerator { App = "VoiScripterBoard", Version = "test" });
        var path = Path.Combine(Path.GetTempPath(), $"vsb-{Guid.NewGuid():N}{StoryboardPackage.Extension}");
        try
        {
            StoryboardPackage.Write(path, manifest, files);
            using (var zip = ZipFile.OpenRead(path))
            {
                Assert.Contains(zip.Entries, e => e.FullName == "manifest.json");
                Assert.Contains(zip.Entries, e => e.FullName == "S01_script.csv");
                Assert.Contains(zip.Entries, e => e.FullName == "images/S01_C002.png");
                // manifest は camelCase で、日本語はそのまま読める
                using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
                var json = reader.ReadToEnd();
                Assert.Contains("\"formatVersion\": 1", json);
                Assert.Contains("\"firstLine\": 2", json);
                Assert.Contains("おはよう", json);
            }

            var content = StoryboardPackage.Read(path);
            Assert.Equal(FakePng, content.File("images/S01_C001.png"));
            Assert.Equal("test", content.Manifest.Generator!.Version);

            var (script, newScene, images) = Assert.Single(StoryboardPackage.ToProject(content.Manifest));
            Assert.Equal(4, script.Lines.Count);
            Assert.Equal("b2", script.Lines[1].BlockId);
            Assert.True(script.Lines[0].IsDirection);
            Assert.Equal("scene-1", script.SourceSceneId);
            Assert.Equal(2, newScene.Cuts.Count);
            Assert.Equal([script.Lines[0].Id, script.Lines[1].Id], newScene.Cuts[0].SourceLineIds);
            Assert.Equal("めたん「おはよう」", newScene.Cuts[0].DialogueText);
            Assert.Equal("images/S01_C001.png", images[newScene.Cuts[0]]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Reading_rejects_other_zips_and_ignores_unknown_fields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vsb-{Guid.NewGuid():N}.vsbx");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var w = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                w.Write("""{"format":"something-else","formatVersion":1}""");
            }
            Assert.Throws<InvalidDataException>(() => StoryboardPackage.Read(path));

            File.Delete(path);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var w = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                w.Write("""{"format":"voiscripter-storyboard","formatVersion":2,"future":{"x":1},"scenes":[{"name":"A","lines":[{"kind":"dialogue","speaker":"めたん","text":"やあ","extra":true}],"cuts":[{"number":1,"firstLine":0,"lines":[0]}]}]}""");
            }
            var content = StoryboardPackage.Read(path);
            Assert.Equal(2, content.Manifest.FormatVersion);
            var (script, scene, _) = Assert.Single(StoryboardPackage.ToProject(content.Manifest));
            Assert.Equal("やあ", script.Lines[0].Text);
            Assert.Single(scene.Cuts);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
