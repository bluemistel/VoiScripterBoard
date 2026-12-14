using System.Text.Json.Nodes;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Storage;
using VoiScripterBoard.Core.Ymmp;

namespace VoiScripterBoard.Core.Tests;

public class DirectionTests
{
    private static readonly ProjectVideoSettings Video = new();

    private static Cut ManualCut(int number, int ms)
    {
        var c = new Cut { Number = number };
        c.Time.ManualDurationMs = ms;
        return c;
    }

    private static List<JsonObject> Items(JsonObject doc) =>
        doc["Timelines"]![0]!["Items"]!.AsArray().Select(i => i!.AsObject()).ToList();

    private static bool Is(JsonObject item, string type) => item["$type"]!.GetValue<string>().Contains($".{type},");

    private static double[] Values(JsonObject item, string key) =>
        item[key]!["Values"]!.AsArray().Select(v => v!["Value"]!.GetValue<double>()).ToArray();

    [Fact]
    public void Pan_with_move_end_writes_keyframe_and_easing()
    {
        // 3840×1080 の左端から右端へ、4秒のカットの 75% で止まる
        var cut = ManualCut(1, 4000);
        cut.Camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(2880, 540, 1920), 0.75, CameraEasing.EaseOut);
        var doc = YmmpWriter.Build([new YmmpScene("s", [new YmmpCut(cut, "a.png", 3840, 1080)])], Video, new YmmpExportOptions(), "x.ymmp").Document;
        var image = Items(doc).Single(i => Is(i, "ImageItem"));

