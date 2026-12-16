using System.IO;
using System.Text.Json;

namespace VoiScripterBoard.Paint;

/// <summary>ブラシの区分。P キーはペン系、B キーはブラシ系で最後に使ったものに切り替える。</summary>
public enum BrushKind
{
    Pen,
    Brush,
    Eraser,
}

/// <summary>ブラシプリセット（.myb）。</summary>
public sealed record BrushPreset(string Name, string Json, bool IsEraser, BrushKind DefaultKind = BrushKind.Brush)
{
    public override string ToString() => Name;
}

/// <summary>アプリと一緒に配る mypaint-brushes（CC0）を読み込む。</summary>
public static class BrushLibrary
{
    // 表示名・既定の並び順・区分。ファイル名（フォルダ名_ブラシ名）で対応させる。
    private static readonly (string File, string Name, BrushKind Kind)[] Curated =
    [
        ("deevad_2B_pencil", "鉛筆 2B", BrushKind.Pen),
        ("deevad_4H_pencil", "鉛筆 4H", BrushKind.Pen),
        ("deevad_ballpen", "ボールペン", BrushKind.Pen),
        ("deevad_liner", "ライナー", BrushKind.Pen),
        ("classic_pen", "ペン", BrushKind.Pen),
        ("classic_marker_small", "マーカー（細）", BrushKind.Pen),
        ("classic_marker_fat", "マーカー（太）", BrushKind.Brush),
        ("deevad_basic_digital_brush", "筆", BrushKind.Brush),
        ("deevad_airbrush", "エアブラシ", BrushKind.Brush),
        ("deevad_chalk", "チョーク", BrushKind.Brush),
        ("classic_charcoal", "木炭", BrushKind.Brush),
        ("deevad_large_hard_eraser", "消しゴム", BrushKind.Eraser),
    ];

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "Brushes");

    public static List<BrushPreset> Load(string? directory = null)
    {
        directory ??= DefaultDirectory;
        var result = new List<BrushPreset>();
        if (!Directory.Exists(directory)) return result;

        var files = Directory.GetFiles(directory, "*.myb").ToDictionary(p => Path.GetFileNameWithoutExtension(p)!, StringComparer.OrdinalIgnoreCase);
        foreach (var (file, name, kind) in Curated)
        {
            if (files.Remove(file, out var path)) result.Add(Read(path, name, kind));
        }
        // 利用者が追加した .myb はファイル名のまま後ろに並べる（区分はブラシ系。消しゴムの設定なら消しゴム）
        foreach (var (file, path) in files.OrderBy(kv => kv.Key)) result.Add(Read(path, file, BrushKind.Brush));
        return result;
    }

    /// <summary>利用者が並べ替えた順（名前の並び）にする。並びにないブラシは元の順で後ろに付ける。</summary>
    public static List<BrushPreset> Arrange(IEnumerable<BrushPreset> presets, IReadOnlyList<string>? order)
    {
        var list = presets.ToList();
        if (order is null || order.Count == 0) return list;
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < order.Count; i++) rank.TryAdd(order[i], i);
        return list
            .Select((p, i) => (p, i))
            .OrderBy(x => rank.TryGetValue(x.p.Name, out var r) ? r : order.Count + x.i)
            .Select(x => x.p)
            .ToList();
    }

    private static BrushPreset Read(string path, string name, BrushKind kind)
    {
        var json = File.ReadAllText(path);
        var eraser = IsEraserPreset(json);
        return new BrushPreset(name, json, eraser, eraser ? BrushKind.Eraser : kind);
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
