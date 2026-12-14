using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Core.Models;

/// <summary>シーン。台本1ファイル（または VoiScripter の1シーン）に対応する。</summary>
public sealed partial class Scene : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private string _name = "シーン";

    public ObservableCollection<ScriptLine> Lines { get; set; } = [];

    public ObservableCollection<Cut> Cuts { get; set; } = [];
}

public sealed class ProjectVideoSettings
{
    public int Fps { get; set; } = 30;
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
}

/// <summary>絵コンテのプロジェクト。保存先はフォルダ（project.vsb.json と pictures/）。</summary>
public sealed partial class StoryboardProject : ObservableObject
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public const string DefaultName = "無題の絵コンテ";

    [ObservableProperty]
    private string _name = DefaultName;

    public ObservableCollection<Scene> Scenes { get; set; } = [];

    /// <summary>話者名 → 色（#RRGGBB）。VoiScripter の characters.csv から取り込める。</summary>
    public Dictionary<string, string> SpeakerColors { get; set; } = [];

    public ProjectVideoSettings Video { get; set; } = new();

    public IEnumerable<Cut> AllCuts() => Scenes.SelectMany(s => s.Cuts);

    /// <summary>カットの通し番号をプロジェクト全体で振り直す。</summary>
    public void Renumber()
    {
        var n = 1;
        foreach (var cut in AllCuts()) cut.Number = n++;
    }

    public long TotalMs() => AllCuts().Sum(c => c.Time.TotalMs);
}
