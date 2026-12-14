using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Core.Models;

/// <summary>絵コンテの1カット（表の1行）。</summary>
public sealed partial class Cut : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>通し番号。プロジェクト全体での位置から振り直す（保存しない）。</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private int _number;

    [ObservableProperty]
    private string _actionText = "";

    [ObservableProperty]
    private string _dialogueText = "";

    /// <summary>このカットを作るときに選んだ台本行の Id。</summary>
    public List<string> SourceLineIds { get; set; } = [];

    public PictureInfo Picture { get; set; } = new();

    public CutTime Time { get; set; } = new();

    /// <summary>カメラワーク。書き換えるときは新しい値を代入する（変更通知のため）。</summary>
    [ObservableProperty]
    private CameraMove _camera = CameraMove.None;

    /// <summary>場面転換。書き換えるときは新しい値を代入する。</summary>
    [ObservableProperty]
    private CutTransition _transition = CutTransition.None;
}

/// <summary>PICTURE 欄の絵。実体はプロジェクトフォルダ内の PNG。</summary>
public sealed partial class PictureInfo : ObservableObject
{
    public const int DefaultWidth = 1920;
    public const int DefaultHeight = 1080;

    [ObservableProperty]
    private int _canvasWidth = DefaultWidth;

    [ObservableProperty]
    private int _canvasHeight = DefaultHeight;

    /// <summary>レイヤー（下から順）。</summary>
    public List<PictureLayer> Layers { get; set; } = [];

    /// <summary>全レイヤーを統合した PNG（プロジェクトフォルダからの相対パス）。まだ描いていなければ null。</summary>
    [ObservableProperty]
    private string? _flatFile;

    /// <summary>絵を描き直すたびに増やす。サムネイルの再読込に使う。</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private int _revision;

    [JsonIgnore]
    public bool IsEmpty => FlatFile is null;

    partial void OnFlatFileChanged(string? value) => OnPropertyChanged(nameof(IsEmpty));
}

public sealed class PictureLayer
{
    public string Name { get; set; } = "レイヤー";
    /// <summary>プロジェクトフォルダからの相対パス。</summary>
    public string File { get; set; } = "";
    public double Opacity { get; set; } = 1.0;
    public bool IsVisible { get; set; } = true;
}

/// <summary>TIME 欄。ドロップした音声と、セリフ間の無音時間からカットの長さを決める。</summary>
public sealed partial class CutTime : ObservableObject
{
    public const int DefaultSilenceGapMs = 300;
    public const int DefaultManualDurationMs = 2000;

    public ObservableCollection<AudioClip> Clips { get; set; } = [];

    /// <summary>各音声のあとに入れる無音（ミリ秒）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalMs))]
    private int _silenceGapMs = DefaultSilenceGapMs;

    /// <summary>音声がないときの長さ（ミリ秒）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalMs))]
    private int _manualDurationMs = DefaultManualDurationMs;

    /// <summary>カットの長さ = Σ音声長 + 無音 × クリップ数。音声がなければ ManualDurationMs。</summary>
    [JsonIgnore]
    public long TotalMs => CutTiming.TotalMs(Clips, SilenceGapMs, ManualDurationMs);

    public void AddClip(AudioClip clip)
    {
        Clips.Add(clip);
        OnPropertyChanged(nameof(TotalMs));
    }

    public void RemoveClip(AudioClip clip)
    {
        if (Clips.Remove(clip)) OnPropertyChanged(nameof(TotalMs));
    }

    public void ClearClips()
    {
        Clips.Clear();
        OnPropertyChanged(nameof(TotalMs));
    }
}

public sealed record AudioClip(string Path, long DurationMs)
{
    [JsonIgnore]
    public string FileName => System.IO.Path.GetFileName(Path);
}

public static class CutTiming
{
    public static long TotalMs(IReadOnlyCollection<AudioClip> clips, int silenceGapMs, int manualDurationMs)
    {
        if (clips.Count == 0) return Math.Max(0, manualDurationMs);
        long sum = 0;
        foreach (var c in clips) sum += Math.Max(0, c.DurationMs);
        return sum + (long)Math.Max(0, silenceGapMs) * clips.Count;
    }

    /// <summary>ミリ秒を「m:ss.f」形式にする（表の TIME 欄・合計の表示用）。</summary>
    public static string Format(long ms)
    {
        if (ms < 0) ms = 0;
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
    }
}
