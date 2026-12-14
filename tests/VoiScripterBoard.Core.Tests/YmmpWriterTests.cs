using System.Text;
using System.Text.Json.Nodes;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Ymmp;

namespace VoiScripterBoard.Core.Tests;

public class YmmpWriterTests
{
    private static readonly ProjectVideoSettings Video = new() { Fps = 30, Width = 1920, Height = 1080 };

    /// <summary>C1: 音声なし 3秒 / C2: 音声 1.0秒 + 1.5秒（無音 300ms）= 3.1秒、セリフ2行。</summary>
    private static List<YmmpScene> SampleScenes()
    {
        var c1 = new Cut { Number = 1, ActionText = "教室。", DialogueText = "" };
        c1.Time.ManualDurationMs = 3000;
        var c2 = new Cut { Number = 2, DialogueText = "ずんだもん「こんにちは」\n四国めたん「よろしくね」" };
        c2.Time.AddClip(new AudioClip(@"C:\voice\001.wav", 1000));
        c2.Time.AddClip(new AudioClip(@"C:\voice\002.wav", 1500));
        var c3 = new Cut { Number = 3, DialogueText = "ト書きだけ" };
        c3.Time.ManualDurationMs = 1000;
        return
        [
            new YmmpScene("アバン", [new YmmpCut(c1, @"C:\out\C001.png", 1920, 1080), new YmmpCut(c2, @"C:\out\C002.png", 3840, 1080)]),
            new YmmpScene("本編", [new YmmpCut(c3, @"C:\out\C003.png", 1920, 1080)]),
        ];
    }

    private static List<JsonObject> Items(JsonObject timeline) => timeline["Items"]!.AsArray().Select(i => i!.AsObject()).ToList();

    private static string TypeOf(JsonObject item) => item["$type"]!.GetValue<string>();

    private static double Value(JsonObject item, string key) => item[key]!["Values"]![0]!["Value"]!.GetValue<double>();

    [Fact]
    public void Places_images_audio_and_subtitles_by_cut_time()
    {
        var result = YmmpWriter.Build(SampleScenes(), Video, new YmmpExportOptions(), @"C:\out\test.ymmp");
        var timeline = result.Document["Timelines"]![0]!.AsObject();
        var items = Items(timeline);

        var images = items.Where(i => TypeOf(i).Contains(".ImageItem,")).ToList();
        Assert.Equal([0L, 90L, 183L], images.Select(i => i["Frame"]!.GetValue<long>()));
        Assert.Equal([90L, 93L, 30L], images.Select(i => i["Length"]!.GetValue<long>()));
        Assert.All(images, i => Assert.Equal(0, i["Layer"]!.GetValue<int>()));
        Assert.Equal(@"C:\out\C002.png", images[1]["FilePath"]!.GetValue<string>());

        // 字幕はレイヤー1、音声はレイヤー2。2本目の音声は 3000 + 1000 + 300 = 4300ms = 129 フレーム目から
        var audio = items.Where(i => TypeOf(i).Contains(".AudioItem,")).ToList();
        Assert.Equal([90L, 129L], audio.Select(i => i["Frame"]!.GetValue<long>()));
        Assert.Equal([30L, 45L], audio.Select(i => i["Length"]!.GetValue<long>()));
        Assert.All(audio, i => Assert.Equal(2, i["Layer"]!.GetValue<int>()));

        // セリフが2行・音声が2本なので1行ずつ音声に合わせる。話者名は外す
        var texts = items.Where(i => TypeOf(i).Contains(".TextItem,")).ToList();
        Assert.Equal(["こんにちは", "よろしくね", "ト書きだけ"], texts.Select(i => i["Text"]!.GetValue<string>()));
        Assert.Equal([90L, 129L, 183L], texts.Select(i => i["Frame"]!.GetValue<long>()));
        Assert.Equal(183L, texts[1]["Frame"]!.GetValue<long>() + texts[1]["Length"]!.GetValue<long>());
        Assert.All(texts, i => Assert.Equal(1, i["Layer"]!.GetValue<int>()));

        Assert.Equal(213L, timeline["Length"]!.GetValue<long>());
        Assert.Equal(2, timeline["MaxLayer"]!.GetValue<int>());
        Assert.Equal(30, timeline["VideoInfo"]!["FPS"]!.GetValue<int>());
        // テスト用の音声パスは存在しないので2件の注意が出る
        Assert.Equal(2, result.Warnings.Count);
    }

