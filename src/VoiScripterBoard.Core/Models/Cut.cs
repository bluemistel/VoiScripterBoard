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
    [NotifyPropertyChangedFor(nameof(TotalMs), nameof(TimingHint))]
    private string _dialogueText = "";

    /// <summary>このカットを作るときに選んだ台本行の Id。</summary>
    public List<string> SourceLineIds { get; set; } = [];

    /// <summary>DIALOGUE が、もとの台本の行と違う（台本を直した・DIALOGUE を手で直した）。画面の表示用。</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _differsFromScript;

    public PictureInfo Picture { get; set; } = new();

    private CutTime _time = new();

    /// <summary>TIME 欄（音声・無音・手入力の長さ）。</summary>
    public CutTime Time
    {
        get => _time;
        set
        {
            if (ReferenceEquals(_time, value)) return;
            _time.PropertyChanged -= Time_PropertyChanged;
            _time = value ?? new CutTime();
            _time.PropertyChanged += Time_PropertyChanged;
            RefreshTiming();
        }
    }

    public Cut() => _time.PropertyChanged += Time_PropertyChanged;

    private void Time_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RefreshTiming();

    /// <summary>
    /// カットの長さ（ミリ秒）。台詞ごとに「音声の長さ＋余韻」、音声のない台詞は「待ち時間」を足す。
    /// 音声がなく長さを手で入れたときはその長さ。待ち時間と余韻はアプリの設定（<see cref="CutTiming.Defaults"/>）。
    /// </summary>
    [JsonIgnore]
    public long TotalMs => CutTiming.TotalMs(this, CutTiming.Defaults);

    /// <summary>TIME 欄に出す、長さの決め方の説明。</summary>
    [JsonIgnore]
    public string TimingHint => CutTiming.Hint(this, CutTiming.Defaults);

    /// <summary>設定（待ち時間・余韻）を変えたあとに、長さの表示を更新する。</summary>
    public void RefreshTiming()
    {
        OnPropertyChanged(nameof(TotalMs));
        OnPropertyChanged(nameof(TimingHint));
    }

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

/// <summary>
/// TIME 欄。ドロップした音声と、台詞ごとの余韻（無音）からカットの長さを決める。
/// 余韻と、音声がないときの長さは、空（null）ならアプリの設定から決める。
/// </summary>
public sealed partial class CutTime : ObservableObject
{
    /// <summary>0.4.0 までの余韻の既定値。0.4.0 までのファイルでこの値のカットは「設定に従う」にする。</summary>
    public const int DefaultSilenceGapMs = 300;
    /// <summary>0.4.0 までの、音声がないカットの長さの既定値。この値のカットは「自動」にする。</summary>
    public const int DefaultManualDurationMs = 2000;

    private ObservableCollection<AudioClip> _clips = [];

    public ObservableCollection<AudioClip> Clips
    {
        get => _clips;
        set
        {
            _clips.CollectionChanged -= Clips_CollectionChanged;
            _clips = value ?? [];
            _clips.CollectionChanged += Clips_CollectionChanged;
            OnPropertyChanged();
        }
    }

    public CutTime() => _clips.CollectionChanged += Clips_CollectionChanged;

    private void Clips_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        OnPropertyChanged(nameof(Clips));

    /// <summary>このカットだけの余韻（各音声のあとの無音、ミリ秒）。null なら設定の値。</summary>
    [ObservableProperty]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private int? _silenceGapMs;

    /// <summary>音声がないときに手で決めた長さ（ミリ秒）。null なら自動（台詞の数 × 待ち時間）。</summary>
    [ObservableProperty]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private int? _manualDurationMs;

    public void AddClip(AudioClip clip) => Clips.Add(clip);

    public void RemoveClip(AudioClip clip) => Clips.Remove(clip);

    public void ClearClips() => Clips.Clear();

    /// <summary>0.4.0 までのファイル: 既定値のままの余韻・長さを「設定に従う」「自動」にする。</summary>
    public void MigrateLegacyDefaults()
    {
        if (SilenceGapMs == DefaultSilenceGapMs) SilenceGapMs = null;
        if (ManualDurationMs == DefaultManualDurationMs) ManualDurationMs = null;
    }
}

