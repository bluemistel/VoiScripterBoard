using System.IO.Compression;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Storage;

namespace VoiScripterBoard.Core.Tests;

public class ProjectArchiveTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static StoryboardProject ProjectWithPicture(string work)
    {
        var cut = new Cut { ActionText = "教室" };
        var rel = $"pictures/{cut.Id}/v1";
        Directory.CreateDirectory(Path.Combine(work, rel));
        File.WriteAllBytes(Path.Combine(work, rel, "layer_1.png"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(work, rel, "flat.png"), [4, 5, 6]);
        // 前の版（もう参照されていない）
        Directory.CreateDirectory(Path.Combine(work, $"pictures/{cut.Id}/v0"));
        File.WriteAllBytes(Path.Combine(work, $"pictures/{cut.Id}/v0/flat.png"), [9]);
        cut.Picture.Layers = [new PictureLayer { Name = "線画", File = rel + "/layer_1.png" }];
        cut.Picture.FlatFile = rel + "/flat.png";
        var scene = new Scene { Name = "アバン" };
        scene.Cuts.Add(cut);
        var project = new StoryboardProject { Name = "テスト" };
        project.Scenes.Add(scene);
        return project;
    }

    [Fact]
    public void Save_and_open_round_trip_with_only_referenced_pictures()
    {
        var root = TempDir();
        try
        {
            var work = Path.Combine(root, "work");
            var project = ProjectWithPicture(work);
            var file = Path.Combine(root, "out", "絵コンテ.vsboard");
            Assert.Empty(ProjectArchive.Save(project, work, file));

            using (var zip = ZipFile.OpenRead(file))
            {
                var names = zip.Entries.Select(e => e.FullName).ToList();
                Assert.Contains("project.vsb.json", names);
                Assert.Equal(3, names.Count); // json + layer + flat（古い版は入らない）
            }

            var work2 = Path.Combine(root, "work2");
            var opened = ProjectArchive.Open(file, work2);
            var cut = opened.AllCuts().Single();
            Assert.Equal("教室", cut.ActionText);
            Assert.Equal([4, 5, 6], File.ReadAllBytes(Path.Combine(work2, cut.Picture.FlatFile!)));
            Assert.False(File.Exists(file + ".tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Missing_pictures_are_reported_but_the_file_is_saved()
    {
        var root = TempDir();
        try
        {
            var work = Path.Combine(root, "work");
            var project = ProjectWithPicture(work);
            File.Delete(Path.Combine(work, project.AllCuts().Single().Picture.FlatFile!));
            var file = Path.Combine(root, "a.vsboard");
            Assert.Single(ProjectArchive.Save(project, work, file));
            Assert.True(File.Exists(file));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Entries_outside_the_work_folder_are_rejected()
    {
        var root = TempDir();
        try
        {
            var file = Path.Combine(root, "evil.vsboard");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("project.vsb.json").Open())) w.Write("{}");
                using (var w = new StreamWriter(zip.CreateEntry("../outside.txt").Open())) w.Write("x");
            }
            Assert.Throws<InvalidDataException>(() => ProjectArchive.Open(file, Path.Combine(root, "work")));
            Assert.False(File.Exists(Path.Combine(root, "outside.txt")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Old_folder_projects_are_imported_without_changing_them()
    {
        var root = TempDir();
        try
        {
            var folder = Path.Combine(root, "old");
            var project = ProjectWithPicture(folder);
            ProjectStore.Save(project, folder);
            var work = Path.Combine(root, "work");
            var imported = ProjectArchive.ImportFolder(folder, work);
            Assert.True(File.Exists(Path.Combine(work, imported.AllCuts().Single().Picture.FlatFile!)));
            Assert.True(File.Exists(ProjectStore.ProjectFilePath(folder)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Not_a_storyboard_file_is_rejected()
    {
        var root = TempDir();
        try
        {
            var file = Path.Combine(root, "x.vsboard");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create)) zip.CreateEntry("hello.txt");
            Assert.Throws<InvalidDataException>(() => ProjectArchive.Open(file, Path.Combine(root, "work")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Snapshot_history_undoes_and_redoes()
    {
        var h = new SnapshotHistory(maxEntries: 2);
        h.Reset("a");
        Assert.False(h.Record("a"));
        Assert.True(h.Record("b"));
        h.Record("c");
        h.Record("d"); // 上限 2 なので "a" は捨てられる
        Assert.Equal("c", h.Undo());
        Assert.Equal("b", h.Undo());
        Assert.Null(h.Undo());
        Assert.Equal("c", h.Redo());
        h.Record("x"); // 新しい変更でやり直しは消える
        Assert.False(h.CanRedo);
        Assert.Equal("c", h.Undo());
    }
}
