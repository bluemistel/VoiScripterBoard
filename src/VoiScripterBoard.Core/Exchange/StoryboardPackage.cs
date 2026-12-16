using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.Core.Exchange;

// ===================== 交換パッケージ（.vsbx）の中身 =====================
// VoiScripter と絵コンテ（台本＋カットの絵）をやり取りするための zip。仕様は docs/exchange-package.md。
// 読む側は知らない項目を無視する。互いの保存形式（.vsboard / VoiScripter のプロジェクト）は読まない。

public sealed class PackageManifest
{
    public const string FormatName = "voiscripter-storyboard";
    public const int CurrentVersion = 1;

    public string Format { get; set; } = FormatName;
    public int FormatVersion { get; set; } = CurrentVersion;
    public PackageGenerator? Generator { get; set; }
    public string Title { get; set; } = "";
    public PackageVideo? Video { get; set; }
    /// <summary>話者名 → 色（#RRGGBB）。</summary>
    public Dictionary<string, string> SpeakerColors { get; set; } = [];
    public List<PackageScene> Scenes { get; set; } = [];
}

public sealed class PackageGenerator
{
    public string App { get; set; } = "";
    public string Version { get; set; } = "";
}

public sealed class PackageVideo
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Fps { get; set; }
}

public sealed class PackageScene
{
    public string Name { get; set; } = "";
    /// <summary>VoiScripter のシーンの ID（分かるときだけ）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiScripterSceneId { get; set; }
    /// <summary>台本の CSV（「話者,セリフ」、Lines と同じ内容）のパス。</summary>
    public string Script { get; set; } = "";
    /// <summary>台本の行（上から順）。カットはこの行の番号（0 から）を指す。</summary>
    public List<PackageLine> Lines { get; set; } = [];
    public List<PackageCut> Cuts { get; set; } = [];
}

public sealed class PackageLine
{
    public const string Dialogue = "dialogue";
    public const string Direction = "direction";

    /// <summary>"dialogue"（セリフ）か "direction"（ト書き）。</summary>
    public string Kind { get; set; } = Dialogue;
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>VoiScripter のブロックの ID（VoiScripter から来た行だけ）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BlockId { get; set; }
}

public sealed class PackageCut
{
    /// <summary>表の CUT と同じ番号（プロジェクト全体の通し番号）。</summary>
    public int Number { get; set; }
    /// <summary>カットの頭の行（Lines の番号）。台本の行とつながっていなければ null。</summary>
    public int? FirstLine { get; set; }
    /// <summary>このカットに使った行（Lines の番号）。</summary>
    public List<int> Lines { get; set; } = [];
    /// <summary>カットの絵（PNG）のパス。絵がなければ null。</summary>
    public string? Image { get; set; }
    public long DurationMs { get; set; }
    public string Action { get; set; } = "";
    public string Dialogue { get; set; } = "";
}

/// <summary>パッケージを読んだ結果。Files はパス → 中身（画像など）。</summary>
public sealed record PackageContent(PackageManifest Manifest, IReadOnlyDictionary<string, byte[]> Files)
{
    public byte[]? File(string? path) => path is not null && Files.TryGetValue(Normalize(path), out var bytes) ? bytes : null;

    internal static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
}

/// <summary>交換パッケージを作る・書く・読む。</summary>
public static class StoryboardPackage
{
    public const string Extension = ".vsbx";
    public const string ManifestName = "manifest.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 書き出すシーンから中身を作る。シーンごとの台本の行は:
    /// カットがみな同じ台本の行から作られていれば、その台本を丸ごと（カットに使っていない行も、VoiScripter のブロック ID も）。
    /// そうでなければ、カットの ACTION（ト書き）と DIALOGUE から作る。
    /// imageFor はカットの絵の PNG（なければ null）。返す Files は manifest 以外のファイル。
    /// </summary>
    public static (PackageManifest Manifest, Dictionary<string, byte[]> Files) Build(
        StoryboardProject project, IReadOnlyList<Scene> scenes, Func<Cut, byte[]?> imageFor, PackageGenerator? generator = null)
    {
        var manifest = new PackageManifest
        {
            Title = project.Name,
            Generator = generator,
            Video = new PackageVideo { Width = project.Video.Width, Height = project.Video.Height, Fps = project.Video.Fps },
            SpeakerColors = new Dictionary<string, string>(project.SpeakerColors),
        };
        var files = new Dictionary<string, byte[]>();
        for (var s = 0; s < scenes.Count; s++)
        {
            var scene = scenes[s];
            var prefix = $"S{s + 1:00}";
            var (lines, source, idsFor) = LinesFor(project, scene);
            var indexById = new Dictionary<string, int>();
            for (var i = 0; i < lines.Count; i++) indexById.TryAdd(lines[i].Id, i);

            var ps = new PackageScene
            {
                Name = scene.Name,
                VoiScripterSceneId = source?.SourceSceneId,
                Script = $"{prefix}_script.csv",
                Lines = lines.Select(l => new PackageLine
                {
                    Kind = l.IsDirection ? PackageLine.Direction : PackageLine.Dialogue,
                    Speaker = l.IsDirection ? "" : l.Speaker,
                    Text = l.Text,
                    BlockId = l.BlockId,
                }).ToList(),
            };
            files[ps.Script] = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ScriptExporter.ToCsv(lines))).ToArray();

