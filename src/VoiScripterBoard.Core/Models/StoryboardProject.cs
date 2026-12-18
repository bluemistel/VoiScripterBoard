using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Core.Models;

/// <summary>読み込んだ台本（台本1ファイル、または VoiScripter の1シーン）。左の台本ビューに出す。</summary>
public sealed partial class ScriptBook : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private string _name = "台本";

    public ObservableCollection<ScriptLine> Lines { get; set; } = [];

    /// <summary>VoiScripter のプロジェクト JSON から読んだときの、VoiScripter のシーンの ID（交換パッケージで、どのシーンか分かるように）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceSceneId { get; set; }
}

/// <summary>シーン（タブ1つ）。カットを並べる。どの台本からでもカットを作れる。</summary>
public sealed partial class Scene : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private string _name = "シーン";

    /// <summary>以前の形式（バージョン1）でシーンが持っていた台本の行。読み込み時に Scripts へ移す。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ScriptLine>? Lines { get; set; }

    public ObservableCollection<Cut> Cuts { get; set; } = [];
}

/// <summary>VoiScripter のキャラクター。色は StoryboardProject.SpeakerColors（話者名がキー）に持つ。</summary>
public sealed class SpeakerCharacter
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class ProjectVideoSettings
{
    public int Fps { get; set; } = 30;
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
}

/// <summary>絵コンテのプロジェクト。台本（Scripts）とシーン（Scenes）を別々に持つ。</summary>
public sealed partial class StoryboardProject : ObservableObject
{
    /// <summary>2: 台本をシーンから分けた（Scripts）。</summary>
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// TIME の形式。1: 余韻・長さを空（設定に従う・自動）にできる（0.5.0〜）。
    /// 0（項目なし）は 0.4.0 までのファイルで、既定値のままの余韻・長さを空にして読み込む。
    /// 保存形式のバージョンとは別にしているので、0.4.0 でもそのまま開ける（空の値は 0.4.0 の既定値になる）。
    /// </summary>
    public int TimingFormat { get; set; }

    public const int CurrentTimingFormat = 1;

    public StoryboardProject() => TimingFormat = CurrentTimingFormat;

    /// <summary>ファイルから読むとき。項目のない古いファイルは TimingFormat が 0 になる。</summary>
    [JsonConstructor]
    public StoryboardProject(int timingFormat) => TimingFormat = timingFormat;

    public const string DefaultName = "無題の絵コンテ";

    [ObservableProperty]
    private string _name = DefaultName;

    /// <summary>読み込んだ台本（複数）。</summary>
    public ObservableCollection<ScriptBook> Scripts { get; set; } = [];

    public ObservableCollection<Scene> Scenes { get; set; } = [];

    /// <summary>話者名 → 色（#RRGGBB）。VoiScripter の characters.csv から取り込める。</summary>
    public Dictionary<string, string> SpeakerColors { get; set; } = [];

    /// <summary>
    /// VoiScripter のキャラクター（ID と話者名）。キャラクター設定 CSV から取り込む。
    /// VoiScripter のプロジェクト JSON はブロックにキャラクター ID しか持たないので、話者名を引くのに使う。
    /// </summary>
    public List<SpeakerCharacter> Characters { get; set; } = [];

    public ProjectVideoSettings Video { get; set; } = new();

    public IEnumerable<Cut> AllCuts() => Scenes.SelectMany(s => s.Cuts);

    /// <summary>カットの通し番号をプロジェクト全体で振り直す。</summary>
    public void Renumber()
    {
        var n = 1;
        foreach (var cut in AllCuts()) cut.Number = n++;
    }

    public long TotalMs() => AllCuts().Sum(c => c.TotalMs);

    /// <summary>0.4.0 までのファイルの TIME を今の形にする。変えたら true。</summary>
    public bool MigrateLegacyTiming()
    {
        if (TimingFormat >= CurrentTimingFormat) return false;
        foreach (var cut in AllCuts()) cut.Time.MigrateLegacyDefaults();
        TimingFormat = CurrentTimingFormat;
        return true;
    }

    /// <summary>
    /// 以前の形式（シーンが台本の行を持っていた）を今の形にする。行のあるシーンごとに、同じ名前の台本を作る。
    /// 変えたら true。
    /// </summary>
    public bool MigrateLegacyScripts()
    {
        var changed = false;
        foreach (var scene in Scenes)
        {
            if (scene.Lines is null) continue;
            if (scene.Lines.Count > 0)
                Scripts.Add(new ScriptBook { Name = scene.Name, Lines = new ObservableCollection<ScriptLine>(scene.Lines) });
            scene.Lines = null;
            changed = true;
        }
        if (changed || Version < CurrentVersion) Version = CurrentVersion;
        return changed;
    }
}