    [Fact]
    public void Wide_canvas_is_framed_at_center_with_zoom_100()
    {
        var result = YmmpWriter.Build(SampleScenes(), Video, new YmmpExportOptions(), "x.ymmp");
        var images = Items(result.Document["Timelines"]![0]!.AsObject()).Where(i => TypeOf(i).Contains(".ImageItem,")).ToList();
        Assert.Equal(100, Value(images[1], "Zoom"));
        Assert.Equal(0, Value(images[1], "X"));
        Assert.Equal(0, Value(images[1], "Y"));
    }

    [Fact]
    public void Per_scene_mode_makes_one_timeline_per_scene()
    {
        var options = new YmmpExportOptions { TimelineMode = YmmpTimelineMode.PerScene, IncludeSubtitles = false };
        var doc = YmmpWriter.Build(SampleScenes(), Video, options, "x.ymmp").Document;
        var timelines = doc["Timelines"]!.AsArray();
        Assert.Equal(["アバン", "本編"], timelines.Select(t => t!["Name"]!.GetValue<string>()));
        Assert.Equal(183L, timelines[0]!["Length"]!.GetValue<long>());
        Assert.Equal(30L, timelines[1]!["Length"]!.GetValue<long>());
        // 字幕なしなら音声はレイヤー1。本編は画像だけ
        Assert.Equal(1, timelines[0]!["MaxLayer"]!.GetValue<int>());
        Assert.Equal(0, timelines[1]!["MaxLayer"]!.GetValue<int>());
        Assert.DoesNotContain(Items(timelines[0]!.AsObject()), i => TypeOf(i).Contains(".TextItem,"));
        Assert.NotEqual(timelines[0]!["ID"]!.GetValue<string>(), timelines[1]!["ID"]!.GetValue<string>());
    }

    [Fact]
    public void Items_have_the_same_keys_as_the_sample_ymmp()
    {
        // YMM4 で作ったサンプル（個人のパスが入るので Git では管理しない）を samples/ に置いたときだけ比べる
        var samplePath = SamplePath();
        if (samplePath is null) return;
        var sample = JsonNode.Parse(File.ReadAllText(samplePath, Encoding.UTF8))!.AsObject();
        var sampleTimeline = sample["Timelines"]![0]!.AsObject();
        var sampleItems = Items(sampleTimeline);

        var doc = YmmpWriter.Build(SampleScenes(), Video, new YmmpExportOptions(), "x.ymmp").Document;
        var timeline = doc["Timelines"]![0]!.AsObject();

        Assert.Equal(sampleTimeline.Select(kv => kv.Key), timeline.Select(kv => kv.Key));
        foreach (var item in Items(timeline))
        {
            var type = TypeOf(item);
            var expected = sampleItems.First(i => TypeOf(i) == type);
            Assert.Equal(expected.Select(kv => kv.Key), item.Select(kv => kv.Key));
            // YMM4（Newtonsoft.Json）は $type が先頭にないと型を読めない
            Assert.Equal("$type", item.First().Key);
        }
        foreach (var key in new[] { "FilePath", "SelectedTimelineIndex", "Timelines", "Characters", "CollapsedGroups" })
            Assert.True(doc.ContainsKey(key), key);
    }

    [Fact]
    public void Saves_utf8_with_bom_and_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vsb-{Guid.NewGuid():N}.ymmp");
        try
        {
            var doc = YmmpWriter.Build(SampleScenes(), Video, new YmmpExportOptions(), path).Document;
            YmmpWriter.Save(doc, path);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.Contains("こんにちは", text);
            Assert.DoesNotContain("\n", text);
            Assert.NotNull(JsonNode.Parse(text));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("ずんだもん「こんにちは」", "こんにちは")]
    [InlineData("「独り言」", "「独り言」")]
    [InlineData("ト書きのような行", "ト書きのような行")]
    [InlineData("めたん「『引用』と「入れ子」」", "『引用』と「入れ子」")]
    public void Strips_speaker_name(string line, string expected) => Assert.Equal(expected, YmmpWriter.StripSpeaker(line));

