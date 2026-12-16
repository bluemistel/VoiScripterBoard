using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Ymmp;

public enum YmmpTimelineMode
{
    /// <summary>選んだシーンを1本のタイムラインにつなげる。</summary>
    Joined,

    /// <summary>シーンごとに別のタイムラインにする。</summary>
    PerScene,
}

public sealed class YmmpExportOptions
{
    public YmmpTimelineMode TimelineMode { get; set; } = YmmpTimelineMode.Joined;

    /// <summary>DIALOGUE を字幕（テキストアイテム）として入れる。</summary>
    public bool IncludeSubtitles { get; set; } = true;

    /// <summary>字幕から「話者「…」」の話者名とかぎかっこを外す。</summary>
    public bool SubtitleWithoutSpeaker { get; set; } = true;

    /// <summary>字幕の見た目（フォント・大きさ・色・位置）。</summary>
    public SubtitleStyle Style { get; set; } = new();

    /// <summary>話者名 → 色。縁取りを話者の色にするときに使う。</summary>
    public IReadOnlyDictionary<string, string>? SpeakerColors { get; set; }

    /// <summary>待ち時間・余韻。null ならアプリの設定（<see cref="CutTiming.Defaults"/>）。</summary>
    public TimingDefaults? Timing { get; set; }
}

/// <summary>書き出す1カット。画像は呼び出し側で用意したファイル（キャンバス全体の絵）。</summary>
public sealed record YmmpCut(Cut Cut, string ImagePath, int CanvasWidth, int CanvasHeight);

public sealed record YmmpScene(string Name, IReadOnlyList<YmmpCut> Cuts);

public sealed record YmmpBuildResult(JsonObject Document, IReadOnlyList<string> Warnings);

/// <summary>
/// 絵コンテを YMM4 のプロジェクト（.ymmp）にする。
/// レイヤーは下から「カットの絵」「字幕」「音声」。カットの長さは TIME（音声＋無音、なければ手入力の長さ）。
/// </summary>
public static class YmmpWriter
{
    private const int ImageLayer = 0;

    public static YmmpBuildResult Build(IReadOnlyList<YmmpScene> scenes, ProjectVideoSettings video, YmmpExportOptions options, string filePath, string timelineName = "メイン")
    {
        var warnings = new List<string>();
        var timelines = new JsonArray();

        if (options.TimelineMode == YmmpTimelineMode.PerScene)
        {
            foreach (var scene in scenes)
                timelines.Add(BuildTimeline(scene.Name, [scene], video, options, warnings));
        }
        else
        {
            timelines.Add(BuildTimeline(timelineName, scenes, video, options, warnings));
        }

        var doc = new JsonObject
        {
            ["FilePath"] = filePath,
            ["SelectedTimelineIndex"] = 0,
            ["Timelines"] = timelines,
            ["Characters"] = new JsonArray(),
            ["CollapsedGroups"] = new JsonArray(),
        };
        return new YmmpBuildResult(doc, warnings);
    }