        Assert.Equal(120, image["Length"]!.GetValue<long>());
        Assert.Equal([90L], image["KeyFrames"]!["Frames"]!.AsArray().Select(f => f!.GetValue<long>()));
        Assert.Equal(1, image["KeyFrames"]!["Count"]!.GetValue<int>());
        Assert.Equal([960.0, -960.0, -960.0], Values(image, "X"));
        Assert.Equal("Sine_Out", image["X"]!["AnimationType"]!.GetValue<string>());
        Assert.Equal([100.0, 100.0, 100.0], Values(image, "Zoom"));
        Assert.Equal("なし", image["Zoom"]!["AnimationType"]!.GetValue<string>());
    }

    [Fact]
    public void Zoom_to_the_end_of_cut_has_no_keyframe()
    {
        var cut = ManualCut(1, 2000);
        cut.Camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(960, 540, 1600), 1.0, CameraEasing.Linear);
        var doc = YmmpWriter.Build([new YmmpScene("s", [new YmmpCut(cut, "a.png", 1920, 1080)])], Video, new YmmpExportOptions(), "x.ymmp").Document;
        var image = Items(doc).Single(i => Is(i, "ImageItem"));
        Assert.Equal(0, image["KeyFrames"]!["Count"]!.GetValue<int>());
        Assert.Equal([100.0, 120.0], Values(image, "Zoom"));
        Assert.Equal("直線移動", image["Zoom"]!["AnimationType"]!.GetValue<string>());
    }

    [Fact]
    public void Fades_and_crossfade_follow_the_sample_layout()
    {
        var c1 = ManualCut(1, 3000);
        c1.Transition = new CutTransition(TransitionIn.Fade, 0.5, FadeOut: true, OutSeconds: 0.5);
        var c2 = ManualCut(2, 4000);
        c2.Transition = new CutTransition(TransitionIn.CrossFade, 1.0);
        var c3 = ManualCut(3, 2000);
        c3.Transition = new CutTransition(TransitionIn.None, FadeOut: true, OutSeconds: 1.0);
        c3.DialogueText = "めたん「おわり」";
        var scene = new YmmpScene("s", [new(c1, "1.png", 1920, 1080), new(c2, "2.png", 1920, 1080), new(c3, "3.png", 1920, 1080)]);
        var items = Items(YmmpWriter.Build([scene], Video, new YmmpExportOptions(), "x.ymmp").Document);

        var images = items.Where(i => Is(i, "ImageItem")).ToList();
        var fx1 = images[0]["VideoEffects"]!.AsArray().Single()!;
        Assert.True(fx1["IsInEffect"]!.GetValue<bool>());
        Assert.True(fx1["IsOutEffect"]!.GetValue<bool>());
        Assert.Equal(0.5, fx1["EffectTimeSeconds"]!.GetValue<double>());
        Assert.Empty(images[1]["VideoEffects"]!.AsArray());
        var fx3 = images[2]["VideoEffects"]!.AsArray().Single()!;
        Assert.False(fx3["IsInEffect"]!.GetValue<bool>());
        Assert.True(fx3["IsOutEffect"]!.GetValue<bool>());

        // クロスフェードは2カット目の頭に、絵より上・字幕より下のレイヤーで置く
        var transition = items.Single(i => Is(i, "TransitionItem"));
        Assert.Equal(90, transition["Frame"]!.GetValue<long>());
        Assert.Equal(30, transition["Length"]!.GetValue<long>());
        Assert.Equal(1, transition["Layer"]!.GetValue<int>());
        Assert.Equal(2, items.Single(i => Is(i, "TextItem"))["Layer"]!.GetValue<int>());
    }

    [Fact]
    public void First_cut_crossfade_becomes_fade_in()
    {
        var c1 = ManualCut(1, 2000);
        c1.Transition = new CutTransition(TransitionIn.CrossFade, 0.5);
        var items = Items(YmmpWriter.Build([new YmmpScene("s", [new(c1, "1.png", 1920, 1080)])], Video, new YmmpExportOptions(), "x.ymmp").Document);
        Assert.DoesNotContain(items, i => Is(i, "TransitionItem"));
        Assert.True(items[0]["VideoEffects"]![0]!["IsInEffect"]!.GetValue<bool>());
    }

    [Fact]
    public void Camera_evaluation_interpolates_like_ymm4()
    {
        var camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(2880, 540, 1920), 0.5, CameraEasing.Linear);
        Assert.Equal(960, CameraFraming.Evaluate(camera, 3840, 1080, Video, 0).X);
        Assert.Equal(0, CameraFraming.Evaluate(camera, 3840, 1080, Video, 0.25).X, 3);
        Assert.Equal(-960, CameraFraming.Evaluate(camera, 3840, 1080, Video, 0.5).X);
        Assert.Equal(-960, CameraFraming.Evaluate(camera, 3840, 1080, Video, 0.9).X);

        Assert.Equal(1.0, CameraFraming.Ease(CameraEasing.EaseOut, 1), 6);
        Assert.True(CameraFraming.Ease(CameraEasing.EaseOut, 0.5) > 0.5);
        Assert.True(CameraFraming.Ease(CameraEasing.EaseIn, 0.5) < 0.5);
        Assert.Equal(0.5, CameraFraming.Ease(CameraEasing.EaseInOut, 0.5), 6);

        var frame = new CameraFrame(1200, 700, 1600);
        var back = CameraFraming.FromYmm(CameraFraming.ToYmm(frame, 3840, 1080, 1920), 3840, 1080, 1920);
        Assert.Equal(frame.Cx, back.Cx, 1);
        Assert.Equal(frame.Cy, back.Cy, 1);
        Assert.Equal(frame.Width, back.Width, 1);
    }

    [Fact]
    public void Clamp_keeps_frame_inside_canvas()
    {
        var f = CameraFraming.Clamp(new CameraFrame(100, 100, 3000), 3840, 1080);
        Assert.Equal(new CameraFrame(960, 540, 1920), f);
    }

    [Fact]
    public void Plan_finds_cut_by_time()
    {
        var plan = PlaybackPlan.Build([ManualCut(1, 1000), ManualCut(2, 500), ManualCut(3, 2000)]);
        Assert.Equal(3500, plan.TotalMs);
        Assert.Equal(0, plan.IndexAt(-5));
        Assert.Equal(0, plan.IndexAt(999));
        Assert.Equal(1, plan.IndexAt(1000));
        Assert.Equal(2, plan.IndexAt(1500));
        Assert.Equal(2, plan.IndexAt(99999));
        Assert.Same(plan.Cuts[0].Cut, plan.Cuts[1].Previous);
    }

    [Fact]
    public void Camera_and_transition_are_saved_with_the_project()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-dir-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = new StoryboardProject();
            var scene = new Scene();
            var cut = ManualCut(1, 1000);
            cut.Camera = new CameraMove(new CameraFrame(10, 20, 300), new CameraFrame(40, 50, 600), 0.6, CameraEasing.EaseInOut);
            cut.Transition = new CutTransition(TransitionIn.CrossFade, 0.8, true, 0.3);
            scene.Cuts.Add(cut);
            project.Scenes.Add(scene);
            ProjectStore.Save(project, dir);

            var loaded = ProjectStore.Load(dir).Scenes[0].Cuts[0];
            Assert.Equal(cut.Camera, loaded.Camera);
            Assert.Equal(cut.Transition, loaded.Transition);

            // 古いプロジェクト（項目なし）は既定値
            var json = File.ReadAllText(ProjectStore.ProjectFilePath(dir));
            var node = JsonNode.Parse(json)!;
            node["scenes"]![0]!["cuts"]![0]!.AsObject().Remove("camera");
            node["scenes"]![0]!["cuts"]![0]!.AsObject().Remove("transition");
            File.WriteAllText(ProjectStore.ProjectFilePath(dir), node.ToJsonString());
            var old = ProjectStore.Load(dir).Scenes[0].Cuts[0];
            Assert.False(old.Camera.IsSet);
            Assert.False(old.Transition.IsSet);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
