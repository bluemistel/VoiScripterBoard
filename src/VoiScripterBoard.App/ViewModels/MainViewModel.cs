using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;
using VoiScripterBoard.Core.Storage;

namespace VoiScripterBoard.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly string _unsavedFolder;
    private readonly DispatcherTimer _autosave;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private StoryboardProject _project = new();

    /// <summary>保存先フォルダ。まだ保存していなければ null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle), nameof(WorkingFolder))]
    private string? _projectFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScene))]
    private Scene? _selectedScene;

    [ObservableProperty]
    private Cut? _selectedCut;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

    [ObservableProperty]
    private string _statusMessage = "";

    public ObservableCollection<ScriptLineItem> ScriptItems { get; } = [];

    public bool HasScene => SelectedScene is not null;

    public string WindowTitle => $"{Project.Name}{(IsDirty ? " *" : "")} - VoiScripterBoard";

    /// <summary>絵を置くフォルダ。未保存のプロジェクトは一時フォルダに置き、保存時に移す。</summary>
    public string WorkingFolder => ProjectFolder ?? _unsavedFolder;

    public string SceneTotalText => SelectedScene is null ? "" :
        $"このシーン {SelectedScene.Cuts.Count} カット・{CutTiming.Format(SelectedScene.Cuts.Sum(c => c.Time.TotalMs))}";

    public string ProjectTotalText => $"全体 {Project.AllCuts().Count()} カット・{CutTiming.Format(Project.TotalMs())}";

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        _unsavedFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VoiScripterBoard", "unsaved", Guid.NewGuid().ToString("N"));
        Attach(Project);

        _autosave = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _autosave.Tick += (_, _) =>
        {
            if (IsDirty && ProjectFolder is not null) TrySave(ProjectFolder, "自動保存しました");
        };
        _autosave.Start();
    }

    // ===================== プロジェクト =====================

    public void NewProject()
    {
        Detach(Project);
        Project = new StoryboardProject();
        ProjectFolder = null;
        Attach(Project);
        SelectedScene = null;
        IsDirty = false;
        StatusMessage = "新しい絵コンテを作りました。台本を読み込んでください。";
    }

    public void OpenProjectFolder(string folder)
    {
        if (!File.Exists(ProjectStore.ProjectFilePath(folder)))
            throw new FileNotFoundException("このフォルダには絵コンテのプロジェクト（project.vsb.json）がありません。", folder);
        var project = ProjectStore.Load(folder);
        Detach(Project);
        Project = project;
        ProjectFolder = folder;
        Attach(Project);
        SelectedScene = Project.Scenes.FirstOrDefault();
        IsDirty = false;
        _settings.AddRecent(folder);
        StatusMessage = $"開きました: {folder}";
    }

    public void Save(string folder)
    {
        if (ProjectFolder is null || !string.Equals(Path.GetFullPath(ProjectFolder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
        {
            ProjectStore.SaveAs(Project, WorkingFolder, folder);
            ProjectFolder = folder;
        }
        else
        {
            ProjectStore.Save(Project, folder);
        }
        if (string.IsNullOrWhiteSpace(Project.Name) || Project.Name == StoryboardProject.DefaultName)
        {
            Project.Name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            ProjectStore.Save(Project, folder);
            OnPropertyChanged(nameof(WindowTitle));
        }
        IsDirty = false;
        _settings.AddRecent(folder);
        StatusMessage = $"保存しました: {folder}";
    }

    private void TrySave(string folder, string message)
    {
        try
        {
            Save(folder);
            StatusMessage = $"{message}（{DateTime.Now:HH:mm}）";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"保存できませんでした: {ex.Message}";
        }
    }

    // ===================== 台本の読み込み =====================

    private ScriptImportOptions CreateImportOptions() => new() { DirectionSpeakerNames = _settings.DirectionSpeakerNames };

    /// <summary>台本ファイル（1ファイル = 1シーン）を読み込んでシーンを追加する。</summary>
    public void ImportScripts(IReadOnlyList<string> paths)
    {
        var scenes = ScriptImporter.ImportFiles(paths, CreateImportOptions());
        AddScenes(scenes);
        if (Project.Scenes.Count == scenes.Count && paths.Count == 1)
            Project.Name = ScriptImporter.SceneNameFromFileName(Path.GetFileNameWithoutExtension(paths[0]));
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"台本を読み込みました（{scenes.Count} シーン・{scenes.Sum(s => s.Lines.Count)} 行）";
    }

    /// <summary>VoiScripter のプロジェクト JSON を読み込む（シーン構成と話者の色を取り込む）。</summary>
    public void ImportVoiScripterProject(string path)
    {
        var known = Project.SpeakerColors.Select(kv => new CharacterInfo(kv.Key, kv.Key, kv.Value)).ToList();
        var (name, scenes, characters) = VoiScripterData.ParseProjectJson(ScriptImporter.ReadText(File.ReadAllBytes(path)), known);
        foreach (var c in characters.Where(c => c.Color is not null)) Project.SpeakerColors[c.Name] = c.Color!;
        AddScenes(scenes);
        if (Project.Scenes.Count == scenes.Count && name.Length > 0) Project.Name = name;
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"VoiScripter のプロジェクトを読み込みました（{scenes.Count} シーン）";
    }

    /// <summary>VoiScripter のキャラクター設定 CSV から話者の色を取り込む。</summary>
    public void ImportCharacterColors(string path)
    {
        var chars = VoiScripterData.ParseCharactersCsv(ScriptImporter.ReadText(File.ReadAllBytes(path)));
        var n = 0;
        foreach (var c in chars.Where(c => c.Color is not null))
        {
            Project.SpeakerColors[c.Name] = c.Color!;
            n++;
        }
        RebuildScriptItems();
        IsDirty = true;
        StatusMessage = $"話者の色を {n} 人分取り込みました";
    }

    private void AddScenes(IEnumerable<Scene> scenes)
    {
        Scene? first = null;
        foreach (var s in scenes)
        {
            Project.Scenes.Add(s);
            first ??= s;
        }
        if (first is not null) SelectedScene = first;
        IsDirty = true;
    }

    public void RenameScene(Scene scene, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        scene.Name = name.Trim();
        IsDirty = true;
    }

    public void DeleteScene(Scene scene)
    {
        var index = Project.Scenes.IndexOf(scene);
        if (index < 0) return;
        Project.Scenes.RemoveAt(index);
        SelectedScene = Project.Scenes.Count == 0 ? null : Project.Scenes[Math.Min(index, Project.Scenes.Count - 1)];
    }

    // ===================== カット =====================

    /// <summary>台本で選んだ行からカットを作る。選択中のカットの後ろ（なければ末尾）に入れる。</summary>
    public Cut? CreateCut(IEnumerable<ScriptLineItem> selected)
    {
        if (SelectedScene is null) return null;
        var lines = selected.OrderBy(i => i.Index).Select(i => i.Line).ToList();
        if (lines.Count == 0) return null;
        var cut = CutBuilder.Create(lines, _settings.DefaultSilenceGapMs, _settings.DefaultManualDurationMs);
        InsertCut(cut);
        StatusMessage = $"カット {cut.Number} を作りました";
        return cut;
    }

    [RelayCommand]
    private void InsertEmptyCut()
    {
        if (SelectedScene is null) return;
        var cut = new Cut { Time = new CutTime { SilenceGapMs = _settings.DefaultSilenceGapMs, ManualDurationMs = _settings.DefaultManualDurationMs } };
        InsertCut(cut);
    }

    private void InsertCut(Cut cut)
    {
        var cuts = SelectedScene!.Cuts;
        var index = SelectedCut is not null && cuts.Contains(SelectedCut) ? cuts.IndexOf(SelectedCut) + 1 : cuts.Count;
        cuts.Insert(index, cut);
        SelectedCut = cut;
    }

    public void DeleteCut(Cut cut)
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var index = scene.Cuts.IndexOf(cut);
        scene.Cuts.RemoveAt(index);
        SelectedCut = scene.Cuts.Count == 0 ? null : scene.Cuts[Math.Min(index, scene.Cuts.Count - 1)];
    }

    public void MoveCut(Cut cut, int delta)
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var from = scene.Cuts.IndexOf(cut);
        MoveCutTo(cut, from + delta);
    }

    public void MoveCutTo(Cut cut, int to)
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var from = scene.Cuts.IndexOf(cut);
        to = Math.Clamp(to, 0, scene.Cuts.Count - 1);
        if (from < 0 || from == to) return;
        scene.Cuts.Move(from, to);
        SelectedCut = cut;
    }

    /// <summary>次のカットと結合する（ACTION・DIALOGUE・音声をつなげる。絵は前のカットのもの）。</summary>
    public void MergeWithNext(Cut cut)
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var index = scene.Cuts.IndexOf(cut);
        if (index < 0 || index + 1 >= scene.Cuts.Count) return;
        var next = scene.Cuts[index + 1];
        cut.ActionText = Join(cut.ActionText, next.ActionText);
        cut.DialogueText = Join(cut.DialogueText, next.DialogueText);
        cut.SourceLineIds.AddRange(next.SourceLineIds);
        foreach (var clip in next.Time.Clips) cut.Time.AddClip(clip);
        scene.Cuts.RemoveAt(index + 1);
        RefreshScriptUsage();
        SelectedCut = cut;
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "\n" + b;

    private Scene? SceneOf(Cut cut) => Project.Scenes.FirstOrDefault(s => s.Cuts.Contains(cut));

    // ===================== TIME =====================

    /// <summary>音声ファイルをカットに追加する。読めなかったファイル名を返す。</summary>
    public List<string> AddAudio(Cut cut, IEnumerable<string> paths)
    {
        var failed = new List<string>();
        foreach (var path in paths.OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!AudioProbe.IsAudioFile(path))
            {
                failed.Add(Path.GetFileName(path));
                continue;
            }
            try
            {
                cut.Time.AddClip(new AudioClip(path, AudioProbe.GetDurationMs(path)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failed.Add(Path.GetFileName(path));
            }
        }
        return failed;
    }

    public void RemoveClip(Cut cut, AudioClip clip) => cut.Time.RemoveClip(clip);

    // ===================== PICTURE =====================

    public string PictureFolder(Cut cut) => ProjectStore.PictureDir(WorkingFolder, cut);

    public string ToRelative(string fullPath) => Path.GetRelativePath(WorkingFolder, fullPath).Replace('\\', '/');

    public string ToAbsolute(string relativePath) => Path.GetFullPath(Path.Combine(WorkingFolder, relativePath));

    // ===================== 表示の更新 =====================

    partial void OnSelectedSceneChanged(Scene? value)
    {
        RebuildScriptItems();
        OnPropertyChanged(nameof(SceneTotalText));
    }

    public void RebuildScriptItems()
    {
        ScriptItems.Clear();
        if (SelectedScene is null) return;
        var dark = App.IsDark;
        var i = 0;
        foreach (var line in SelectedScene.Lines) ScriptItems.Add(new ScriptLineItem(line, i++, Project.SpeakerColors, dark));
        RefreshScriptUsage();
    }

    /// <summary>台本の各行を使っているカット番号を表示し直す。</summary>
    public void RefreshScriptUsage()
    {
        if (SelectedScene is null) return;
        var usage = new Dictionary<string, List<int>>();
        foreach (var cut in SelectedScene.Cuts)
        {
            foreach (var id in cut.SourceLineIds)
            {
                if (!usage.TryGetValue(id, out var list)) usage[id] = list = [];
                if (!list.Contains(cut.Number)) list.Add(cut.Number);
            }
        }
        foreach (var item in ScriptItems)
            item.UsedLabel = usage.TryGetValue(item.Line.Id, out var nums) ? string.Join(", ", nums.Select(n => $"C{n}")) : "";
    }

    private void RefreshTotals()
    {
        OnPropertyChanged(nameof(SceneTotalText));
        OnPropertyChanged(nameof(ProjectTotalText));
    }

    // ===================== 変更の監視（未保存マーク・番号・合計） =====================

    private void Attach(StoryboardProject project)
    {
        project.PropertyChanged += OnProjectChanged;
        project.Scenes.CollectionChanged += OnScenesChanged;
        foreach (var s in project.Scenes) AttachScene(s);
        project.Renumber();
        RefreshTotals();
    }

    private void Detach(StoryboardProject project)
    {
        project.PropertyChanged -= OnProjectChanged;
        project.Scenes.CollectionChanged -= OnScenesChanged;
        foreach (var s in project.Scenes) DetachScene(s);
    }

    private void AttachScene(Scene s)
    {
        s.Cuts.CollectionChanged += OnCutsChanged;
        s.PropertyChanged += OnAnyChanged;
        foreach (var c in s.Cuts) AttachCut(c);
    }

    private void DetachScene(Scene s)
    {
        s.Cuts.CollectionChanged -= OnCutsChanged;
        s.PropertyChanged -= OnAnyChanged;
        foreach (var c in s.Cuts) DetachCut(c);
    }

    private void AttachCut(Cut c)
    {
        c.PropertyChanged += OnCutChanged;
        c.Time.PropertyChanged += OnTimeChanged;
        c.Picture.PropertyChanged += OnAnyChanged;
    }

    private void DetachCut(Cut c)
    {
        c.PropertyChanged -= OnCutChanged;
        c.Time.PropertyChanged -= OnTimeChanged;
        c.Picture.PropertyChanged -= OnAnyChanged;
    }

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(WindowTitle));
        IsDirty = true;
    }

    private void OnScenesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (Scene s in e.OldItems ?? Array.Empty<Scene>()) DetachScene(s);
        foreach (Scene s in e.NewItems ?? Array.Empty<Scene>()) AttachScene(s);
        Project.Renumber();
        RefreshTotals();
        IsDirty = true;
    }

    private void OnCutsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (Cut c in e.OldItems ?? Array.Empty<Cut>()) DetachCut(c);
        foreach (Cut c in e.NewItems ?? Array.Empty<Cut>()) AttachCut(c);
        Project.Renumber();
        RefreshScriptUsage();
        RefreshTotals();
        IsDirty = true;
    }

    private void OnCutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Cut.Number)) return;
        IsDirty = true;
    }

    private void OnTimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshTotals();
        IsDirty = true;
    }

    private void OnAnyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureInfo.Revision)) return;
        IsDirty = true;
    }
}
