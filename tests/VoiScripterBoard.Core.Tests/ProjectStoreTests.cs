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
            var scene = new Scene { Name = "アバン" };
            foreach (var l in ScriptImporter.Parse("ト書き,朝\nずんだもん,おはよう\n")) scene.Lines.Add(l);
            var cut = CutBuilder.Create(scene.Lines);
            cut.Time.AddClip(new AudioClip(@"C:\voice\a.wav", 1500));
            cut.Picture.CanvasWidth = 3840;
            cut.Picture.FlatFile = "pictures/x/flat.png";
            scene.Cuts.Add(cut);
            var project = new StoryboardProject { Name = "テスト", Scenes = [scene] };
            project.SpeakerColors["ずんだもん"] = "#00FF00";

            ProjectStore.Save(project, folder);
            var loaded = ProjectStore.Load(folder);

            var s = Assert.Single(loaded.Scenes);
            Assert.Equal("アバン", s.Name);
            Assert.Equal(2, s.Lines.Count);
            Assert.Equal(ScriptLineKind.Dialogue, s.Lines[1].Kind);
            var c = Assert.Single(s.Cuts);
            Assert.Equal(1, c.Number);
            Assert.Equal("ずんだもん「おはよう」", c.DialogueText);
            Assert.Equal(3840, c.Picture.CanvasWidth);
            Assert.False(c.Picture.IsEmpty);
            Assert.Equal(1500 + 300, c.Time.TotalMs);
            Assert.Equal(s.Lines.Select(l => l.Id), c.SourceLineIds);
            Assert.Equal("#00FF00", loaded.SpeakerColors["ずんだもん"]);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
