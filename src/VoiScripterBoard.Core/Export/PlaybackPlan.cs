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

/// <summary>字幕1つ（DIALOGUE の1行）。Speaker は「話者「…」」の形から読んだ話者名（読めなければ null）。</summary>
public sealed record PlanSubtitle(Cut Cut, string Text, long StartMs, long EndMs, string? Speaker = null);

public sealed record PlanAudio(Cut Cut, string Path, long StartMs, long DurationMs);

public sealed class SubtitleOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>「話者「…」」の話者名とかぎかっこを外す。</summary>
    public bool WithoutSpeaker { get; set; } = true;
}

/// <summary>
/// カットを時間に並べた再生計画。プレビュー・動画書き出し・ymmp 書き出しで共通に使う。
/// カットの中は台詞ごとに区切る（<see cref="CutTiming.Slots"/>）。i 番目の台詞には i 番目の音声を合わせ、
/// 音声のない台詞は待ち時間だけ出す。字幕は1行ずつ順に出し、最後の行はカットの終わりまで出す。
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

    public static PlaybackPlan Build(IEnumerable<Cut> cuts, SubtitleOptions? subtitles = null, TimingDefaults? timing = null)
    {
        subtitles ??= new SubtitleOptions();
        timing ??= CutTiming.Defaults;
        var planCuts = new List<PlanCut>();
        var subs = new List<PlanSubtitle>();
        var audio = new List<PlanAudio>();
        long cursor = 0;
        Cut? previous = null;
        foreach (var cut in cuts)
        {
            var slots = CutTiming.Slots(cut, timing);
            var duration = Math.Max(1, slots.Sum(x => x.DurationMs));
            var pc = new PlanCut(cut, cursor, cursor + duration, previous);
            planCuts.Add(pc);

            foreach (var slot in slots)
            {
                if (slot.Clip is { } clip) audio.Add(new PlanAudio(cut, clip.Path, cursor + slot.StartMs, Math.Max(0, clip.DurationMs)));
            }

            if (subtitles.Enabled) AddSubtitles(subs, pc, slots, subtitles);

            cursor += duration;
            previous = cut;
        }
        return new PlaybackPlan(planCuts, subs, audio);
    }

    private static void AddSubtitles(List<PlanSubtitle> subs, PlanCut pc, List<LineSlot> slots, SubtitleOptions options)
    {
        var lines = ParseLines(pc.Cut.DialogueText);
        for (var i = 0; i < lines.Count; i++)
        {
            // 台詞の数だけ区切りがある（音声のほうが多ければ、最後の台詞が残りの音声の間も出る）
            var start = pc.StartMs + slots[Math.Min(i, slots.Count - 1)].StartMs;
            var end = i == lines.Count - 1 ? pc.EndMs : pc.StartMs + slots[i + 1].StartMs;
            if (end <= start) continue;
            var (speaker, text, _) = lines[i];
            subs.Add(new PlanSubtitle(pc.Cut, options.WithoutSpeaker && speaker is not null ? text : lines[i].Line, start, end, speaker));
        }
    }

    /// <summary>DIALOGUE の各行（空行は除く）を、話者・台詞・元の行に分ける。</summary>
    public static List<(string? Speaker, string Text, string Line)> ParseLines(string dialogue) =>
        dialogue.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l =>
            {
                var m = SpeakerLine().Match(l);
                return m.Success ? (m.Groups["s"].Value.Trim(), m.Groups["t"].Value, l) : ((string?)null, l, l);
            })
            .ToList();

    public static List<string> SubtitleLines(string dialogue, bool withoutSpeaker) =>
        ParseLines(dialogue).Select(x => withoutSpeaker && x.Speaker is not null ? x.Text : x.Line).ToList();

    [GeneratedRegex(@"^(?<s>[^「」]+?)「(?<t>[\s\S]*)」$")]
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
