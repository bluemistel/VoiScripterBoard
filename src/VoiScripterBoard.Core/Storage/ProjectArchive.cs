using System.IO.Compression;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Storage;

/// <summary>
/// 絵コンテを1つのファイル（.vsboard）に保存する。中身は zip で、
///   project.vsb.json  … 台本・カット・TIME など（ProjectStore と同じ形式）
///   pictures/...      … 絵の PNG（プロジェクトが参照しているものだけ）
/// 編集中は作業フォルダに展開して使い、保存のたびに作業フォルダから zip を作り直す。
/// 音声はファイルに含めず、元の場所を参照する。
/// </summary>
public static class ProjectArchive
{
    public const string Extension = ".vsboard";

    public static bool IsArchivePath(string path) => string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>プロジェクトが参照している絵のファイル（作業フォルダからの相対パス、'/' 区切り）。</summary>
    public static IReadOnlyList<string> ReferencedFiles(StoryboardProject project)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cut in project.AllCuts())
        {
            var paths = cut.Picture.Layers.Select(l => l.File).Append(cut.Picture.FlatFile);
            foreach (var p in paths)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                var rel = p.Replace('\\', '/');
                if (seen.Add(rel)) files.Add(rel);
            }
        }
        return files;
    }

    /// <summary>
    /// 作業フォルダの内容から .vsboard を書く。途中で失敗しても元のファイルを壊さないよう、一時ファイルに書いてから置き換える。
    /// 見つからなかった絵のファイル（相対パス）を返す。
    /// </summary>
    public static IReadOnlyList<string> Save(StoryboardProject project, string workFolder, string filePath)
    {
        ProjectStore.Save(project, workFolder);
        var missing = new List<string>();
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = filePath + ".tmp";
        try
        {
            using (var stream = File.Create(tmp))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(ProjectStore.ProjectFilePath(workFolder), ProjectStore.ProjectFileName, CompressionLevel.Optimal);
                foreach (var rel in ReferencedFiles(project))
                {
                    var full = ResolveInside(workFolder, rel);
                    if (full is null || !File.Exists(full))
                    {
                        missing.Add(rel);
                        continue;
                    }
                    // PNG はもう圧縮されているので、そのまま入れる（保存を速くする）
                    zip.CreateEntryFromFile(full, rel, CompressionLevel.NoCompression);
                }
            }
            File.Move(tmp, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        return missing;
    }

    /// <summary>.vsboard を作業フォルダに展開して読み込む。</summary>
    public static StoryboardProject Open(string filePath, string workFolder)
    {
        Directory.CreateDirectory(workFolder);
        using (var zip = ZipFile.OpenRead(filePath))
        {
            if (zip.GetEntry(ProjectStore.ProjectFileName) is null)
                throw new InvalidDataException("VoiScripterBoard の絵コンテファイルではありません。");
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue; // フォルダ
                // zip の中のパスで作業フォルダの外へ書き出さないようにする
                var full = ResolveInside(workFolder, entry.FullName)
                    ?? throw new InvalidDataException($"ファイルの中に不正なパスがあります: {entry.FullName}");
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                entry.ExtractToFile(full, overwrite: true);
            }
        }
        return ProjectStore.Load(workFolder);
    }

    /// <summary>
    /// 以前のフォルダ形式（project.vsb.json と pictures/）のプロジェクトを作業フォルダに取り込んで読み込む。
    /// 元のフォルダは変更しない。
    /// </summary>
    public static StoryboardProject ImportFolder(string folder, string workFolder)
    {
        var project = ProjectStore.Load(folder);
        Directory.CreateDirectory(workFolder);
        foreach (var rel in ReferencedFiles(project))
        {
            var src = ResolveInside(folder, rel);
            var dst = ResolveInside(workFolder, rel);
            if (src is null || dst is null || !File.Exists(src)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst, overwrite: true);
        }
        ProjectStore.Save(project, workFolder);
        return project;
    }

    /// <summary>root からの相対パスを絶対パスにする。root の外を指すなら null。</summary>
    public static string? ResolveInside(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
