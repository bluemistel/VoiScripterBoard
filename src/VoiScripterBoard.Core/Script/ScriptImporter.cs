using System.Text;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Script;

public sealed class ScriptImportOptions
{
    /// <summary>この話者名の行はト書きとして扱う。VoiScripter の出力は「ト書き」。</summary>
    public IReadOnlyCollection<string> DirectionSpeakerNames { get; init; } = ["ト書き"];
}

/// <summary>
/// 「話者,セリフ」形式の台本（VoiScripter の CSV / TXT 出力）を読み込む。
/// - 話者が予約名（既定「ト書き」）の行と、1列だけの行（カンマなし）はト書き
/// - セリフ内の改行はリテラルの <c>\n</c> で書かれているので改行に戻す
/// - 3列目（ユーザープリセット名）は保持するだけ
/// </summary>
public static class ScriptImporter
{
    static ScriptImporter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static List<ScriptLine> Parse(string text, ScriptImportOptions? options = null)
    {
        options ??= new ScriptImportOptions();
        var reserved = new HashSet<string>(options.DirectionSpeakerNames.Select(n => n.Trim()), StringComparer.Ordinal);

        var lines = new List<ScriptLine>();
        var rows = CsvParser.Parse(text);
        for (var r = 0; r < rows.Count; r++)
        {
            var cells = rows[r];
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            if (r == 0 && IsHeaderRow(cells)) continue;

            if (cells.Count == 1)
            {
                lines.Add(new ScriptLine { Kind = ScriptLineKind.Direction, Text = Unescape(cells[0].Trim()) });
                continue;
            }

            var speaker = cells[0].Trim();
            var body = Unescape(cells[1].Trim());
            var preset = cells.Count >= 3 && !string.IsNullOrWhiteSpace(cells[2]) ? cells[2].Trim() : null;

            if (reserved.Contains(speaker))
            {
                lines.Add(new ScriptLine { Kind = ScriptLineKind.Direction, Text = body });
            }
            else
            {
                lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = speaker, Text = body, Preset = preset });
            }
        }
        return lines;
    }

    /// <summary>台本ファイルを1つ読み込む。</summary>
    public static ScriptBook ImportFile(string path, ScriptImportOptions? options = null, string? name = null)
    {
        var text = ReadText(File.ReadAllBytes(path));
        var script = new ScriptBook { Name = name ?? SceneNameFromFileName(Path.GetFileNameWithoutExtension(path)) };
        foreach (var line in Parse(text, options)) script.Lines.Add(line);
        return script;
    }

    /// <summary>
    /// 複数の台本ファイルを読み込む。1ファイル = 1台本。
    /// VoiScripter のシーン別出力（{プロジェクト}_{シーン}_full.csv）は、共通の先頭部分を外して台本の名前にする。
    /// </summary>
    public static List<ScriptBook> ImportFiles(IReadOnlyList<string> paths, ScriptImportOptions? options = null)
    {
        var names = SceneNamesForFiles(paths.Select(p => Path.GetFileNameWithoutExtension(p)).ToList());
        var scripts = new List<ScriptBook>();
        for (var i = 0; i < paths.Count; i++) scripts.Add(ImportFile(paths[i], options, names[i]));
        return scripts;
    }

    /// <summary>UTF-8（BOM あり/なし）として読み、UTF-8 として不正なら Shift_JIS で読む。</summary>
    public static string ReadText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(932).GetString(bytes);
        }
    }

    internal static string Unescape(string text) => text.Replace("\\n", "\n");

    private static bool IsHeaderRow(List<string> cells) =>
        cells.Count >= 2 && cells[0].Trim() == "話者" && cells[1].Trim() is "セリフ" or "台詞" or "テキスト";

    private static readonly string[] ExportSuffixes = ["_full", "_serif-only", "_with_togaki"];

    /// <summary>ファイル名1つからシーン名を推定する（出力の種類を表す末尾を外す）。</summary>
    public static string SceneNameFromFileName(string fileName)
    {
        var name = StripExportSuffix(fileName);
        const string allScenes = "_all_scenes";
        var idx = name.IndexOf(allScenes, StringComparison.Ordinal);
        if (idx > 0) name = name[..idx];
        return string.IsNullOrWhiteSpace(name) ? fileName : name;
    }

    /// <summary>複数ファイルのシーン名。全ファイルに共通する「…_」までの先頭部分（プロジェクト名）を外す。</summary>
    public static List<string> SceneNamesForFiles(IReadOnlyList<string> fileNames)
    {
        var stripped = fileNames.Select(StripExportSuffix).ToList();
        if (stripped.Count < 2) return fileNames.Select(SceneNameFromFileName).ToList();

        var prefix = CommonPrefix(stripped);
        var cut = prefix.LastIndexOf('_');
        if (cut < 0) return fileNames.Select(SceneNameFromFileName).ToList();

        return stripped.Select((s, i) =>
        {
            var rest = s[(cut + 1)..];
            return string.IsNullOrWhiteSpace(rest) ? SceneNameFromFileName(fileNames[i]) : rest;
        }).ToList();
    }

    private static string StripExportSuffix(string name)
    {
        foreach (var suffix in ExportSuffixes)
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal)) return name[..^suffix.Length];
        }
        return name;
    }

    private static string CommonPrefix(IReadOnlyList<string> values)
    {
        var prefix = values[0];
        foreach (var v in values.Skip(1))
        {
            var n = 0;
            while (n < prefix.Length && n < v.Length && prefix[n] == v[n]) n++;
            prefix = prefix[..n];
        }
        return prefix;
    }
}
