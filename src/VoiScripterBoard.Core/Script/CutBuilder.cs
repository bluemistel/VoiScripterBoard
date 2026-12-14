using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Script;

/// <summary>台本で選んだ行からカットを作る。</summary>
public static class CutBuilder
{
    public static Cut Create(IEnumerable<ScriptLine> selected, int silenceGapMs = CutTime.DefaultSilenceGapMs,
        int manualDurationMs = CutTime.DefaultManualDurationMs)
    {
        var lines = selected.ToList();
        return new Cut
        {
            ActionText = FormatAction(lines),
            DialogueText = FormatDialogue(lines),
            SourceLineIds = lines.Select(l => l.Id).ToList(),
            Time = new CutTime { SilenceGapMs = silenceGapMs, ManualDurationMs = manualDurationMs },
        };
    }

    public static string FormatAction(IEnumerable<ScriptLine> lines) =>
        string.Join("\n", lines.Where(l => l.IsDirection).Select(l => l.Text));

    public static string FormatDialogue(IEnumerable<ScriptLine> lines) =>
        string.Join("\n", lines.Where(l => !l.IsDirection).Select(FormatDialogueLine));

    /// <summary>話者,セリフ → 話者「セリフ」。セリフがすでに「」で囲まれていれば二重にしない。</summary>
    public static string FormatDialogueLine(ScriptLine line)
    {
        var text = line.Text.Trim();
        var quoted = text.StartsWith('「') && text.EndsWith('」') ? text : $"「{text}」";
        return line.Speaker + quoted;
    }
}
