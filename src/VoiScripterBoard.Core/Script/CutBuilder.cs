using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Script;

/// <summary>台本で選んだ行からカットを作る。</summary>
public static class CutBuilder
{
    /// <summary>選んだ行からカットを作る。長さは自動（台詞の数 × 待ち時間、音声を付ければ音声＋余韻）。</summary>
    public static Cut Create(IEnumerable<ScriptLine> selected)
    {
        var lines = selected.ToList();
        return new Cut
        {
            ActionText = FormatAction(lines),
            DialogueText = FormatDialogue(lines),
            SourceLineIds = lines.Select(l => l.Id).ToList(),
        };
    }

    /// <summary>
    /// 既存のカットに台本の行を足す。セリフは DIALOGUE、ト書きは ACTION の末尾に改行して足す。
    /// すでにそのカットに使っている行は足さない。足した行の数を返す。
    /// </summary>
    public static int Append(Cut cut, IEnumerable<ScriptLine> selected)
    {
        var lines = selected.Where(l => !cut.SourceLineIds.Contains(l.Id)).ToList();
        if (lines.Count == 0) return 0;
        cut.DialogueText = Join(cut.DialogueText, FormatDialogue(lines));
        cut.ActionText = Join(cut.ActionText, FormatAction(lines));
        cut.SourceLineIds.AddRange(lines.Select(l => l.Id));
        return lines.Count;
    }

    private static string Join(string current, string added)
    {
        if (added.Length == 0) return current;
        var head = current.TrimEnd('\r', '\n');
        return head.Length == 0 ? added : head + "\n" + added;
    }

    public static string FormatAction(IEnumerable<ScriptLine> lines) =>
        string.Join("\n", lines.Where(l => l.IsDirection).Select(l => l.Text));

    public static string FormatDialogue(IEnumerable<ScriptLine> lines) =>
        string.Join("\n", lines.Where(l => !l.IsDirection).Select(FormatDialogueLine));

    /// <summary>話者,セリフ → 話者「セリフ」。セリフがすでに「」で囲まれていれば二重にしない。話者がなければセリフだけ。</summary>
    public static string FormatDialogueLine(ScriptLine line)
    {
        var text = line.Text.Trim();
        if (line.Speaker.Trim().Length == 0) return text;
        var quoted = text.StartsWith('「') && text.EndsWith('」') ? text : $"「{text}」";
        return line.Speaker + quoted;
    }
}