    /// <summary>YMM4 と同じく UTF-8（BOM 付き）の詰めた JSON で保存する。</summary>
    public static void Save(JsonObject document, string path)
    {
        var tmp = path + ".tmp";
        var json = document.ToJsonString(new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.Move(tmp, path, overwrite: true);
    }

    public static long MsToFrame(long ms, int fps) => (long)Math.Round(ms * (double)fps / 1000.0, MidpointRounding.AwayFromZero);

    private static JsonObject BuildTimeline(string name, IReadOnlyList<YmmpScene> scenes, ProjectVideoSettings video, YmmpExportOptions options, List<string> warnings)
    {
        var fps = Math.Max(1, video.Fps);
        var cuts = scenes.SelectMany(s => s.Cuts).ToList();
        var byCut = cuts.ToDictionary(c => c.Cut);
        var plan = PlaybackPlan.Build(cuts.Select(c => c.Cut),
            new SubtitleOptions { Enabled = options.IncludeSubtitles, WithoutSpeaker = options.SubtitleWithoutSpeaker }, options.Timing);

        // レイヤー: 絵 → 場面切り替え（クロスフェード）→ 字幕 → 音声。場面切り替えは下のレイヤーにだけ効く
        var next = ImageLayer + 1;
        var transitionLayer = plan.Cuts.Any(c => c.CrossFadesIn) ? next++ : -1;
        var textLayer = plan.Subtitles.Count > 0 ? next++ : -1;
        var audioLayer = plan.Audio.Count > 0 ? next : -1;

        long F(long ms) => MsToFrame(ms, fps);

        var items = new JsonArray();
        foreach (var pc in plan.Cuts)
        {
            var startF = F(pc.StartMs);
            var endF = Math.Max(startF + 1, F(pc.EndMs));
            items.Add(ImageItem(byCut[pc.Cut], pc, video, startF, endF - startF));
            if (pc.CrossFadesIn)
            {
                var len = Math.Clamp(F(pc.InMs), 1, endF - startF);
                items.Add(TransitionItem(startF, len, transitionLayer));
            }
        }

        foreach (var sub in plan.Subtitles)
        {
            var s = F(sub.StartMs);
            items.Add(TextItem(sub, s, Math.Max(1, F(sub.EndMs) - s), textLayer, video, options));
        }

        foreach (var a in plan.Audio)
        {
            var path = NormalizePath(a.Path);
            if (!File.Exists(path)) warnings.Add($"C{a.Cut.Number}: 音声が見つかりません: {path}");
            var s = F(a.StartMs);
            items.Add(AudioItem(path, s, Math.Max(1, F(a.StartMs + a.DurationMs) - s), audioLayer));
        }

        var lastFrame = items.Select(i => i!["Frame"]!.GetValue<long>() + i["Length"]!.GetValue<long>()).DefaultIfEmpty(0).Max();
        var maxLayer = items.Select(i => i!["Layer"]!.GetValue<int>()).DefaultIfEmpty(0).Max();

        var timeline = YmmpTemplates.Timeline();
        timeline["ID"] = Guid.NewGuid().ToString();
        timeline["Name"] = name;
        var info = timeline["VideoInfo"]!.AsObject();
        info["FPS"] = fps;
        info["Width"] = video.Width;
        info["Height"] = video.Height;
        timeline["Items"] = items;
        timeline["CurrentFrame"] = 0;
        timeline["Length"] = lastFrame;
        timeline["MaxLayer"] = maxLayer;
        return timeline;
    }

    private static JsonObject ImageItem(YmmpCut c, PlanCut pc, ProjectVideoSettings video, long frame, long length)
    {
        var item = YmmpTemplates.ImageItem();
        item["FilePath"] = NormalizePath(c.ImagePath);
        var camera = c.Cut.Camera;
        var (a, b) = CameraFraming.Endpoints(camera, c.CanvasWidth, c.CanvasHeight, video);
        if (camera.IsMoving)
        {
            // 動きの終わり（MoveEnd）がカットの途中ならキーフレームを1つ置き、そこから先は止める
            var keyFrame = (long)Math.Round(length * Math.Clamp(camera.MoveEnd, 0, 1));
            var type = CameraFraming.YmmAnimationType(camera.Easing);
            if (keyFrame > 0 && keyFrame < length)
            {
                item["KeyFrames"] = new JsonObject { ["Frames"] = new JsonArray(keyFrame), ["Count"] = 1 };
                SetValues(item, "X", type, a.X, b.X, b.X);
                SetValues(item, "Y", type, a.Y, b.Y, b.Y);
                SetValues(item, "Zoom", type, a.Zoom, b.Zoom, b.Zoom);
            }
            else
            {
                SetValues(item, "X", type, a.X, b.X);
                SetValues(item, "Y", type, a.Y, b.Y);
                SetValues(item, "Zoom", type, a.Zoom, b.Zoom);
            }
        }
        else
        {
            SetValue(item, "X", a.X);
            SetValue(item, "Y", a.Y);
            SetValue(item, "Zoom", a.Zoom);
        }

        // フェードイン・フェードアウト（秒数が同じなら1つの効果にまとめる）
        var effects = new JsonArray();
        var t = c.Cut.Transition;
        var inSec = pc.FadesIn ? t.InSeconds : (double?)null;
        var outSec = t.FadeOut ? t.OutSeconds : (double?)null;
        if (inSec is { } i && outSec is { } o && Math.Abs(i - o) < 1e-6)
        {
            effects.Add(FadeEffect(true, true, i));
        }
        else
        {
            if (inSec is { } i2) effects.Add(FadeEffect(true, false, i2));
            if (outSec is { } o2) effects.Add(FadeEffect(false, true, o2));
        }
        item["VideoEffects"] = effects;

        Place(item, frame, length, ImageLayer);
        item["Remark"] = $"C{c.Cut.Number}";
        return item;
    }

    private static JsonObject FadeEffect(bool fadeIn, bool fadeOut, double seconds)
    {
        var fx = YmmpTemplates.InOutFadeEffect();
        fx["IsInEffect"] = fadeIn;
        fx["IsOutEffect"] = fadeOut;
        fx["EffectTimeSeconds"] = Math.Round(Math.Max(0, seconds), 3);
        return fx;
    }

    private static JsonObject TransitionItem(long frame, long length, int layer)
    {
        var item = YmmpTemplates.TransitionItem();
        Place(item, frame, length, layer);
        item["Remark"] = "クロスフェード";
        return item;
    }

    private static JsonObject AudioItem(string path, long frame, long length, int layer)
    {
        var item = YmmpTemplates.AudioItem();
        item["FilePath"] = path;
        Place(item, frame, length, layer);
        return item;
    }

    /// <summary>「ずんだもん「こんにちは」」→「こんにちは」。形式が違えばそのまま。</summary>
    public static string StripSpeaker(string line) => PlaybackPlan.StripSpeaker(line);

    private static JsonObject TextItem(PlanSubtitle sub, long frame, long length, int layer, ProjectVideoSettings video, YmmpExportOptions options)
    {
        var item = YmmpTemplates.TextItem();
        var style = options.Style;
        var text = sub.Text;
        var scale = video.Height / 1080.0;
        var fontSize = Math.Round(Math.Max(1, style.FontSize) * scale, 1);
        var lineCount = text.Split('\n').Length;
        // 既定はサンプルと同じく画面下寄り（中心が下から 59.6px）。複数行は中央揃えなので上にずらす
        var y = Math.Round((540 - style.BottomOffset) * scale - (lineCount - 1) * fontSize * 1.13 / 2, 1);
        item["Text"] = text;
        item["Font"] = style.FontFamily;
        item["FontColor"] = SubtitleStyle.ToArgb(style.TextColor, "#000000");
        item["StyleColor"] = SubtitleStyle.ToArgb(style.OutlineFor(sub.Speaker, options.SpeakerColors), "#FFFFFF");
        SetValue(item, "FontSize", fontSize);
        SetValue(item, "MaxWidth", video.Width);
        SetValue(item, "Y", y);
        Place(item, frame, length, layer);
        return item;
    }

    private static void Place(JsonObject item, long frame, long length, int layer)
    {
        item["Frame"] = frame;
        item["Length"] = Math.Max(1, length);
        item["Layer"] = layer;
    }

    /// <summary>YMM4 に渡すパスは区切りを「\」にそろえた絶対パスにする。</summary>
    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>アニメーションしない値（Values が1つ）を設定する。</summary>
    private static void SetValue(JsonObject item, string key, double value)
    {
        var anim = item[key]!.AsObject();
        anim["Values"] = new JsonArray(new JsonObject { ["Value"] = value });
    }

    /// <summary>キーフレームで動く値。Values の数はキーフレーム数 + 2（開始・各キーフレーム・終了）。</summary>
    private static void SetValues(JsonObject item, string key, string animationType, params double[] values)
    {
        var anim = item[key]!.AsObject();
        anim["Values"] = new JsonArray(values.Select(v => (JsonNode)new JsonObject { ["Value"] = v }).ToArray());
        anim["AnimationType"] = values.Distinct().Count() > 1 ? animationType : "なし";
    }
}
