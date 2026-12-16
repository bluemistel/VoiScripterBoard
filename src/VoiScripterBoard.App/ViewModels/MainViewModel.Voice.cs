using System.IO;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Voice;

namespace VoiScripterBoard.App.ViewModels;

/// <summary>音声フォルダからの割り当てを、カットに入れる。</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// 確認画面で決めた音声をカットに付ける（今の音声は置き換える）。元に戻す1回で戻る。
    /// 読めなかった音声のファイル名を返す（そのカットの残りの音声は付ける）。
    /// </summary>
    public List<string> ApplyVoiceAssignment(IReadOnlyList<VoiceCutPlan> plans)
    {
        // 長さを先に読んでおく（読めないファイルは外す）
        var failed = new List<string>();
        var clips = new Dictionary<Cut, List<AudioClip>>();
        foreach (var plan in plans)
        {
            var list = new List<AudioClip>();
            foreach (var path in plan.Files)
            {
                try
                {
                    list.Add(new AudioClip(path, AudioProbe.GetDurationMs(path)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    failed.Add(Path.GetFileName(path));
                }
            }
            clips[plan.Cut] = list;
        }

        var byId = LinesById();
        Step(() =>
        {
            foreach (var plan in plans)
            {
                var time = plan.Cut.Time;
                time.ClearClips();
                foreach (var c in clips[plan.Cut]) time.AddClip(c);
                if (plan.TextUpdates.Count > 0) UpdateDialogueText(plan.Cut, plan.TextUpdates, byId);
            }
            RefreshScriptUsage();
            if (plans.Any(p => p.TextUpdates.Count > 0)) RebuildScriptItems();
            MarkChanged();
        });
        var lines = plans.Sum(p => p.Files.Count) - failed.Count;
        StatusMessage = $"{plans.Count} カットに音声を {lines} 個付けました" + (failed.Count > 0 ? $"（読めなかった音声 {failed.Count} 個）" : "");
        return failed;
    }

    /// <summary>
    /// DIALOGUE の i 行目の台詞を書き換える（「話者「…」」の形は保つ）。
    /// カットのもとになった台本の行が DIALOGUE と同じ数だけあれば、その行の文も合わせる。
    /// </summary>
    private static void UpdateDialogueText(Cut cut, IReadOnlyList<(int LineIndex, string Text)> updates, IReadOnlyDictionary<string, ScriptLine> byId)
    {
        var parsed = PlaybackPlan.ParseLines(cut.DialogueText);
        var lines = parsed.Select(p => p.Line).ToList();
        var scriptLines = cut.SourceLineIds.Select(id => byId.GetValueOrDefault(id)).Where(l => l is { IsDirection: false }).ToList();
        var linkScript = scriptLines.Count == parsed.Count;
        foreach (var (index, text) in updates)
        {
            if (index < 0 || index >= parsed.Count) continue;
            var oneLine = text.Replace("\r\n", "\n").Replace("\n", " ").Trim();
            lines[index] = parsed[index].Speaker is { } speaker ? $"{speaker}「{oneLine}」" : oneLine;
            if (linkScript) scriptLines[index]!.Text = oneLine;
        }
        cut.DialogueText = string.Join("\n", lines);
    }
}
