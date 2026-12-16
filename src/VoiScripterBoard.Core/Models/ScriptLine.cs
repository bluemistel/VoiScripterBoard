using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Core.Models;

public enum ScriptLineKind
{
    /// <summary>話者のセリフ。</summary>
    Dialogue,
    /// <summary>ト書き（話者が予約名、または話者列がない行）。</summary>
    Direction,
}

/// <summary>台本の1行。左の台本エリアで、話者と本文を直せる。</summary>
public sealed partial class ScriptLine : ObservableObject
{
    /// <summary>台本で出力するときの、ト書きの話者名（VoiScripter と同じ）。</summary>
    public const string DirectionSpeaker = "ト書き";

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirection))]
    private ScriptLineKind _kind;

    /// <summary>話者名。ト書きでは空。</summary>
    [ObservableProperty]
    private string _speaker = "";

    [ObservableProperty]
    private string _text = "";

    /// <summary>VoiScripter の3列目（ユーザープリセット名）。使わないが保持する。</summary>
    public string? Preset { get; set; }

    /// <summary>VoiScripter のプロジェクト JSON から読んだときの、元のブロックの ID（絵コンテを台本に差し込むときに使う）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BlockId { get; set; }

    [JsonIgnore]
    public bool IsDirection => Kind == ScriptLineKind.Direction;

    /// <summary>話者を変える。null か「ト書き」ならト書きにする。</summary>
    public void SetSpeaker(string? speaker)
    {
        var name = speaker?.Trim() ?? "";
        if (speaker is null || name == DirectionSpeaker)
        {
            Kind = ScriptLineKind.Direction;
            Speaker = "";
            Preset = null;
        }
        else
        {
            if (name != Speaker) Preset = null;
            Kind = ScriptLineKind.Dialogue;
            Speaker = name;
        }
    }

    /// <summary>出力する話者名（ト書きは「ト書き」）。</summary>
    [JsonIgnore]
    public string ExportSpeaker => IsDirection ? DirectionSpeaker : Speaker;
}