            foreach (var cut in scene.Cuts)
            {
                var used = idsFor(cut).Where(indexById.ContainsKey).Select(id => indexById[id]).OrderBy(i => i).ToList();
                var pc = new PackageCut
                {
                    Number = cut.Number,
                    FirstLine = used.Count > 0 ? used[0] : null,
                    Lines = used,
                    DurationMs = cut.TotalMs,
                    Action = cut.ActionText,
                    Dialogue = cut.DialogueText,
                };
                if (imageFor(cut) is { } png)
                {
                    pc.Image = $"images/{prefix}_C{cut.Number:000}.png";
                    files[pc.Image] = png;
                }
                ps.Cuts.Add(pc);
            }
            manifest.Scenes.Add(ps);
        }
        return (manifest, files);
    }

    /// <summary>シーンの台本の行と、もとにした台本（カットから作ったときは null）、カットごとの行の Id。</summary>
    private static (List<ScriptLine> Lines, ScriptBook? Source, Func<Cut, List<string>> IdsFor) LinesFor(StoryboardProject project, Scene scene)
    {
        var linked = scene.Cuts.SelectMany(c => c.SourceLineIds).ToHashSet();
        var scripts = project.Scripts.Where(s => s.Lines.Any(l => linked.Contains(l.Id))).ToList();
        var allFound = scripts.Count == 1 && linked.All(id => scripts[0].Lines.Any(l => l.Id == id));
        var everyCutLinked = scene.Cuts.All(c => c.SourceLineIds.Count > 0 || (c.DialogueText.Trim().Length == 0 && c.ActionText.Trim().Length == 0));
        if (allFound && everyCutLinked) return (scripts[0].Lines.ToList(), scripts[0], c => c.SourceLineIds);

        // カットから作る（元のカットのつながりは変えず、作った行の Id で指す）
        var (lines, links) = ScriptSync.FromCuts(scene.Cuts, includeAction: true);
        return (lines, null, c => links.TryGetValue(c, out var ids) ? ids : []);
    }

    /// <summary>zip に書く。同じ名前のファイルがあれば置き換える。</summary>
    public static void Write(string path, PackageManifest manifest, IReadOnlyDictionary<string, byte[]> files)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
            using (var s = entry.Open()) JsonSerializer.Serialize(s, manifest, Json);
            foreach (var (name, bytes) in files)
            {
                // PNG はもう圧縮されているので、そのまま入れる
                var level = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                using var s = zip.CreateEntry(PackageContent.Normalize(name), level).Open();
                s.Write(bytes);
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>読む。形式が違えば InvalidDataException。新しい版の形式でも、分かる項目だけを読む。</summary>
    public static PackageContent Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var manifestEntry = zip.GetEntry(ManifestName) ?? throw new InvalidDataException("絵コンテのパッケージではありません（manifest.json がありません）。");
        PackageManifest manifest;
        using (var s = manifestEntry.Open())
        {
            try
            {
                manifest = JsonSerializer.Deserialize<PackageManifest>(s, Json) ?? throw new InvalidDataException("manifest.json が空です。");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("manifest.json を読めませんでした。", ex);
            }
        }
        if (manifest.Format != PackageManifest.FormatName)
            throw new InvalidDataException($"絵コンテのパッケージではありません（形式: {manifest.Format}）。");

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == ManifestName || entry.FullName.EndsWith('/')) continue;
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            files[PackageContent.Normalize(entry.FullName)] = ms.ToArray();
        }
        return new PackageContent(manifest, files);
    }

    /// <summary>
    /// パッケージのシーンを、このアプリの台本とシーン（カット）にする。カットの絵は呼び出し側で置く（Images: カット → 画像のパス）。
    /// 台本の行がないシーンは、カットの DIALOGUE から台本を作らない（カットだけ作る）。
    /// </summary>
    public static List<(ScriptBook Script, Scene Scene, Dictionary<Cut, string> Images)> ToProject(PackageManifest manifest)
    {
        var result = new List<(ScriptBook, Scene, Dictionary<Cut, string>)>();
        foreach (var ps in manifest.Scenes)
        {
            var script = new ScriptBook { Name = string.IsNullOrWhiteSpace(ps.Name) ? "台本" : ps.Name, SourceSceneId = ps.VoiScripterSceneId };
            foreach (var pl in ps.Lines)
            {
                var line = new ScriptLine { Text = pl.Text ?? "", BlockId = pl.BlockId };
                line.SetSpeaker(pl.Kind == PackageLine.Direction ? null : pl.Speaker);
                script.Lines.Add(line);
            }
            var scene = new Scene { Name = script.Name };
            var images = new Dictionary<Cut, string>();
            foreach (var pc in ps.Cuts)
            {
                var cut = new Cut { ActionText = pc.Action ?? "", DialogueText = pc.Dialogue ?? "" };
                cut.SourceLineIds = pc.Lines.Where(i => i >= 0 && i < script.Lines.Count).Select(i => script.Lines[i].Id).ToList();
                if (!string.IsNullOrEmpty(pc.Image)) images[cut] = pc.Image;
                scene.Cuts.Add(cut);
            }
            result.Add((script, scene, images));
        }
        return result;
    }
}
