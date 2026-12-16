using System.Text;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Script;

/// <summary>
/// 台本を「話者,セリフ」形式（VoiScripter の CSV / TXT と同じ）で書き出す。
/// ト書きは話者を「ト書き」にし、本文の改行は <c>\n</c> の2文字にする。行の区切りは CRLF。
/// VoiScripter の「CSV を読み込む」でそのまま読める。
/// </summary>
public static class ScriptExporter
{
    public static string ToCsv(IEnumerable<ScriptLine> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (sb.Length > 0) sb.Append("\r\n");
            sb.Append(Cell(line.ExportSpeaker)).Append(',').Append(Cell(Escape(line.Text)));
        }
        return sb.ToString();
    }

    /// <summary>UTF-8（BOM 付き）で書く。拡張子が .txt でも中身は同じ。</summary>
    public static void Write(string path, IEnumerable<ScriptLine> lines) =>
        File.WriteAllText(path, ToCsv(lines), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private static string Escape(string text) => text.Replace("\r\n", "\n").Replace("\n", "\\n");

    private static string Cell(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n') ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}

/// <summary>カットと台本の行を行き来する（コンテが先の流れ・台本とのずれの確認）。</summary>
public static class ScriptSync
{
    /// <summary>
    /// カットの ACTION・DIALOGUE から台本の行を作る（カットの順。1カットの中は ACTION → DIALOGUE）。
    /// DIALOGUE の「話者「…」」は話者とセリフに分け、形が違う行は話者なしのセリフにする。
    /// 各カットに対応する行の Id も返す（カットの SourceLineIds にする）。
    /// </summary>
    public static (List<ScriptLine> Lines, Dictionary<Cut, List<string>> Links) FromCuts(IEnumerable<Cut> cuts, bool includeAction)
    {
        var lines = new List<ScriptLine>();
        var links = new Dictionary<Cut, List<string>>();
        foreach (var cut in cuts)
        {
            var ids = new List<string>();
            if (includeAction)
            {
                foreach (var text in SplitLines(cut.ActionText))
                {
                    var line = new ScriptLine { Kind = ScriptLineKind.Direction, Text = text };
                    lines.Add(line);
                    ids.Add(line.Id);
                }
            }
            foreach (var (speaker, text, _) in PlaybackPlan.ParseLines(cut.DialogueText))
            {
                var line = new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = speaker ?? "", Text = text };
                lines.Add(line);
                ids.Add(line.Id);
            }
            links[cut] = ids;
        }
        return (lines, links);
    }

    /// <summary>
    /// カットのもとになった台本の行から作った DIALOGUE。カットに台本の行がない・見つからない行があるときは null。
    /// </summary>
    public static string? DialogueFromScript(Cut cut, IReadOnlyDictionary<string, ScriptLine> linesById)
    {
        if (cut.SourceLineIds.Count == 0) return null;
        var lines = new List<ScriptLine>();
        foreach (var id in cut.SourceLineIds)
        {
            if (!linesById.TryGetValue(id, out var line)) return null;
            lines.Add(line);
        }
        return CutBuilder.FormatDialogue(lines);
    }

    /// <summary>DIALOGUE が、もとの台本の行から作ったものと違うか（空白・空行の違いは見ない）。</summary>
    public static bool DiffersFromScript(Cut cut, IReadOnlyDictionary<string, ScriptLine> linesById) =>
        DialogueFromScript(cut, linesById) is { } expected && Normalize(expected) != Normalize(cut.DialogueText);

    private static string Normalize(string text) => string.Join("\n", SplitLines(text));

    private static IEnumerable<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
}
