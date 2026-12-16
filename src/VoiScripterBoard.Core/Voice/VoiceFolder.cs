using System.Text.RegularExpressions;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.Core.Voice;

/// <summary>
/// 音声ファイル1つと、同じ名前の txt に書かれた台詞。
/// Speaker はファイル名から読んだ話者（読めなければ null）。SortKey は録った順（ファイル名の日時、なければ更新日時）。
/// </summary>
public sealed record VoiceFile(string Path, string Text, string? Speaker, string SortKey)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

public sealed record VoiceFolderScan(IReadOnlyList<VoiceFile> Files, IReadOnlyList<string> WithoutText);

/// <summary>
/// 合成音声ソフトが書き出したフォルダ（音声と、同じ名前の txt）を読む。
/// 例: <c>20260101_120000_001_123456_話者_スタイル_本文の先頭….wav</c> と同じ名前の .txt（本文の全文）。
/// 話者はファイル名の中から、知っている話者名をいちばん長く一致したもので決める（フォルダ名は話者とは限らない）。
/// </summary>
public static partial class VoiceFolder
{
    public static readonly IReadOnlyCollection<string> DefaultAudioExtensions =
        [".wav", ".mp3", ".m4a", ".aac", ".wma", ".flac", ".aiff", ".aif", ".ogg"];

    public static VoiceFolderScan Scan(string folder, IEnumerable<string> knownSpeakers, bool includeSubfolders,
        IReadOnlyCollection<string>? audioExtensions = null)
    {
        var extensions = new HashSet<string>(audioExtensions ?? DefaultAudioExtensions, StringComparer.OrdinalIgnoreCase);
        // 長い名前から探す（「めたん」と「四国めたん」のような重なりで、長いほうを選ぶ）
        var speakers = knownSpeakers.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct()
            .OrderByDescending(s => s.Length).ToList();
        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        var files = new List<VoiceFile>();
        var withoutText = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*", option))
        {
            if (!extensions.Contains(System.IO.Path.GetExtension(path))) continue;
            var txt = System.IO.Path.ChangeExtension(path, ".txt");
            if (!File.Exists(txt))
            {
                withoutText.Add(path);
                continue;
            }
            string text;
            try
            {
                text = ScriptImporter.ReadText(File.ReadAllBytes(txt)).Trim();
            }
            catch (IOException)
            {
                withoutText.Add(path);
                continue;
            }
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            files.Add(new VoiceFile(path, text, SpeakerFromName(name, speakers), SortKeyFor(path, name)));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.SortKey, b.SortKey));
        return new VoiceFolderScan(files, withoutText);
    }

    /// <summary>ファイル名に含まれる話者（長い名前を優先）。</summary>
    public static string? SpeakerFromName(string fileName, IReadOnlyList<string> speakersLongestFirst) =>
        speakersLongestFirst.FirstOrDefault(s => fileName.Contains(s, StringComparison.Ordinal));

    [GeneratedRegex(@"(?<!\d)(?<d>\d{8})[_-]?(?<t>\d{6})(?!\d)")]
    private static partial Regex StampPattern();

    /// <summary>録った順の並べ替えキー。ファイル名の「日付_時刻」、なければ更新日時。同じ時刻はファイル名順。</summary>
    private static string SortKeyFor(string path, string name)
    {
        var m = StampPattern().Match(name);
        var stamp = m.Success ? m.Groups["d"].Value + m.Groups["t"].Value : File.GetLastWriteTime(path).ToString("yyyyMMddHHmmss");
        return stamp + "|" + name;
    }
}
