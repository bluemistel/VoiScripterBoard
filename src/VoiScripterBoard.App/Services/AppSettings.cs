using System.IO;
using System.Text.Json;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Services;

/// <summary>アプリの設定（%APPDATA%\VoiScripterBoard\settings.json）。</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";

    /// <summary>絵コンテ表の列幅（列キー → 幅）。ヘッダーで変えた幅を次回も使う。</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];

    /// <summary>可変幅の列を比率として保存した設定か（0.1.0 の最初の版は固定幅で保存していた）。</summary>
    public bool StarColumnsAsRatio { get; set; }

    public double ScriptPanelWidth { get; set; } = 380;

    /// <summary>ト書きとして扱う話者名。</summary>
    public List<string> DirectionSpeakerNames { get; set; } = ["ト書き"];

    public int DefaultSilenceGapMs { get; set; } = CutTime.DefaultSilenceGapMs;

    public int DefaultManualDurationMs { get; set; } = CutTime.DefaultManualDurationMs;

    public List<string> RecentProjects { get; set; } = [];

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public string? PaintBrushName { get; set; }
    public double PaintBrushSize { get; set; } = 3;
    public string PaintColor { get; set; } = "#2B2B2B";

    /// <summary>前回の書き出し形式（ExportFormat の名前）。</summary>
    public string ExportFormat { get; set; } = "Ymmp";
    public bool YmmpPerScene { get; set; }
    public bool YmmpSubtitles { get; set; } = true;
    public bool YmmpSubtitleWithoutSpeaker { get; set; } = true;
    public string? LastExportFolder { get; set; }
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
