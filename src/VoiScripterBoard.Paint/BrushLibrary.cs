using System.IO;
using System.Text.Json;

namespace VoiScripterBoard.Paint;

/// <summary>ブラシプリセット（.myb）。</summary>
public sealed record BrushPreset(string Name, string Json, bool IsEraser)
{
    public override string ToString() => Name;
}

/// <summary>アプリと一緒に配る mypaint-brushes（CC0）を読み込む。</summary>
public static class BrushLibrary
{
    // 表示名と並び順。ファイル名（フォルダ名_ブラシ名）で対応させる。
    private static readonly (string File, string Name)[] Curated =
    [
        ("deevad_2B_pencil", "鉛筆 2B"),
        ("deevad_4H_pencil", "鉛筆 4H"),
        ("deevad_ballpen", "ボールペン"),
        ("deevad_liner", "ライナー"),
        ("classic_pen", "ペン"),
        ("classic_marker_small", "マーカー（細）"),
        ("classic_marker_fat", "マーカー（太）"),
        ("deevad_basic_digital_brush", "筆"),
        ("deevad_airbrush", "エアブラシ"),
        ("deevad_chalk", "チョーク"),
        ("classic_charcoal", "木炭"),
        ("deevad_large_hard_eraser", "消しゴム"),
    ];

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "Brushes");

    public static List<BrushPreset> Load(string? directory = null)
    {
        directory ??= DefaultDirectory;
        var result = new List<BrushPreset>();
        if (!Directory.Exists(directory)) return result;

        var files = Directory.GetFiles(directory, "*.myb").ToDictionary(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        foreach (var (file, name) in Curated)
        {
            if (files.Remove(file, out var path)) result.Add(Read(path, name));
        }
        // 利用者が追加した .myb はファイル名のまま後ろに並べる
        foreach (var (file, path) in files.OrderBy(kv => kv.Key)) result.Add(Read(path, file));
        return result;
    }

    private static BrushPreset Read(string path, string name)
    {
        var json = File.ReadAllText(path);
        return new BrushPreset(name, json, IsEraserPreset(json));
    }

    private static bool IsEraserPreset(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("settings", out var settings)
                && settings.TryGetProperty("eraser", out var eraser)
                && eraser.TryGetProperty("base_value", out var bv)
                && bv.GetDouble() > 0.5;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
