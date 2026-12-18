using System.IO;
using System.Text.Json;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Services;

/// <summary>アプリの設定（%APPDATA%\VoiScripterBoard\settings.json）。</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";

    /// <summary>起動したときにスタート画面を出す。</summary>
    public bool ShowStartScreen { get; set; } = true;

    /// <summary>絵コンテ表の列幅（列キー → 幅）。ヘッダーで変えた幅を次回も使う。</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];

    /// <summary>可変幅の列を比率として保存した設定か（0.1.0 の最初の版は固定幅で保存していた）。</summary>
    public bool StarColumnsAsRatio { get; set; }

    public double ScriptPanelWidth { get; set; } = 380;

    /// <summary>ト書きとして扱う話者名。</summary>
    public List<string> DirectionSpeakerNames { get; set; } = ["ト書き"];

    /// <summary>台詞（音声）ごとの余韻（ミリ秒）。カットごとに変えていなければこの値を使う。</summary>
    public int DefaultSilenceGapMs { get; set; } = CutTime.DefaultSilenceGapMs;

    /// <summary>0.4.0 まで使っていた、音声がないカットの長さ。0.5.0 からは台詞の数 × <see cref="LineWaitMs"/>。</summary>
    public int DefaultManualDurationMs { get; set; } = CutTime.DefaultManualDurationMs;

    /// <summary>音声のない台詞1つあたりの待ち時間（ミリ秒）。</summary>
    public int LineWaitMs { get; set; } = TimingDefaults.DefaultLineWaitMs;

    /// <summary>字幕の見た目（プレビュー・動画・ymmp）。</summary>
    public SubtitleStyle Subtitle { get; set; } = new();

    /// <summary>カットの長さの計算に使う値。</summary>
    public TimingDefaults CreateTiming() => new(Math.Max(0, LineWaitMs), Math.Max(0, DefaultSilenceGapMs));

    public List<string> RecentProjects { get; set; } = [];

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public string? PaintBrushName { get; set; }
    public double PaintBrushSize { get; set; } = 3;
    /// <summary>ブラシごとの太さ（ブラシ名 → 半径 px）。</summary>
    public Dictionary<string, double> PaintBrushSizes { get; set; } = [];
    /// <summary>筆圧で太さを変える強さ（0〜1）。</summary>
    public double PaintPressureSize { get; set; } = 0.6;
    public string PaintColor { get; set; } = "#2B2B2B";
    /// <summary>描画画面のカスタム色（#RRGGBB、9 色）。ダブルクリックで色を選んだもの。</summary>
    public List<string> PaintCustomColors { get; set; } = [];
    /// <summary>ブラシ一覧の並び（ブラシ名）。ドラッグで並べ替えた順。</summary>
    public List<string> PaintBrushOrder { get; set; } = [];
    /// <summary>ペン系・ブラシ系を変えたブラシ（ブラシ名 → "Pen" / "Brush"）。</summary>
    public Dictionary<string, string> PaintBrushKinds { get; set; } = [];
    /// <summary>P キーで選ぶ、最後に使ったペン系のブラシ。</summary>
    public string? PaintLastPen { get; set; }
    /// <summary>B キーで選ぶ、最後に使ったブラシ系のブラシ。</summary>
    public string? PaintLastBrush { get; set; }
    /// <summary>消しゴムの道具で使うブラシの形。</summary>
    public string? PaintEraserName { get; set; }
    /// <summary>消しゴム（軟らかい・硬い）ごとの「筆圧で太さを変える」。ブラシは PaintPressureSize。</summary>
    public Dictionary<string, double> PaintEraserPressures { get; set; } = [];

    /// <summary>前回の書き出し形式（ExportFormat の名前）。</summary>
    public string ExportFormat { get; set; } = "Ymmp";
    public bool YmmpPerScene { get; set; }
    public bool YmmpSubtitles { get; set; } = true;
    public bool YmmpSubtitleWithoutSpeaker { get; set; } = true;
    public string? LastExportFolder { get; set; }

    /// <summary>前回「音声フォルダから割り当て」で選んだフォルダ。</summary>
    public string? LastVoiceFolder { get; set; }

    /// <summary>音声フォルダのサブフォルダも探す。</summary>
    public bool VoiceIncludeSubfolders { get; set; } = true;
    public bool VideoSubtitles { get; set; } = true;

    /// <summary>ffmpeg.exe の場所。空なら PATH から探す。</summary>
    public string? FfmpegPath { get; set; }

    public static string Directory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiScripterBoard");

    private static string FilePath => Path.Combine(Directory, "settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
                if (!loaded.StarColumnsAsRatio) loaded.ColumnWidths.Clear();
                return loaded;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 壊れた設定は無視して既定値で起動する
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 設定が保存できなくても作業は続けられる
        }
    }

    public void AddRecent(string folder)
    {
        RecentProjects.RemoveAll(p => string.Equals(p, folder, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, folder);
        if (RecentProjects.Count > 10) RecentProjects.RemoveRange(10, RecentProjects.Count - 10);
    }
}