    [Fact]
    public void Ms_to_frame_rounds_to_nearest()
    {
        Assert.Equal(0, YmmpWriter.MsToFrame(16, 30));
        Assert.Equal(1, YmmpWriter.MsToFrame(17, 30));
        Assert.Equal(93, YmmpWriter.MsToFrame(3100, 30));
        Assert.Equal(186, YmmpWriter.MsToFrame(3100, 60));
    }

    [Fact]
    public void Type_is_the_first_key_of_every_item()
    {
        // YMM4（Newtonsoft.Json）は $type が先頭にないと型を読めない
        var doc = YmmpWriter.Build(SampleScenes(), Video, new YmmpExportOptions(), "x.ymmp").Document;
        Assert.All(Items(doc["Timelines"]![0]!.AsObject()), i => Assert.Equal("$type", i.First().Key));
    }

    /// <summary>samples/ にある最初の .ymmp。なければ null。</summary>
    private static string? SamplePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VoiScripterBoard.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var samples = Path.Combine(dir!.FullName, "samples");
        return Directory.Exists(samples) ? Directory.EnumerateFiles(samples, "*.ymmp").Order().FirstOrDefault() : null;
    }
}

public class CameraFramingTests
{
    [Theory]
    [InlineData(1920, 1080, 1920)]
    [InlineData(3840, 1080, 1920)]
    [InlineData(1920, 2160, 1920)]
    [InlineData(2880, 1620, 2880)]
    [InlineData(1080, 1920, 1080)]
    public void Default_frame_is_largest_16_9_in_canvas(int w, int h, double expectedWidth)
    {
        var f = CameraFraming.DefaultFrame(w, h);
        Assert.Equal(expectedWidth, f.Width, 3);
        Assert.Equal(w / 2.0, f.Cx);
        Assert.Equal(h / 2.0, f.Cy);
    }

    [Fact]
    public void Converts_frame_to_ymm_position_and_zoom()
    {
        // 1.5倍の絵の全体を見せる → 66.667%
        var whole = CameraFraming.ToYmm(CameraFraming.DefaultFrame(2880, 1620), 2880, 1620, 1920);
        Assert.Equal(new YmmTransform(0, 0, 66.667), whole);

        // 横長の絵の左半分を見せる → 絵を右へ 960px
        var left = CameraFraming.ToYmm(new CameraFrame(960, 540, 1920), 3840, 1080, 1920);
        Assert.Equal(new YmmTransform(960, 0, 100), left);

        // 半分の幅の枠（2倍ズーム）で右下寄り → 左上へずらす
        var zoomed = CameraFraming.ToYmm(new CameraFrame(1440, 810, 960), 1920, 1080, 1920);
        Assert.Equal(new YmmTransform(-960, -540, 200), zoomed);
    }
}

public class SimplePdfWriterTests
{
    [Fact]
    public void Writes_pages_with_valid_xref()
    {
        // 1x1 の JPEG（中身は検証しないので最小のマーカーだけ）
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xD9];
        using var ms = new MemoryStream();
        SimplePdfWriter.Write(ms, [new(jpeg, 1, 1), new(jpeg, 1, 1)], "絵コンテ");
        var bytes = ms.ToArray();
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.EndsWith("%%EOF\n", text);

        // xref の各オフセットが「n 0 obj」を指していること
        var xrefStart = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        var lines = text[xrefStart..].Split('\n');
        Assert.Equal("xref", lines[0]);
        var count = int.Parse(lines[1].Split(' ')[1]);
        Assert.Equal(10, count); // 0番 + Catalog/Pages/Info + 2ページ × 3
        for (var id = 1; id < count; id++)
        {
            var offset = int.Parse(lines[2 + id][..10]);
            Assert.StartsWith($"{id} 0 obj", text[offset..]);
        }
    }
}
