using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.App.ViewModels;

/// <summary>台本の編集（行の追加・直す・話者・削除・並べ替え、新しい台本、カットから台本）。どれも元に戻す1回で戻る。</summary>
public sealed partial class MainViewModel
{
    /// <summary>話者の候補: 今の台本に出てくる順 → ほかの台本 → 話者の色を設定した話者。</summary>
    public List<string> SpeakerCandidates()
    {
        var names = new List<string>();
        void Add(string name)
        {
            name = name.Trim();
            if (name.Length > 0 && name != ScriptLine.DirectionSpeaker && !names.Contains(name)) names.Add(name);
        }
        foreach (var l in SelectedScript?.Lines ?? []) if (!l.IsDirection) Add(l.Speaker);
        foreach (var s in Project.Scripts) foreach (var l in s.Lines) if (!l.IsDirection) Add(l.Speaker);
        foreach (var n in Project.SpeakerColors.Keys) Add(n);
        return names;
    }

    /// <summary>話者の色を変える（#RRGGBB）。台本の表示も塗り直す。</summary>
    public void SetSpeakerColor(string speaker, string hex) => Step(() =>
    {
        Project.SpeakerColors[speaker] = hex;
        RebuildScriptItems();
        MarkChanged();
        StatusMessage = $"「{speaker}」の色を変えました";
    });

    /// <summary>最後に選んだ話者（メニューや話者のバッジで選んだもの）。ト書きは「ト書き」。</summary>
    public string? LastSpeaker { get; set; }

    /// <summary>
    /// 新しい行に使う話者: 最後に選んだ話者 → 今の台本の最後のセリフの話者 → 知っている話者の先頭。
    /// どれもなければ null（話者の名前を聞く）。ト書きは「ト書き」。
    /// </summary>
    public string? SpeakerForNewLine()
    {
        if (!string.IsNullOrWhiteSpace(LastSpeaker)) return LastSpeaker;
        if (SelectedScript?.Lines.LastOrDefault(l => !l.IsDirection && l.Speaker.Trim().Length > 0) is { } last) return last.Speaker.Trim();
        return SpeakerCandidates().FirstOrDefault();
    }

    /// <summary>
    /// 今の台本の index の位置に行を入れる（index が範囲外なら最後）。speaker が null ならト書き。
    /// 台本がなければ新しい台本を作る。入れた行を返す。
    /// </summary>
    public ScriptLine InsertLine(int index, string? speaker, string text = "") => Step(() =>
    {
        var script = SelectedScript ?? CreateScript(NextScriptName());
        var line = new ScriptLine();
        line.SetSpeaker(speaker);
        line.Text = text;
        index = index < 0 || index > script.Lines.Count ? script.Lines.Count : index;
        script.Lines.Insert(index, line);
        ScriptEdited();
        return line;
    });

    public void EditLineText(ScriptLine line, string text)
    {
        text = text.Replace("\r\n", "\n").TrimEnd('\n');
        if (line.Text == text) return;
        Step(() =>
        {
            line.Text = text;
            ScriptEdited();
        });
    }

    /// <summary>行の話者を変える。null ならト書きにする。</summary>
    public void SetSpeaker(IReadOnlyCollection<ScriptLine> lines, string? speaker)
    {
        if (lines.Count == 0) return;
        Step(() =>
        {
            foreach (var l in lines) l.SetSpeaker(speaker);
            LastSpeaker = speaker ?? ScriptLine.DirectionSpeaker;
            ScriptEdited();
        });
    }

    /// <summary>行を消す。その行を使っていたカットからは、行とのつながりだけを外す（カットの文はそのまま）。</summary>
    public void DeleteLines(IReadOnlyCollection<ScriptLine> lines)
    {
        if (SelectedScript is not { } script || lines.Count == 0) return;
        Step(() =>
        {
            var ids = lines.Select(l => l.Id).ToHashSet();
            foreach (var l in lines) script.Lines.Remove(l);
            foreach (var cut in Project.AllCuts()) cut.SourceLineIds.RemoveAll(ids.Contains);
            ScriptEdited();
        });
        StatusMessage = $"{lines.Count} 行を消しました";
    }

