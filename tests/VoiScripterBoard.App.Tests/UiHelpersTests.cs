using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.Views;

namespace VoiScripterBoard.App.Tests;

/// <summary>画面の小さな計算（自動スクロール・カメラの秒数の目安・更新履歴）。</summary>
public class UiHelpersTests
{
    [Fact]
    public void Auto_scroll_is_faster_near_the_edge()
    {
        Assert.Equal(0, MainWindow.AutoScrollStep(300, 600));
        Assert.True(MainWindow.AutoScrollStep(2, 600) < MainWindow.AutoScrollStep(40, 600));
        Assert.True(MainWindow.AutoScrollStep(2, 600) < 0);
        Assert.True(MainWindow.AutoScrollStep(598, 600) > MainWindow.AutoScrollStep(560, 600));
        Assert.True(MainWindow.AutoScrollStep(598, 600) > 0);
        Assert.Equal(0, MainWindow.AutoScrollStep(10, 0));
    }

    [Fact]
    public void Camera_move_time_hint()
    {
        Assert.Equal("0.0秒 → 2.4秒で動く（カットの長さ 3.0秒）", CutDirectionWindow.MoveTimeText(3000, 0.8));
        Assert.Equal("0.0秒 → 3.0秒で動く（カットの長さ 3.0秒）", CutDirectionWindow.MoveTimeText(3000, 1.0));
    }

    [Fact]
    public void Cut_image_names_have_source_scene_and_cut()
    {
        var project = new VoiScripterBoard.Core.Models.StoryboardProject();
        var a = new VoiScripterBoard.Core.Models.Scene { Name = "アバン" };
        var b = new VoiScripterBoard.Core.Models.Scene { Name = "本編" };
        var c1 = new VoiScripterBoard.Core.Models.Cut { Number = 1 };
        var c2 = new VoiScripterBoard.Core.Models.Cut { Number = 2 };
        a.Cuts.Add(c1);
        b.Cuts.Add(c2);
        project.Scenes.Add(a);
        project.Scenes.Add(b);
        var exporter = new StoryboardExporter(project, p => p);
        Assert.Equal("絵コンテ_S01_C001.png", exporter.CutImageFileName("絵コンテ", c1));
        Assert.Equal("絵コンテ_S02_C002.png", exporter.CutImageFileName("絵コンテ", c2));
    }

    [Fact]
    public void Changelog_starts_from_the_release()
    {
        Assert.NotEmpty(Changelog.Entries);
        Assert.Equal("1.0.0", Changelog.Entries[^1].Version);
        Assert.All(Changelog.Entries, e => Assert.NotEmpty(e.Items));
    }
}
