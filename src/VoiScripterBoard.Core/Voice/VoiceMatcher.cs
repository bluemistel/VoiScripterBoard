using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Voice;

/// <summary>音声を割り当てる台詞1つ（カットの DIALOGUE の i 行目）。</summary>
public sealed record VoiceTarget(Cut Cut, int LineIndex, string? Speaker, string Text, string Line);

public enum MatchLevel
{
    /// <summary>見つからない。</summary>
    None,
    /// <summary>一致度が低い（要確認）。</summary>
    Check,
    /// <summary>ほぼ一致（録るときに少し直した程度）。</summary>
    High,
    /// <summary>本文が一致。</summary>
    Exact,
}

public sealed record VoiceMatch(VoiceTarget Target, VoiceFile? File, double Score)
{
    public MatchLevel Level => File is null ? MatchLevel.None
        : Score >= VoiceMatcher.ExactScore ? MatchLevel.Exact
        : Score >= VoiceMatcher.SureScore ? MatchLevel.High
        : MatchLevel.Check;
}

/// <summary>
/// 台詞と音声（txt の本文）を突き合わせる。
/// 1回目: 一致度の高い組（<see cref="SureScore"/> 以上）を、全体で高い順に決める（同じくらいなら新しく録ったほう）。
/// 2回目: 残りの台詞に、残りの音声から一番近いものを仮に入れる（<see cref="MinScore"/> 以上。前後の台詞の録音時刻の間にあるものを少し優先）。
/// 1つの音声は1つの台詞にだけ割り当てる。話者が分かる台詞は、同じ話者の音声とだけ比べる。
/// </summary>
public static partial class VoiceMatcher
{
    public const double ExactScore = 0.999;
    public const double SureScore = 0.85;
    public const double MinScore = 0.4;

    /// <summary>カットの DIALOGUE の台詞（空行を除く）を、音声を割り当てる対象にする。</summary>
    public static List<VoiceTarget> TargetsFromCuts(IEnumerable<Cut> cuts)
    {
        var targets = new List<VoiceTarget>();
        foreach (var cut in cuts)
        {
            var i = 0;
            foreach (var (speaker, text, line) in PlaybackPlan.ParseLines(cut.DialogueText))
                targets.Add(new VoiceTarget(cut, i++, speaker, text, line));
        }
        return targets;
    }

    public static List<VoiceMatch> Match(IReadOnlyList<VoiceTarget> targets, IReadOnlyList<VoiceFile> files)
    {
        var normTargets = targets.Select(t => Normalize(t.Text)).ToList();
        var normFiles = files.Select(f => Normalize(f.Text)).ToList();
        var scores = new Dictionary<(int T, int F), double>();
        for (var t = 0; t < targets.Count; t++)
        {
            for (var f = 0; f < files.Count; f++)
            {
                if (!SameSpeaker(targets[t].Speaker, files[f].Speaker)) continue;
                scores[(t, f)] = Similarity(normTargets[t], normFiles[f]);
            }
        }

        var assigned = new Dictionary<int, (int File, double Score)>();
        var used = new HashSet<int>();

        // 1回目: 確かな組を、全体で一致度の高い順に
        foreach (var ((t, f), score) in scores
                     .Where(kv => kv.Value >= SureScore)
                     .OrderByDescending(kv => Math.Round(kv.Value, 2))
                     .ThenByDescending(kv => files[kv.Key.F].SortKey, StringComparer.Ordinal))
        {
            if (assigned.ContainsKey(t) || used.Contains(f)) continue;
            assigned[t] = (f, score);
            used.Add(f);
        }

        // 2回目: 残りの台詞に、残りの音声から一番近いもの（録った順が前後の台詞の間なら少し優先）
        for (var t = 0; t < targets.Count; t++)
        {
            if (assigned.ContainsKey(t)) continue;
            var (lo, hi) = Window(t, targets, assigned, files);
            var best = -1;
            var bestRank = double.MinValue;
            var bestScore = 0.0;
            for (var f = 0; f < files.Count; f++)
            {
                if (used.Contains(f) || !scores.TryGetValue((t, f), out var score) || score < MinScore) continue;
                var key = files[f].SortKey;
                var inside = string.CompareOrdinal(key, lo) > 0 && string.CompareOrdinal(key, hi) < 0;
                var rank = score + (inside ? 0.1 : 0);
                if (rank > bestRank)
                {
                    (best, bestRank, bestScore) = (f, rank, score);
                }
            }
            if (best >= 0)
            {
                assigned[t] = (best, bestScore);
                used.Add(best);
            }
        }

        return targets.Select((target, t) => assigned.TryGetValue(t, out var a)
            ? new VoiceMatch(target, files[a.File], a.Score)
            : new VoiceMatch(target, null, 0)).ToList();
    }

    /// <summary>同じ話者の、前後で決まっている台詞の録音時刻（なければ端）。</summary>
    private static (string Lo, string Hi) Window(int t, IReadOnlyList<VoiceTarget> targets, Dictionary<int, (int File, double Score)> assigned, IReadOnlyList<VoiceFile> files)
    {
        string lo = "", hi = "￿";
        for (var i = t - 1; i >= 0; i--)
        {
            if (assigned.TryGetValue(i, out var a) && SameSpeaker(targets[i].Speaker, targets[t].Speaker)) { lo = files[a.File].SortKey; break; }
        }
        for (var i = t + 1; i < targets.Count; i++)
        {
            if (assigned.TryGetValue(i, out var a) && SameSpeaker(targets[i].Speaker, targets[t].Speaker)) { hi = files[a.File].SortKey; break; }
        }
        return (lo, hi);
    }

    private static bool SameSpeaker(string? a, string? b) => a is null || b is null || a == b;

    [GeneratedRegex(@"[｜|](?<base>[^｜|〈《<]+?)[〈《<][^〉》>]*[〉》>]")]
    private static partial Regex Ruby();

    /// <summary>
    /// 比べるための形にする: NFKC、ルビ記法（｜漢字〈よみ〉）は漢字だけ、空白・句読点・記号・長音を除く。
    /// </summary>
    public static string Normalize(string text)
    {
        var s = Ruby().Replace(text.Replace("\\n", "\n"), "${base}").Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (char.IsWhiteSpace(ch) || ch == 'ー' || ch == '〜' || ch == '~') continue;
            if (cat is UnicodeCategory.OtherPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.DashPunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
                or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.MathSymbol or UnicodeCategory.OtherSymbol) continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>一致度（0〜1）。2 × 共通部分列の長さ ÷ 両方の長さの和。</summary>
    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
                cur[j] = a[i - 1] == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
            (prev, cur) = (cur, prev);
        }
        return 2.0 * prev[b.Length] / (a.Length + b.Length);
    }
}
