using System.Text.RegularExpressions;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Export;

public sealed record PlanCut(Cut Cut, long StartMs, long EndMs, Cut? Previous)
{
    public long DurationMs => EndMs - StartMs;

    /// <summary>このカットの中での進み具合（0〜1）。</summary>
    public double Progress(double ms) => DurationMs <= 0 ? 0 : Math.Clamp((ms - StartMs) / DurationMs, 0, 1);

    /// <summary>前のカットからクロスフェードで入るか（前のカットがあるときだけ）。</summary>
    public bool CrossFadesIn => Cut.Transition.In == TransitionIn.CrossFade && Previous is not null;

    /// <summary>黒からフェードインするか（最初のカットのクロスフェードもフェードインとして扱う）。</summary>
    public bool FadesIn => Cut.Transition.In == TransitionIn.Fade || (Cut.Transition.In == TransitionIn.CrossFade && Previous is null);

    public long InMs => Math.Min(DurationMs, (long)Math.Round(Math.Max(0, Cut.Transition.InSeconds) * 1000));

    public long OutMs => Math.Min(DurationMs, (long)Math.Round(Math.Max(0, Cut.Transition.OutSeconds) * 1000));
}

public sealed record PlanSubtitle(Cut Cut, string Text, long StartMs, long EndMs);

public sealed record PlanAudio(Cut Cut, string Path, long StartMs, long DurationMs);

public sealed class SubtitleOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>「話者「…」」の話者名とかぎかっこを外す。</summary>
    public bool WithoutSpeaker { get; set; } = true;
}

/// <summary>
/// カットを時間に並べた再生計画。プレビュー・動画書き出し・ymmp 書き出しで共通に使う。
/// カットの長さは TIME。音声は各クリップのあとに無音を入れて順に並べる。
/// 字幕は DIALOGUE の行数と音声の数が同じなら1行ずつ音声に合わせ、違えばカット全体に1つ出す。
/// </summary>
public sealed partial class PlaybackPlan
{
    public IReadOnlyList<PlanCut> Cuts { get; }
    public IReadOnlyList<PlanSubtitle> Subtitles { get; }
    public IReadOnlyList<PlanAudio> Audio { get; }
    public long TotalMs { get; }

    private PlaybackPlan(List<PlanCut> cuts, List<PlanSubtitle> subtitles, List<PlanAudio> audio)
    {
        Cuts = cuts;
        Subtitles = subtitles;
        Audio = audio;
        TotalMs = cuts.Count == 0 ? 0 : cuts[^1].EndMs;
    }

    public static PlaybackPlan Build(IEnumerable<Cut> cuts, SubtitleOptions? subtitles = null)
    {
        subtitles ??= new SubtitleOptions();
        var planCuts = new List<PlanCut>();
        var subs = new List<PlanSubtitle>();
        var audio = new List<PlanAudio>();
        long cursor = 0;
        Cut? previous = null;
        foreach (var cut in cuts)
        {
            var duration = Math.Max(1, cut.Time.TotalMs);
            var pc = new PlanCut(cut, cursor, cursor + duration, previous);
            planCuts.Add(pc);

            var clipStarts = new List<long>();
            var t = cursor;
            foreach (var clip in cut.Time.Clips)
            {
                audio.Add(new PlanAudio(cut, clip.Path, t, Math.Max(0, clip.DurationMs)));
                clipStarts.Add(t);
                t += Math.Max(0, clip.DurationMs) + Math.Max(0, cut.Time.SilenceGapMs);
            }

            if (subtitles.Enabled) AddSubtitles(subs, pc, clipStarts, subtitles);

            cursor += duration;
            previous = cut;
        }
        return new PlaybackPlan(planCuts, subs, audio);
    }

    private static void AddSubtitles(List<PlanSubtitle> subs, PlanCut pc, List<long> clipStarts, SubtitleOptions options)
    {
        var lines = SubtitleLines(pc.Cut.DialogueText, options.WithoutSpeaker);
        if (lines.Count == 0) return;
        if (lines.Count == clipStarts.Count)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var end = i == lines.Count - 1 ? pc.EndMs : clipStarts[i + 1];
                subs.Add(new PlanSubtitle(pc.Cut, lines[i], clipStarts[i], end));
            }
        }
        else
        {
            subs.Add(new PlanSubtitle(pc.Cut, string.Join("\n", lines), pc.StartMs, pc.EndMs));
        }
    }

    public static List<string> SubtitleLines(string dialogue, bool withoutSpeaker) =>
        dialogue.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => withoutSpeaker ? StripSpeaker(l) : l)
            .ToList();

    [GeneratedRegex(@"^[^「」]+?「(?<t>[\s\S]*)」$")]
    private static partial Regex SpeakerLine();

    /// <summary>「ずんだもん「こんにちは」」→「こんにちは」。形式が違えばそのまま。</summary>
    public static string StripSpeaker(string line)
    {
        var m = SpeakerLine().Match(line);
        return m.Success ? m.Groups["t"].Value : line;
    }

    /// <summary>その時刻のカットの位置。範囲外なら最初か最後。</summary>
    public int IndexAt(double ms)
    {
        if (Cuts.Count == 0) return -1;
        int lo = 0, hi = Cuts.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Cuts[mid].StartMs <= ms) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>そのカットの開始時刻（プレビューで選んだカットから再生するため）。</summary>
    public long StartOf(Cut cut) => Cuts.FirstOrDefault(c => c.Cut == cut)?.StartMs ?? 0;
}