public sealed record AudioClip(string Path, long DurationMs)
{
    [JsonIgnore]
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>カットの長さを決めるアプリ全体の設定。</summary>
/// <param name="LineWaitMs">音声のない台詞1つあたりの待ち時間。</param>
/// <param name="SilenceGapMs">台詞（音声）ごとの余韻。</param>
public sealed record TimingDefaults(int LineWaitMs = TimingDefaults.DefaultLineWaitMs, int SilenceGapMs = CutTime.DefaultSilenceGapMs)
{
    public const int DefaultLineWaitMs = 2000;
}

/// <summary>カットの中の1台詞の時間（音声があればその音声）。</summary>
public sealed record LineSlot(long StartMs, long DurationMs, AudioClip? Clip);

public static class CutTiming
{
    /// <summary>アプリの設定。アプリの起動時と、設定を変えたときに差し替える。</summary>
    public static TimingDefaults Defaults { get; set; } = new();

    public static int GapMs(CutTime time, TimingDefaults defaults) => Math.Max(0, time.SilenceGapMs ?? defaults.SilenceGapMs);

    /// <summary>DIALOGUE の台詞の数（空行は数えない）。</summary>
    public static int LineCount(string dialogue) =>
        dialogue.Replace("\r\n", "\n").Split('\n').Count(l => l.Trim().Length > 0);

    /// <summary>
    /// カットの中の時間の割り振り（台詞・音声の数の多いほうだけ並ぶ。最低1つ）。
    /// i 番目の音声があれば「音声の長さ＋余韻」、なければ「待ち時間」。
    /// 音声がなく長さを手で入れたときは、その長さを台詞の数で等分する。
    /// </summary>
    public static List<LineSlot> Slots(Cut cut, TimingDefaults defaults)
    {
        var clips = cut.Time.Clips;
        var lines = LineCount(cut.DialogueText);
        var slots = new List<LineSlot>();
        long t = 0;
        if (clips.Count == 0 && cut.Time.ManualDurationMs is { } manual)
        {
            var n = Math.Max(1, lines);
            var total = Math.Max(0, manual);
            for (var i = 0; i < n; i++)
            {
                var end = total * (i + 1) / n;
                slots.Add(new LineSlot(t, end - t, null));
                t = end;
            }
            return slots;
        }
        var gap = GapMs(cut.Time, defaults);
        var count = Math.Max(1, Math.Max(lines, clips.Count));
        for (var i = 0; i < count; i++)
        {
            var clip = i < clips.Count ? clips[i] : null;
            var d = clip is null ? Math.Max(0, defaults.LineWaitMs) : Math.Max(0, clip.DurationMs) + gap;
            slots.Add(new LineSlot(t, d, clip));
            t += d;
        }
        return slots;
    }

    public static long TotalMs(Cut cut, TimingDefaults defaults) => Slots(cut, defaults).Sum(s => s.DurationMs);

    /// <summary>TIME 欄の説明（例: 「自動: 台詞 3 × 2.0秒」「余韻 0.3秒（設定）」）。</summary>
    public static string Hint(Cut cut, TimingDefaults defaults)
    {
        var clips = cut.Time.Clips.Count;
        var lines = Math.Max(1, LineCount(cut.DialogueText));
        if (clips == 0)
            return cut.Time.ManualDurationMs is null ? $"自動: 台詞 {lines} × {Seconds(defaults.LineWaitMs)}" : "手入力（空にすると自動）";
        var gap = cut.Time.SilenceGapMs is null ? $"余韻 {Seconds(defaults.SilenceGapMs)}（設定）" : $"余韻 {Seconds(cut.Time.SilenceGapMs.Value)}";
        return lines > clips ? $"{gap}・音声のない台詞 {lines - clips} × {Seconds(defaults.LineWaitMs)}" : gap;
    }

    private static string Seconds(int ms) => $"{ms / 1000.0:0.0#}秒";

    /// <summary>ミリ秒を「m:ss.f」形式にする（表の TIME 欄・合計の表示用）。</summary>
    public static string Format(long ms)
    {
        if (ms < 0) ms = 0;
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
    }
}
