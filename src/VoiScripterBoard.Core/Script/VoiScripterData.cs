using System.Text.Json;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Script;

public sealed record CharacterInfo(string Id, string Name, string? Color);

/// <summary>
/// VoiScripter が出力するキャラクター設定 CSV と、プロジェクト JSON を読む。
/// どちらも任意。話者の色とシーン構成を取り込むために使う。
/// </summary>
public static class VoiScripterData
{
    /// <summary>キャラクター設定 CSV（ID,名前,アイコン,グループ,背景色,…）。</summary>
    public static List<CharacterInfo> ParseCharactersCsv(string text)
    {
        var result = new List<CharacterInfo>();
        var rows = CsvParser.Parse(text);
        foreach (var (row, i) in rows.Select((r, i) => (r, i)))
        {
            if (row.Count < 2) continue;
            if (i == 0 && row[0].Trim().Contains("ID", StringComparison.OrdinalIgnoreCase)) continue;
            var name = row[1].Trim();
            if (name.Length == 0) continue;
            var color = row.Count >= 5 ? NormalizeColor(row[4]) : null;
            result.Add(new CharacterInfo(row[0].Trim(), name, color));
        }
        return result;
    }

    /// <summary>
    /// プロジェクト JSON（{name, scenes:[{name, scripts:[{blocks:[{characterId,text}], characters:[…]}]}]}）を、
    /// VoiScripter のシーンごとの台本に変換する。
    /// 話者名は、台本内の characters → 引数の characters（キャラクター設定 CSV）の順に ID で探す。
    /// </summary>
    public static (string ProjectName, List<ScriptBook> Scripts, List<CharacterInfo> Characters) ParseProjectJson(
        string json, IReadOnlyCollection<CharacterInfo>? knownCharacters = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var projectName = root.TryGetProperty("name", out var pn) ? pn.GetString() ?? "" : "";

        var byId = new Dictionary<string, CharacterInfo>(StringComparer.Ordinal);
        foreach (var c in knownCharacters ?? []) byId.TryAdd(c.Id, c);

        var scenes = new List<ScriptBook>();
        if (!root.TryGetProperty("scenes", out var scenesEl) || scenesEl.ValueKind != JsonValueKind.Array)
            throw new FormatException("VoiScripter のプロジェクト JSON ではありません（scenes がありません）。");

        foreach (var sceneEl in scenesEl.EnumerateArray())
        {
            var scene = new ScriptBook
            {
                Name = sceneEl.TryGetProperty("name", out var sn) ? sn.GetString() ?? "シーン" : "シーン",
                SourceSceneId = sceneEl.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : null,
            };
            if (sceneEl.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Array)
            {
                foreach (var script in scripts.EnumerateArray())
                {
                    if (script.TryGetProperty("characters", out var chars) && chars.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var ch in chars.EnumerateArray())
                        {
                            var id = ch.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                            var name = ch.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                            if (id is null || name is null) continue;
                            var color = ch.TryGetProperty("backgroundColor", out var bc) ? NormalizeColor(bc.GetString()) : null;
                            byId[id] = new CharacterInfo(id, name, color);
                        }
                    }

                    if (!script.TryGetProperty("blocks", out var blocks) || blocks.ValueKind != JsonValueKind.Array) continue;
                    foreach (var block in blocks.EnumerateArray())
                    {
                        var text = block.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                        var charId = block.TryGetProperty("characterId", out var cid) ? cid.GetString() ?? "" : "";
                        // ブロックの ID は残しておく（絵コンテを VoiScripter の台本に差し込むときに、どのブロックか分かるように）
                        var blockId = block.TryGetProperty("id", out var bid) && bid.ValueKind == JsonValueKind.String ? bid.GetString() : null;
                        if (charId.Length == 0)
                        {
                            scene.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Direction, Text = text, BlockId = blockId });
                        }
                        else
                        {
                            var speaker = byId.TryGetValue(charId, out var info) ? info.Name : charId;
                            scene.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = speaker, Text = text, BlockId = blockId });
                        }
                    }
                }
            }
            scenes.Add(scene);
        }

        return (projectName, scenes, byId.Values.ToList());
    }

    /// <summary>#RRGGBB / #RGB を #RRGGBB にそろえる。それ以外は null。</summary>
    public static string? NormalizeColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (!v.StartsWith('#')) return null;
        var hex = v[1..];
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) return null;
        return "#" + hex.ToUpperInvariant();
    }
}
