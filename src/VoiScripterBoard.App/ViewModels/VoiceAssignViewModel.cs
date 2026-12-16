using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Voice;

namespace VoiScripterBoard.App.ViewModels;

/// <summary>確認画面のプルダウンの1項目（音声、または「なし」）。</summary>
public sealed record VoiceChoice(VoiceFile? File, double Score)
{
    public string Label => File is null ? "（音声なし）" : $"{File.Text}　{(Score >= VoiceMatcher.ExactScore ? "" : $"［{Score * 100:0}%］")}";
    public string? ToolTip => File?.Path;
}

/// <summary>確認画面の1行（台詞1つ）。</summary>
public sealed partial class VoiceRow : ObservableObject
{
    private readonly Action<VoiceRow> _changed;

    public VoiceRow(VoiceTarget target, IReadOnlyList<VoiceChoice> choices, VoiceChoice selected, Action<VoiceRow> changed)
    {
        Target = target;
        Choices = choices;
        _selected = selected;
        _changed = changed;
    }

    public VoiceTarget Target { get; }
    public Cut Cut => Target.Cut;
    public string CutLabel => $"C{Cut.Number}";
    public string Speaker => Target.Speaker ?? "（話者なし）";
    public string Text => Target.Text;
    public IReadOnlyList<VoiceChoice> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusBrush), nameof(StatusTip), nameof(NeedsCheck), nameof(TextDiffers))]
    private VoiceChoice _selected;

    /// <summary>同じカットの前の台詞に音声がなく、字幕と音声がずれる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusBrush), nameof(StatusTip))]
    private bool _misaligned;

    partial void OnSelectedChanged(VoiceChoice value) => _changed(this);

    public MatchLevel Level => Selected.File is null ? MatchLevel.None
        : Selected.Score >= VoiceMatcher.ExactScore ? MatchLevel.Exact
        : Selected.Score >= VoiceMatcher.SureScore ? MatchLevel.High : MatchLevel.Check;

    public bool NeedsCheck => Level is MatchLevel.Check or MatchLevel.None;

    /// <summary>台詞と音声の txt の文が違う（録るときに直した。記号や「！」の違いも含む）。</summary>
    public bool TextDiffers => Selected.File is { } f && f.Text.Replace("\r\n", "\n").Trim() != Text.Trim();

    public string Status => Misaligned ? "ずれ"
        : Level switch
        {
            MatchLevel.Exact => "一致",
            MatchLevel.High => "ほぼ一致",
            MatchLevel.Check => "要確認",
            _ => "なし",
        };

    public string? StatusTip => Misaligned
        ? "前の台詞に音声がないため、この音声は1つ前の台詞の位置で流れます。前の台詞にも音声を選ぶか、カットを分けてください"
        : Level switch
        {
            MatchLevel.Exact => "txt の文と台詞が同じです",
            MatchLevel.High => "記号や言い回しの小さな違いだけです",
            MatchLevel.Check => "似ている音声を選びました。合っているか確かめてください",
            _ => "合う音声が見つかりませんでした",
        };

    public Brush StatusBrush => Misaligned ? Brushes.OrangeRed
        : Level switch
        {
            MatchLevel.Exact => SpeakerPalette.Brush(Color.FromRgb(0x2E, 0xA0, 0x6B)),
            MatchLevel.High => SpeakerPalette.Brush(Color.FromRgb(0x3B, 0x8E, 0xD0)),
            MatchLevel.Check => SpeakerPalette.Brush(Color.FromRgb(0xE0, 0x8A, 0x1E)),
            _ => SpeakerPalette.Brush(Color.FromRgb(0x9A, 0x95, 0x90)),
        };
}

/// <summary>カット1つに付ける音声（DIALOGUE の行の順）と、音声に合わせて直す文。</summary>
public sealed record VoiceCutPlan(Cut Cut, IReadOnlyList<string> Files, IReadOnlyList<(int LineIndex, string Text)> TextUpdates);

