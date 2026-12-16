using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Storage;

/// <summary>
/// プロジェクトのフォルダ（作業フォルダ、または以前のフォルダ形式の保存先）。
///   {フォルダ}/project.vsb.json  … 台本・シーン・カット・TIME など
///   {フォルダ}/pictures/{カットId}/{版}/layer_N.png, flat.png … 絵（描き直すたびに新しい版のフォルダに書く）
/// 絵のパスはフォルダからの相対パスで持つ。利用者が保存するファイルは ProjectArchive（.vsboard）。
/// </summary>
public static class ProjectStore
{
    public const string ProjectFileName = "project.vsb.json";
    public const string PicturesDirName = "pictures";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string ProjectFilePath(string folder) => Path.Combine(folder, ProjectFileName);

    public static string PictureDir(string folder, Cut cut) => Path.Combine(folder, PicturesDirName, cut.Id);

    public static void Save(StoryboardProject project, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = ProjectFilePath(folder);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToJson(project));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>別のフォルダへ保存する。絵のフォルダも一緒にコピーする。</summary>
    public static void SaveAs(StoryboardProject project, string? oldFolder, string newFolder)
    {
        if (oldFolder is not null && !PathsEqual(oldFolder, newFolder))
        {
            var src = Path.Combine(oldFolder, PicturesDirName);
            if (Directory.Exists(src)) CopyDirectory(src, Path.Combine(newFolder, PicturesDirName));
        }
        Save(project, newFolder);
    }

    public static StoryboardProject Load(string folder) => FromJson(File.ReadAllText(ProjectFilePath(folder)));

    public static string ToJson(StoryboardProject project) => JsonSerializer.Serialize(project, JsonOptions);

    public static StoryboardProject FromJson(string json)
    {
        var project = JsonSerializer.Deserialize<StoryboardProject>(json, JsonOptions)
            ?? throw new InvalidDataException("プロジェクトファイルを読み込めませんでした。");
        if (project.Version > StoryboardProject.CurrentVersion)
            throw new InvalidDataException("新しいバージョンで保存されたプロジェクトです。アプリを更新してください。");
        project.MigrateLegacyScripts();
        project.MigrateLegacyTiming();
        project.Renumber();
        return project;
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src)) File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(src)) CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }
}