    /// <summary>行を1つ上（delta=-1）・下（+1）へ動かす。選んだ行はまとめて動く。</summary>
    public bool MoveLines(IReadOnlyCollection<ScriptLine> lines, int delta)
    {
        if (SelectedScript is not { } script || lines.Count == 0) return false;
        var indexes = lines.Select(l => script.Lines.IndexOf(l)).Where(i => i >= 0).OrderBy(i => i).ToList();
        if (indexes.Count == 0 || indexes[0] + delta < 0 || indexes[^1] + delta >= script.Lines.Count) return false;
        Step(() =>
        {
            foreach (var i in delta < 0 ? indexes : Enumerable.Reverse(indexes)) script.Lines.Move(i, i + delta);
            ScriptEdited();
        });
        return true;
    }

    /// <summary>空の台本を作って選ぶ。</summary>
    public ScriptBook NewScript(string? name = null) => Step(() => CreateScript(string.IsNullOrWhiteSpace(name) ? NextScriptName() : name.Trim()));

    private ScriptBook CreateScript(string name)
    {
        var script = new ScriptBook { Name = name };
        Project.Scripts.Add(script);
        SelectedScript = script;
        return script;
    }

    public string NextScriptName()
    {
        for (var i = Project.Scripts.Count + 1; ; i++)
        {
            var name = $"台本{i}";
            if (Project.Scripts.All(s => s.Name != name)) return name;
        }
    }

    /// <summary>
    /// 今のシーンのカットの DIALOGUE（と ACTION）から台本を作る（コンテが先の流れ）。
    /// 作った行はカットとつなぐ（カット番号が台本に出る）。カットがなければ null。
    /// </summary>
    public ScriptBook? CreateScriptFromCuts(bool includeAction)
    {
        if (SelectedScene is not { } scene || scene.Cuts.Count == 0) return null;
        var script = Step(() =>
        {
            var (lines, links) = ScriptSync.FromCuts(scene.Cuts, includeAction);
            var book = new ScriptBook { Name = UniqueScriptName(scene.Name) };
            foreach (var l in lines) book.Lines.Add(l);
            foreach (var (cut, ids) in links) cut.SourceLineIds = ids;
            Project.Scripts.Add(book);
            SelectedScript = book;
            ScriptEdited();
            return book;
        });
        StatusMessage = $"シーン「{scene.Name}」のカットから台本「{script.Name}」を作りました（{script.Lines.Count} 行）";
        return script;
    }

    private string UniqueScriptName(string name)
    {
        if (Project.Scripts.All(s => s.Name != name)) return name;
        for (var i = 2; ; i++)
        {
            var candidate = $"{name}（{i}）";
            if (Project.Scripts.All(s => s.Name != candidate)) return candidate;
        }
    }

    /// <summary>カットの DIALOGUE を、もとの台本の行から作り直す。</summary>
    public bool UpdateDialogueFromScript(Cut cut)
    {
        if (ScriptSync.DialogueFromScript(cut, LinesById()) is not { } dialogue) return false;
        Step(() => cut.DialogueText = dialogue);
        StatusMessage = $"カット {cut.Number} の DIALOGUE を台本に合わせました";
        return true;
    }

    /// <summary>書き出す行: 今の台本、または今のシーンのカットの順（ACTION も入れるか選ぶ）。</summary>
    public List<ScriptLine> LinesFromSceneCuts(bool includeAction) =>
        SelectedScene is { } scene ? ScriptSync.FromCuts(scene.Cuts, includeAction).Lines : [];

    private Dictionary<string, ScriptLine> LinesById()
    {
        var map = new Dictionary<string, ScriptLine>();
        foreach (var s in Project.Scripts)
            foreach (var l in s.Lines) map.TryAdd(l.Id, l);
        return map;
    }

    /// <summary>台本を直したあと: 表示を作り直し、未保存にする。</summary>
    private void ScriptEdited()
    {
        RebuildScriptItems();
        MarkChanged();
    }

    /// <summary>各カットの DIALOGUE が、もとの台本の行と違うかを出し直す。</summary>
    private void RefreshScriptSync()
    {
        var byId = LinesById();
        foreach (var cut in Project.AllCuts()) cut.DiffersFromScript = ScriptSync.DiffersFromScript(cut, byId);
    }
}