/// <summary>「音声フォルダから割り当て」の確認画面。</summary>
public sealed partial class VoiceAssignViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _updating;

    public VoiceAssignViewModel(MainViewModel main, string folder)
    {
        _main = main;
        _folder = folder;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => !OnlyNeedsCheck || o is VoiceRow { NeedsCheck: true } or VoiceRow { Misaligned: true };
    }

    public ObservableCollection<VoiceRow> Rows { get; } = [];
    public ICollectionView RowsView { get; }
    public ObservableCollection<VoiceFile> Unassigned { get; } = [];

    [ObservableProperty]
    private string _folder;

    [ObservableProperty]
    private bool _includeSubfolders = true;

    /// <summary>すべてのシーン（false なら今のシーンだけ）。</summary>
    [ObservableProperty]
    private bool _allScenes = true;

    [ObservableProperty]
    private bool _onlyNeedsCheck;

    /// <summary>音声がもうあるカットも置き換える。</summary>
    [ObservableProperty]
    private bool _replaceExisting = true;

    /// <summary>台詞の文を、音声の txt の文に合わせる（録るときに直した台詞を反映する）。</summary>
    [ObservableProperty]
    private bool _updateText;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private string _error = "";

    partial void OnIncludeSubfoldersChanged(bool value) => Rescan();
    partial void OnAllScenesChanged(bool value) => Rescan();
    partial void OnFolderChanged(string value) => Rescan();
    partial void OnOnlyNeedsCheckChanged(bool value) => RowsView.Refresh();

    private IReadOnlyList<VoiceFile> _files = [];
    private int _withoutText;

    /// <summary>フォルダを読み直して、突き合わせからやり直す。</summary>
    public void Rescan()
    {
        Error = "";
        Rows.Clear();
        Unassigned.Clear();
        VoiceFolderScan scan;
        try
        {
            scan = VoiceFolder.Scan(Folder, KnownSpeakers(), IncludeSubfolders, AudioProbe.Extensions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error = $"フォルダを読めませんでした: {ex.Message}";
            _files = [];
            UpdateSummary();
            return;
        }
        _files = scan.Files;
        _withoutText = scan.WithoutText.Count;
        var cuts = AllScenes ? _main.Project.AllCuts() : _main.SelectedScene?.Cuts ?? [];
        var targets = VoiceMatcher.TargetsFromCuts(cuts);
        var matches = VoiceMatcher.Match(targets, _files);

        _updating = true;
        try
        {
            foreach (var m in matches)
            {
                var choices = ChoicesFor(m.Target);
                var selected = choices.FirstOrDefault(c => c.File == m.File) ?? choices[0];
                Rows.Add(new VoiceRow(m.Target, choices, selected, RowChanged));
            }
        }
        finally
        {
            _updating = false;
        }
        Refresh();
    }

    /// <summary>プルダウンの候補: 同じ話者の音声を一致度の高い順に（なしを先頭）。</summary>
    private List<VoiceChoice> ChoicesFor(VoiceTarget target)
    {
        var norm = VoiceMatcher.Normalize(target.Text);
        var list = new List<VoiceChoice> { new(null, 0) };
        list.AddRange(_files
            .Where(f => target.Speaker is null || f.Speaker is null || f.Speaker == target.Speaker)
            .Select(f => new VoiceChoice(f, VoiceMatcher.Similarity(norm, VoiceMatcher.Normalize(f.Text))))
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.File!.SortKey, StringComparer.Ordinal));
        return list;
    }

    private IEnumerable<string> KnownSpeakers()
    {
        var names = new HashSet<string>(_main.Project.SpeakerColors.Keys);
        foreach (var s in _main.Project.Scripts)
            foreach (var l in s.Lines) if (!l.IsDirection && l.Speaker.Length > 0) names.Add(l.Speaker);
        foreach (var t in VoiceMatcher.TargetsFromCuts(_main.Project.AllCuts())) if (t.Speaker is not null) names.Add(t.Speaker);
        return names;
    }

    /// <summary>手で選び直したとき: 同じ音声を選んでいたほかの行を「なし」にする。</summary>
    private void RowChanged(VoiceRow row)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            if (row.Selected.File is { } file)
            {
                foreach (var other in Rows.Where(r => r != row && r.Selected.File == file))
                    other.Selected = other.Choices[0];
            }
        }
        finally
        {
            _updating = false;
        }
        Refresh();
    }

    private void Refresh()
    {
        // 同じカットで、音声のない台詞のあとに音声のある台詞があると、字幕と音声がずれる
        foreach (var group in Rows.GroupBy(r => r.Cut))
        {
            var gap = false;
            foreach (var r in group.OrderBy(r => r.Target.LineIndex))
            {
                r.Misaligned = gap && r.Selected.File is not null;
                if (r.Selected.File is null) gap = true;
            }
        }
        var used = Rows.Select(r => r.Selected.File).Where(f => f is not null).ToHashSet();
        Unassigned.Clear();
        foreach (var f in _files.Where(f => !used.Contains(f))) Unassigned.Add(f);
        RowsView.Refresh();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        int Count(MatchLevel l) => Rows.Count(r => r.Level == l);
        var misaligned = Rows.Where(r => r.Misaligned).Select(r => r.Cut).Distinct().Count();
        Summary = $"台詞 {Rows.Count}: 一致 {Count(MatchLevel.Exact)}・ほぼ一致 {Count(MatchLevel.High)}・要確認 {Count(MatchLevel.Check)}・音声なし {Count(MatchLevel.None)}"
            + $"　／　音声 {_files.Count} 個（txt のない音声 {_withoutText} 個は除外）"
            + (misaligned > 0 ? $"　／　字幕と音声がずれるカット {misaligned}" : "");
    }

    /// <summary>適用する内容（カットごと）。音声がもうあるカットを置き換えないときは、そのカットを外す。</summary>
    public List<VoiceCutPlan> BuildPlan()
    {
        var plans = new List<VoiceCutPlan>();
        foreach (var group in Rows.GroupBy(r => r.Cut))
        {
            var cut = group.Key;
            if (!ReplaceExisting && cut.Time.Clips.Count > 0) continue;
            var ordered = group.OrderBy(r => r.Target.LineIndex).ToList();
            var files = ordered.Where(r => r.Selected.File is not null).Select(r => r.Selected.File!.Path).ToList();
            if (files.Count == 0) continue;
            var updates = UpdateText
                ? ordered.Where(r => r.TextDiffers).Select(r => (r.Target.LineIndex, r.Selected.File!.Text)).ToList()
                : [];
            plans.Add(new VoiceCutPlan(cut, files, updates));
        }
        return plans;
    }
}
