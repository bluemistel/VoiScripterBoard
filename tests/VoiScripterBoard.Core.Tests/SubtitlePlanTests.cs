using System.Text.Json.Nodes;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Ymmp;

namespace VoiScripterBoard.Core.Tests;

/// <summary>1カットに複数の台詞があるときの字幕（1行ずつ）と、字幕の見た目。</summary>
public class SubtitlePlanTests
{
    private static readonly TimingDefaults Timing = new(LineWaitMs: 2000, SilenceGapMs: 300);
    private static readonly ProjectVideoSettings Video = new() { Width = 1920, Height = 1080, Fps = 30 };

    [Fact]
    public void Lines_without_audio_are_shown_one_by_one()
    {
        var cut = new Cut { DialogueText = "めたん「やあ」\nずんだもん「おはようなのだ」\nト書きっぽい行" };
        var plan = PlaybackPlan.Build([cut], new SubtitleOptions(), Timing);

        Assert.Equal(6000, plan.TotalMs);
        Assert.Equal(
            [("やあ", 0L, 2000L, "めたん"), ("おはようなのだ", 2000L, 4000L, "ずんだもん"), ("ト書きっぽい行", 4000L, 6000L, (string?)null)],
            plan.Subtitles.Select(s => (s.Text, s.StartMs, s.EndMs, s.Speaker)));
    }

    [Fact]
    public void Lines_follow_their_audio_and_extra_lines_wait()
    {
        var first = new Cut { DialogueText = "めたん「前のカット」" };
        first.Time.ManualDurationMs = 1000;
        var cut = new Cut { DialogueText = "めたん「一つ目」\nずんだもん「二つ目」\nめたん「三つ目（音声なし）」" };
        cut.Time.AddClip(new AudioClip("a.wav", 1200));
        cut.Time.AddClip(new AudioClip("b.wav", 800));

        var plan = PlaybackPlan.Build([first, cut], new SubtitleOptions { WithoutSpeaker = false }, Timing);

        // 音声1 + 余韻 + 音声2 + 余韻 + 待ち時間
        Assert.Equal(1000 + 1200 + 300 + 800 + 300 + 2000, plan.TotalMs);
        Assert.Equal([1000L, 2500L], plan.Audio.Select(a => a.StartMs));
        var subs = plan.Subtitles.Where(s => s.Cut == cut).ToList();
        Assert.Equal(["めたん「一つ目」", "ずんだもん「二つ目」", "めたん「三つ目（音声なし）」"], subs.Select(s => s.Text));
        Assert.Equal([1000L, 2500L, 3600L], subs.Select(s => s.StartMs));
        Assert.Equal(plan.TotalMs, subs[^1].EndMs);
    }

    [Fact]
    public void Extra_audio_keeps_the_last_line_on_screen()
    {
        var cut = new Cut { DialogueText = "めたん「一つだけ」" };
        cut.Time.AddClip(new AudioClip("a.wav", 1000));
        cut.Time.AddClip(new AudioClip("b.wav", 1000));
        var plan = PlaybackPlan.Build([cut], new SubtitleOptions(), Timing);

        var sub = Assert.Single(plan.Subtitles);
        Assert.Equal((0L, 2600L), (sub.StartMs, sub.EndMs));
    }

    [Fact]
    public void Outline_uses_the_speaker_color()
    {
        var colors = new Dictionary<string, string> { ["めたん"] = "#FF66AA", ["壊れた色"] = "pink" };
        var style = new SubtitleStyle { OutlineColor = "#FFFFFF" };
        Assert.Equal("#FF66AA", style.OutlineFor("めたん", colors));
        Assert.Equal("#FFFFFF", style.OutlineFor("ずんだもん", colors));
        Assert.Equal("#FFFFFF", style.OutlineFor("壊れた色", colors));
        Assert.Equal("#FFFFFF", style.OutlineFor(null, colors));
        style.OutlineFromSpeaker = false;
        Assert.Equal("#FFFFFF", style.OutlineFor("めたん", colors));

        Assert.Equal("#FFFF66AA", SubtitleStyle.ToArgb("#ff66aa", "#000000"));
        Assert.Equal("#80112233", SubtitleStyle.ToArgb("#80112233", "#000000"));
        Assert.Equal("#FFFFFFFF", SubtitleStyle.ToArgb("#FFF", "#000000"));
        Assert.Equal("#FF000000", SubtitleStyle.ToArgb("nope", "#000000"));
    }

    [Fact]
    public void Ymmp_text_items_get_the_style()
    {
        var cut = new Cut { DialogueText = "めたん「やあ」\nずんだもん「おはよう」" };
        var options = new YmmpExportOptions
        {
            Style = new SubtitleStyle { FontFamily = "メイリオ", FontSize = 72, TextColor = "#112233", OutlineColor = "#EEEEEE", BottomOffset = 100 },
            SpeakerColors = new Dictionary<string, string> { ["めたん"] = "#FF66AA" },
            Timing = Timing,
        };
        var doc = YmmpWriter.Build([new YmmpScene("s", [new YmmpCut(cut, "a.png", 1920, 1080)])], Video, options, "x.ymmp").Document;
        var texts = doc["Timelines"]![0]!["Items"]!.AsArray()
            .Where(i => i!["$type"]!.GetValue<string>().Contains("TextItem"))
            .Select(i => i!.AsObject()).ToList();

        Assert.Equal(2, texts.Count);
        Assert.Equal(["やあ", "おはよう"], texts.Select(t => t["Text"]!.GetValue<string>()));
        Assert.All(texts, t => Assert.Equal("メイリオ", t["Font"]!.GetValue<string>()));
        Assert.All(texts, t => Assert.Equal("#FF112233", t["FontColor"]!.GetValue<string>()));
        Assert.Equal(["#FFFF66AA", "#FFEEEEEE"], texts.Select(t => t["StyleColor"]!.GetValue<string>()));
        Assert.All(texts, t => Assert.Equal(72, Value(t, "FontSize")));
        Assert.All(texts, t => Assert.Equal(540 - 100, Value(t, "Y")));
        // 1行目は 0〜2秒、2行目は 2〜4秒（30fps）
        Assert.Equal([(0L, 60L), (60L, 60L)], texts.Select(t => (t["Frame"]!.GetValue<long>(), t["Length"]!.GetValue<long>())));
    }

    private static double Value(JsonObject item, string key) => item[key]!["Values"]![0]!["Value"]!.GetValue<double>();
}
