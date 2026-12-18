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
    private readonly DispatcherTimer _autosave;
    private readonly DispatcherTimer _checkpoint;
    private readonly SnapshotHistory _history = new();
    private bool _restoring;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private StoryboardProject _project = new();

    /// <summary>保存先のファイル（.vsboard）。まだ保存していなければ null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle), nameof(LocationText))]
    private string? _projectFile;

    /// <summary>
    /// 編集中の絵を置く作業フォルダ（%LOCALAPPDATA%\VoiScripterBoard\work\…）。
    /// 開くときにファイルをここへ展開し、保存のときにここからファイルを作る。
    /// </summary>
    [ObservableProperty]
    private string _workingFolder;

    /// <summary>以前のフォルダ形式から開いたとき、その元のフォルダ（保存すると .vsboard にする）。</summary>
    private string? _legacyFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScene))]
    private Scene? _selectedScene;

    /// <summary>左の台本ビューに出している台本。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScript))]
    private ScriptBook? _selectedScript;

    [ObservableProperty]
    private Cut? _selectedCut;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

    [ObservableProperty]
    private string _statusMessage = "";

    public ObservableCollection<ScriptLineItem> ScriptItems { get; } = [];

    public bool HasScene => SelectedScene is not null;

    public bool HasScript => SelectedScript is not null;

    public string WindowTitle =>
        $"{Project.Name}{(IsDirty ? " *" : "")}{(ProjectFile is null ? "" : $"（{Path.GetFileName(ProjectFile)}）")} - VoiScripterBoard";

    /// <summary>ヘッダーに出す保存場所。</summary>
    public string LocationText => ProjectFile ?? (_legacyFolder is null ? "未保存" : $"未保存（フォルダ形式から開きました: {_legacyFolder}）");

    /// <summary>描画画面などに読み込んだ画像の一時置き場（絵コンテを閉じると消える）。</summary>
    public RecentImageStore RecentImages { get; private set; }

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    public static string WorkRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiScripterBoard", "work");

    private static string NewWorkFolder() => Path.Combine(WorkRoot, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");

    public string SceneTotalText => SelectedScene is null ? "" :
        $"このシーン {SelectedScene.Cuts.Count} カット・{CutTiming.Format(SelectedScene.Cuts.Sum(c => c.TotalMs))}";

    public string ProjectTotalText => $"全体 {Project.AllCuts().Count()} カット・{CutTiming.Format(Project.TotalMs())}";

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        _workingFolder = NewWorkFolder();
        RecentImages = new RecentImageStore(_workingFolder);
        Attach(Project);
        _history.Reset(ProjectStore.ToJson(Project));

        _autosave = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _autosave.Tick += (_, _) =>
        {
            if (IsDirty && ProjectFile is not null) TrySave(ProjectFile, "自動保存しました");
        };
        _autosave.Start();

        // 文字の入力などは、手が止まってから1回分の変更として記録する
        _checkpoint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _checkpoint.Tick += (_, _) => Checkpoint();
    }

    // ===================== プロジェクト =====================

    public void NewProject()
    {
        SwitchTo(new StoryboardProject(), NewWorkFolder(), file: null, legacyFolder: null);
        StatusMessage = "新しい絵コンテを作りました。台本を読み込んでください。";
    }

    /// <summary>
    /// スタート画面の「新規作成」: 空のト書き1行の台本と、その行から作った空のカット1つを用意して、すぐ絵を描けるようにする。
    /// 空の絵コンテのときだけ。用意した状態を最初の状態にする（元に戻すで消えず、何もしなければ保存を聞かない）。
    /// </summary>
    public void StartBlankStoryboard()
    {
        if (Project.Scripts.Count > 0 || Project.Scenes.Count > 0) return;
        FlushCheckpoint();
        var line = new ScriptLine();
        line.SetSpeaker(null);
        var script = new ScriptBook { Name = NextScriptName() };
        script.Lines.Add(line);
        var scene = new Scene { Name = NextSceneName() };
        var cut = CutBuilder.Create([line]);
        scene.Cuts.Add(cut);
        Project.Scripts.Add(script);
        Project.Scenes.Add(scene);
        SelectedScript = script;
        SelectedScene = scene;
        SelectedCut = cut;

        _checkpoint.Stop();
        IsDirty = false;
        _history.Reset(ProjectStore.ToJson(Project));
        NotifyHistory();
        StatusMessage = "カット 1 を作りました。PICTURE 列のセルをクリックすると絵を描けます";
    }

    /// <summary>
    /// 絵コンテを開く。.vsboard ファイルのほか、以前のフォルダ形式（フォルダ、またはその中の project.vsb.json）も開ける。
    /// フォルダ形式は作業フォルダに取り込み、次に保存するときに .vsboard にする（元のフォルダは変えない）。
    /// </summary>
    public void OpenProject(string path)
    {
        var work = NewWorkFolder();
        try
        {
            if (ProjectArchive.IsArchivePath(path) && File.Exists(path))
            {
                var project = ProjectArchive.Open(path, work);
                SwitchTo(project, work, file: Path.GetFullPath(path), legacyFolder: null);
                StatusMessage = $"開きました: {path}";
                return;
            }

            var folder = Directory.Exists(path) ? path
                : string.Equals(Path.GetFileName(path), ProjectStore.ProjectFileName, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path)!
                : throw new InvalidDataException("絵コンテのファイル（.vsboard）ではありません。");
            if (!File.Exists(ProjectStore.ProjectFilePath(folder)))
                throw new FileNotFoundException("このフォルダには絵コンテのプロジェクト（project.vsb.json）がありません。", folder);
            var legacy = ProjectArchive.ImportFolder(folder, work);
            SwitchTo(legacy, work, file: null, legacyFolder: Path.GetFullPath(folder));
            StatusMessage = "フォルダ形式の絵コンテを開きました。保存すると 1 つのファイル（.vsboard）になります（元のフォルダはそのまま残ります）";
        }
        catch
        {
            DeleteWorkFolder(work);
            throw;
        }
    }

    /// <summary>以前のフォルダ形式から開いたとき、保存先の候補（そのフォルダと同じ場所・同じ名前の .vsboard）。</summary>
    public string? SuggestedSavePath =>
        ProjectFile ?? (_legacyFolder is null ? null
            : Path.Combine(Path.GetDirectoryName(_legacyFolder.TrimEnd('\\', '/')) ?? _legacyFolder, Path.GetFileName(_legacyFolder.TrimEnd('\\', '/')) + ProjectArchive.Extension));

    private void SwitchTo(StoryboardProject project, string workFolder, string? file, string? legacyFolder)
    {
        _checkpoint.Stop();
        var oldWork = WorkingFolder;
        Detach(Project);
        Project = project;
        WorkingFolder = workFolder;
        // 一時的に覚えている画像は絵コンテごと（古い作業フォルダと一緒に消える）
        RecentImages = new RecentImageStore(workFolder);
        _legacyFolder = legacyFolder;
        ProjectFile = file;
        Attach(Project);
        SelectedScene = Project.Scenes.FirstOrDefault();
        SelectedScript = Project.Scripts.FirstOrDefault();
        IsDirty = false;
        _history.Reset(ProjectStore.ToJson(Project));
        NotifyHistory();
        OnPropertyChanged(nameof(LocationText));
        if (file is not null) _settings.AddRecent(file);
        if (!string.Equals(oldWork, workFolder, StringComparison.OrdinalIgnoreCase)) DeleteWorkFolder(oldWork);
    }

    /// <summary>.vsboard ファイルに保存する。見つからなかった絵の数を返す。</summary>
    public int Save(string filePath)
    {
        FlushCheckpoint();
        filePath = Path.GetFullPath(filePath);
        if (string.IsNullOrWhiteSpace(Project.Name) || Project.Name == StoryboardProject.DefaultName)
            Project.Name = Path.GetFileNameWithoutExtension(filePath);
        var missing = ProjectArchive.Save(Project, WorkingFolder, filePath);
        ProjectFile = filePath;
        _legacyFolder = null;
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(WindowTitle));
        IsDirty = false;
        _settings.AddRecent(filePath);
        StatusMessage = missing.Count == 0 ? $"保存しました: {filePath}" : $"保存しました（見つからない絵が {missing.Count} 枚ありました）: {filePath}";
        return missing.Count;
    }

    private void TrySave(string filePath, string message)
    {
        try
        {
            Save(filePath);
            StatusMessage = $"{message}（{DateTime.Now:HH:mm}）";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"保存できませんでした: {ex.Message}";
        }
    }

    /// <summary>アプリを閉じるとき、作業フォルダを片付ける。</summary>
    public void Close() => DeleteWorkFolder(WorkingFolder);

    private static void DeleteWorkFolder(string folder)
    {
        // 念のため、作業フォルダの置き場所の中だけを消す
        if (ProjectArchive.ResolveInside(WorkRoot, Path.GetFileName(folder)) is not { } inside
            || !string.Equals(inside, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 使用中などで消せなければ、次回起動時の片付けに任せる
        }
    }

    /// <summary>
    /// 前回までに残った古い作業フォルダを消す（異常終了したときなど）。
    /// 同時に起動している別のウィンドウの作業フォルダを消さないよう、しばらく触られていないものだけを消す。
    /// </summary>
    public static void CleanupStaleWorkFolders(TimeSpan age)
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiScripterBoard");
        foreach (var root in new[] { WorkRoot, Path.Combine(appData, "unsaved") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                try
                {
                    var latest = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                        .Select(File.GetLastWriteTime).DefaultIfEmpty(Directory.GetLastWriteTime(dir)).Max();
                    if (DateTime.Now - latest > age) Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    // ===================== 元に戻す・やり直し =====================

    /// <summary>変更があった。少し待ってから1回分として記録する。</summary>
    private void MarkChanged()
    {
        IsDirty = true;
        if (_restoring) return;
        _checkpoint.Stop();
        _checkpoint.Start();
    }

    private void Checkpoint()
    {
        _checkpoint.Stop();
        if (_restoring) return;
        if (_history.Record(ProjectStore.ToJson(Project))) NotifyHistory();
    }

    /// <summary>
    /// カットの追加・削除などのまとまった操作を、1回分の変更として記録しながら行う。
    /// 直前に打っていた文字などは、その前に別の1回分として記録しておく。
    /// </summary>
    private T Step<T>(Func<T> action)
    {
        FlushCheckpoint();
        try { return action(); }
        finally { Checkpoint(); }
    }

    private void Step(Action action) => Step(() => { action(); return 0; });

    /// <summary>ウィンドウ側で行った変更（絵・カメラなど）を、すぐ1回分として記録する。</summary>
    public void CommitChange()
    {
        IsDirty = true;
        Checkpoint();
    }

    /// <summary>記録を待っている変更があれば、すぐ記録する。</summary>
    private void FlushCheckpoint()
    {
        if (_checkpoint.IsEnabled) Checkpoint();
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void Undo()
    {
        FlushCheckpoint();
        if (_history.Undo() is { } state) Restore(state, "元に戻しました");
    }

    public void Redo()
    {
        FlushCheckpoint();
        if (_history.Redo() is { } state) Restore(state, "やり直しました");
    }

    private void Restore(string json, string message)
    {
        var sceneIndex = SelectedScene is null ? -1 : Project.Scenes.IndexOf(SelectedScene);
        var scriptId = SelectedScript?.Id;
        var scriptIndex = SelectedScript is null ? -1 : Project.Scripts.IndexOf(SelectedScript);
        var cutId = SelectedCut?.Id;
        var cutIndex = SelectedCut is null || SelectedScene is null ? -1 : SelectedScene.Cuts.IndexOf(SelectedCut);
        _restoring = true;
        try
        {
            Detach(Project);
            Project = ProjectStore.FromJson(json);
            Attach(Project);
            SelectedScene = sceneIndex >= 0 && Project.Scenes.Count > 0 ? Project.Scenes[Math.Min(sceneIndex, Project.Scenes.Count - 1)]
                : Project.Scenes.FirstOrDefault();
            SelectedScript = Project.Scripts.FirstOrDefault(s => s.Id == scriptId)
                ?? (scriptIndex >= 0 && Project.Scripts.Count > 0 ? Project.Scripts[Math.Min(scriptIndex, Project.Scripts.Count - 1)]
                    : Project.Scripts.FirstOrDefault());
            if (SelectedScene is { } scene)
                SelectedCut = scene.Cuts.FirstOrDefault(c => c.Id == cutId)
                    ?? (cutIndex >= 0 && scene.Cuts.Count > 0 ? scene.Cuts[Math.Min(cutIndex, scene.Cuts.Count - 1)] : null);
            _history.ReplaceCurrent(ProjectStore.ToJson(Project));
            IsDirty = true;
        }
        finally
        {
            _restoring = false;
            _checkpoint.Stop();
        }
        NotifyHistory();
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = message;
    }

    // ===================== 台本の読み込み =====================

    private ScriptImportOptions CreateImportOptions() => new() { DirectionSpeakerNames = _settings.DirectionSpeakerNames };

    /// <summary>
    /// 台本ファイル（1ファイル = 1台本）を読み込んで台本を追加する。
    /// まだシーンが1つもなければ、台本と同じ名前のシーンも作る（以前と同じく、読み込めばすぐカットを作れる）。
    /// </summary>
    public void ImportScripts(IReadOnlyList<string> paths) => Step(() =>
    {
        var scripts = ScriptImporter.ImportFiles(paths, CreateImportOptions());
        var firstImport = Project.Scripts.Count == 0 && Project.Scenes.Count == 0;
        AddScripts(scripts);
        if (firstImport && paths.Count == 1)
            Project.Name = ScriptImporter.SceneNameFromFileName(Path.GetFileNameWithoutExtension(paths[0]));
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"台本を読み込みました（{scripts.Count} 本・{scripts.Sum(s => s.Lines.Count)} 行）";
    });

    /// <summary>VoiScripter のプロジェクト JSON を読み込む（VoiScripter のシーンごとの台本と話者の色を取り込む）。</summary>
    public void ImportVoiScripterProject(string path) => Step(() =>
    {
        // ブロックはキャラクター ID しか持たないので、取り込んであるキャラクター設定から話者名を引く
        var known = VoiScripterData.KnownCharacters(Project);
        var (name, scripts, characters) = VoiScripterData.ParseProjectJson(ScriptImporter.ReadText(File.ReadAllBytes(path)), known);
        VoiScripterData.ApplyCharacters(Project, characters);
        var firstImport = Project.Scripts.Count == 0 && Project.Scenes.Count == 0;
        AddScripts(scripts);
        if (firstImport && name.Length > 0) Project.Name = name;
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"VoiScripter のプロジェクトを読み込みました（台本 {scripts.Count} 本）";
    });

    /// <summary>
    /// VoiScripter のキャラクター設定 CSV から、キャラクター ID と話者名の対応と、話者の色を取り込む。
    /// 話者がキャラクター ID のままの行（先にプロジェクト JSON を読んだとき）は話者名に直す。
    /// </summary>
    public void ImportCharacters(string path) => Step(() =>
    {
        var chars = VoiScripterData.ParseCharactersCsv(ScriptImporter.ReadText(File.ReadAllBytes(path)));
        var result = VoiScripterData.ApplyCharacters(Project, chars);
        RebuildScriptItems();
        MarkChanged();
        StatusMessage = result.RenamedLines > 0
            ? $"キャラクターを {chars.Count} 人分取り込み、{result.RenamedLines} 行の話者を名前に直しました"
            : $"キャラクターを {chars.Count} 人分取り込みました";
    });

    private void AddScripts(IReadOnlyList<ScriptBook> scripts)
    {
        if (scripts.Count == 0) return;
        var createScenes = Project.Scenes.Count == 0;
        foreach (var s in scripts)
        {
            Project.Scripts.Add(s);
            if (createScenes) Project.Scenes.Add(new Scene { Name = s.Name });
        }
        SelectedScript = scripts[0];
        if (createScenes) SelectedScene = Project.Scenes.FirstOrDefault();
        MarkChanged();
    }

    public void RenameScript(ScriptBook script, string name) => Step(() =>
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        script.Name = name.Trim();
    });

    /// <summary>台本を外す。その台本から作ったカットはそのまま残る。</summary>
    public void RemoveScript(ScriptBook script) => Step(() =>
    {
        var index = Project.Scripts.IndexOf(script);
        if (index < 0) return;
        Project.Scripts.RemoveAt(index);
        SelectedScript = Project.Scripts.Count == 0 ? null : Project.Scripts[Math.Min(index, Project.Scripts.Count - 1)];
    });

    /// <summary>空のシーンを末尾に足して選ぶ。</summary>
    public Scene AddScene(string name) => Step(() =>
    {
        var scene = new Scene { Name = string.IsNullOrWhiteSpace(name) ? NextSceneName() : name.Trim() };
        Project.Scenes.Add(scene);
        SelectedScene = scene;
        StatusMessage = $"シーン「{scene.Name}」を作りました";
        return scene;
    });

    /// <summary>新しいシーンの名前の候補（シーン1, シーン2, …のうち使われていないもの）。</summary>
    public string NextSceneName()
    {
        for (var n = Project.Scenes.Count + 1; ; n++)
        {
            var name = $"シーン{n}";
            if (Project.Scenes.All(s => s.Name != name)) return name;
        }
    }

    public void RenameScene(Scene scene, string name) => Step(() =>
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        scene.Name = name.Trim();
        MarkChanged();
    });

    public void DeleteScene(Scene scene) => Step(() =>
    {
        var index = Project.Scenes.IndexOf(scene);
        if (index < 0) return;
        Project.Scenes.RemoveAt(index);
        SelectedScene = Project.Scenes.Count == 0 ? null : Project.Scenes[Math.Min(index, Project.Scenes.Count - 1)];
    });

    // ===================== カット =====================

    /// <summary>台本で選んだ行からカットを作る。選択中のカットの後ろ（なければ末尾）に入れる。</summary>
    public Cut? CreateCut(IEnumerable<ScriptLineItem> selected)
    {
        var lines = selected.OrderBy(i => i.Index).Select(i => i.Line).ToList();
        if (lines.Count == 0) return null;
        // シーンがまだなければ作る
        if (SelectedScene is null) AddScene(SelectedScript?.Name ?? NextSceneName());
        var cut = CutBuilder.Create(lines);
        InsertCut(cut);
        StatusMessage = $"カット {cut.Number} を作りました";
        return cut;
    }

    /// <summary>選んだ台本の行を、今選んでいるカットに足す（セリフは DIALOGUE、ト書きは ACTION）。</summary>
    public bool AppendToSelectedCut(IEnumerable<ScriptLineItem> selected)
    {
        var lines = selected.OrderBy(i => i.Index).Select(i => i.Line).ToList();
        if (lines.Count == 0) return false;
        if (SelectedCut is not { } cut)
        {
            StatusMessage = "セリフを足すカットを、右の絵コンテ表で選んでください";
            return false;
        }
        var added = Step(() => CutBuilder.Append(cut, lines));
        RefreshScriptUsage();
        StatusMessage = added == 0
            ? $"選んだ行はもうカット {cut.Number} に入っています"
            : $"カット {cut.Number} に {added} 行を足しました";
        return added > 0;
    }

    /// <summary>設定（待ち時間・余韻）を変えたあと: 全カットの長さと合計を出し直す。</summary>
    public void ApplyTimingSettings()
    {
        CutTiming.Defaults = _settings.CreateTiming();
        foreach (var cut in Project.AllCuts()) cut.RefreshTiming();
        OnPropertyChanged(nameof(SceneTotalText));
        OnPropertyChanged(nameof(ProjectTotalText));
    }

    /// <summary>カットごとに変えた余韻を、すべて設定の値に戻す。戻したカットの数を返す。</summary>
    public int ResetGapOverrides()
    {
        var cuts = Project.AllCuts().Where(c => c.Time.SilenceGapMs is not null).ToList();
        if (cuts.Count == 0) return 0;
        Step(() =>
        {
            foreach (var cut in cuts) cut.Time.SilenceGapMs = null;
        });
        StatusMessage = $"{cuts.Count} カットの余韻を設定の値にしました";
        return cuts.Count;
    }

    [RelayCommand]
    private void InsertEmptyCut()
    {
        if (SelectedScene is null) return;
        var cut = new Cut();
        InsertCut(cut);
    }

    private void InsertCut(Cut cut) => Step(() =>
    {
        var cuts = SelectedScene!.Cuts;
        var index = SelectedCut is not null && cuts.Contains(SelectedCut) ? cuts.IndexOf(SelectedCut) + 1 : cuts.Count;
        cuts.Insert(index, cut);
        SelectedCut = cut;
    });

    public void DeleteCut(Cut cut) => Step(() =>
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var index = scene.Cuts.IndexOf(cut);
        scene.Cuts.RemoveAt(index);
        SelectedCut = scene.Cuts.Count == 0 ? null : scene.Cuts[Math.Min(index, scene.Cuts.Count - 1)];
    });

    public void MoveCut(Cut cut, int delta)
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var from = scene.Cuts.IndexOf(cut);
        MoveCutTo(cut, from + delta);
    }

    public void MoveCutTo(Cut cut, int to) => Step(() =>
    {
        var scene = SceneOf(cut);
        if (scene is null) return;
        var from = scene.Cuts.IndexOf(cut);
        to = Math.Clamp(to, 0, scene.Cuts.Count - 1);
        if (from < 0 || from == to) return;
        scene.Cuts.Move(from, to);
        SelectedCut = cut;
    });

    /// <summary>次のカットと結合する（ACTION・DIALOGUE・音声をつなげる。絵は前のカットのもの）。</summary>
    public void MergeWithNext(Cut cut) => Step(() =>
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
    });

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "\n" + b;

    private Scene? SceneOf(Cut cut) => Project.Scenes.FirstOrDefault(s => s.Cuts.Contains(cut));

    // ===================== TIME =====================

    /// <summary>音声ファイルをカットに追加する。読めなかったファイル名を返す。</summary>
    public List<string> AddAudio(Cut cut, IEnumerable<string> paths) => Step(() =>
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
    });

    public void RemoveClip(Cut cut, AudioClip clip) => Step(() => cut.Time.RemoveClip(clip));

    // ===================== PICTURE =====================

    /// <summary>絵を描き直した・取り込んだ（PaintWindow などから呼ぶ）。</summary>
    public void PictureChanged() => CommitChange();

    /// <summary>作業フォルダからの相対パス（絵）を絶対パスにする。</summary>
    public string ToAbsolute(string relativePath) => Path.GetFullPath(Path.Combine(WorkingFolder, relativePath));

    // ===================== 表示の更新 =====================

    partial void OnSelectedSceneChanged(Scene? value) => OnPropertyChanged(nameof(SceneTotalText));

    partial void OnSelectedScriptChanged(ScriptBook? value) => RebuildScriptItems();

    public void RebuildScriptItems()
    {
        ScriptItems.Clear();
        if (SelectedScript is null) return;
        var dark = App.IsDark;
        var i = 0;
        foreach (var line in SelectedScript.Lines) ScriptItems.Add(new ScriptLineItem(line, i++, Project.SpeakerColors, dark));
        RefreshScriptUsage();
    }

    /// <summary>台本の各行を使っているカット番号（どのシーンのカットでも）を表示し直す。</summary>
    public void RefreshScriptUsage()
    {
        RefreshScriptSync();
        if (ScriptItems.Count == 0) return;
        var usage = new Dictionary<string, List<int>>();
        foreach (var cut in Project.AllCuts())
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
        project.Scripts.CollectionChanged += OnScriptsChanged;
        foreach (var s in project.Scenes) AttachScene(s);
        foreach (var s in project.Scripts) s.PropertyChanged += OnAnyChanged;
        project.Renumber();
        RefreshTotals();
    }

    private void Detach(StoryboardProject project)
    {
        project.PropertyChanged -= OnProjectChanged;
        project.Scenes.CollectionChanged -= OnScenesChanged;
        project.Scripts.CollectionChanged -= OnScriptsChanged;
        foreach (var s in project.Scenes) DetachScene(s);
        foreach (var s in project.Scripts) s.PropertyChanged -= OnAnyChanged;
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
        MarkChanged();
    }

    private void OnScenesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (Scene s in e.OldItems ?? Array.Empty<Scene>()) DetachScene(s);
        foreach (Scene s in e.NewItems ?? Array.Empty<Scene>()) AttachScene(s);
        Project.Renumber();
        RefreshScriptUsage();
        RefreshTotals();
        MarkChanged();
    }

    private void OnScriptsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (ScriptBook s in e.OldItems ?? Array.Empty<ScriptBook>()) s.PropertyChanged -= OnAnyChanged;
        foreach (ScriptBook s in e.NewItems ?? Array.Empty<ScriptBook>()) s.PropertyChanged += OnAnyChanged;
        MarkChanged();
    }

    private void OnCutsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (Cut c in e.OldItems ?? Array.Empty<Cut>()) DetachCut(c);
        foreach (Cut c in e.NewItems ?? Array.Empty<Cut>()) AttachCut(c);
        Project.Renumber();
        RefreshScriptUsage();
        RefreshTotals();
        MarkChanged();
    }

    private void OnCutChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Cut.Number) or nameof(Cut.DiffersFromScript) or nameof(Cut.TimingHint):
                return;
            case nameof(Cut.TotalMs):
                RefreshTotals();
                return;
            case nameof(Cut.DialogueText) when sender is Cut cut:
                cut.DiffersFromScript = ScriptSync.DiffersFromScript(cut, LinesById());
                break;
        }
        MarkChanged();
    }

    private void OnTimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshTotals();
        MarkChanged();
    }

    private void OnAnyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureInfo.Revision)) return;
        MarkChanged();
    }
}
