using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Storage;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Views;

public partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }

    private const string CutDragFormat = "VoiScripterBoard.Cut";
    private Point? _dragStart;
    private Cut? _dragCut;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel(App.Settings);
        DataContext = ViewModel;
        RestoreLayout();
    }

    // ===================== レイアウトの保存・復元 =====================

    private static string ColumnKey(DataGridColumn c) => (c.Header as string ?? "").ToLowerInvariant();

    private void RestoreLayout()
    {
        var s = App.Settings;
        if (s.WindowWidth is > 400 && s.WindowHeight is > 300)
        {
            Width = s.WindowWidth.Value;
            Height = s.WindowHeight.Value;
        }
        if (s.WindowLeft is { } l && s.WindowTop is { } t && l > SystemParameters.VirtualScreenLeft - 50 && t > SystemParameters.VirtualScreenTop - 50)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
        ScriptColumn.Width = new GridLength(Math.Max(240, s.ScriptPanelWidth));

        // ヘッダーで変えた列幅を復元する。
        // ACTION / DIALOGUE のような可変幅（*）の列は、表の幅に合わせて伸び縮みするよう比率として戻す。
        foreach (var col in CutGrid.Columns)
        {
            if (!s.ColumnWidths.TryGetValue(ColumnKey(col), out var w) || w < col.MinWidth) continue;
            col.Width = col.Width.IsStar ? new DataGridLength(w, DataGridLengthUnitType.Star) : new DataGridLength(w);
        }
    }

    private void SaveLayout()
    {
        var s = App.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = bounds.Left;
        s.WindowTop = bounds.Top;
        s.WindowWidth = bounds.Width;
        s.WindowHeight = bounds.Height;
        s.ScriptPanelWidth = ScriptColumn.ActualWidth;
        foreach (var col in CutGrid.Columns) s.ColumnWidths[ColumnKey(col)] = col.ActualWidth;
        s.StarColumnsAsRatio = true;
        s.Save();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        SaveLayout();
        ViewModel.Close();
    }

    /// <summary>未保存の変更があれば保存するか聞く。続けてよければ true。</summary>
    private bool ConfirmDiscard()
    {
        if (!ViewModel.IsDirty) return true;
        var r = MessageBox.Show(this, "変更が保存されていません。保存しますか？", "VoiScripterBoard",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r switch
        {
            MessageBoxResult.Yes => SaveProject(saveAs: false),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenPreview(ViewModel.SelectedCut);
            e.Handled = true;
            return;
        }
        // 文字の入力欄では、その欄の「元に戻す」を使う
        var inText = e.OriginalSource is TextBox;
        if (!inText && e.Key == Key.Z && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ViewModel.Redo();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.S && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            SaveProject(saveAs: true);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.Z when !inText: ViewModel.Undo(); e.Handled = true; break;
            case Key.Y when !inText: ViewModel.Redo(); e.Handled = true; break;
            case Key.S: SaveProject(saveAs: false); e.Handled = true; break;
            case Key.O: Open_Click(sender, e); e.Handled = true; break;
            case Key.N: New_Click(sender, e); e.Handled = true; break;
            case Key.E when !inText: Export_Click(sender, e); e.Handled = true; break;
        }
    }

    // ===================== ファイル =====================

    private void Undo_Click(object sender, RoutedEventArgs e) => ViewModel.Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => ViewModel.Redo();

    private void RevealProject_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ProjectFile is not { } file || !File.Exists(file))
        {
            ViewModel.StatusMessage = "まだファイルに保存していません";
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        ViewModel.NewProject();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog
        {
            Title = "絵コンテを開く",
            Filter = $"絵コンテ（*{ProjectArchive.Extension}）|*{ProjectArchive.Extension}|以前のフォルダ形式（{ProjectStore.ProjectFileName}）|{ProjectStore.ProjectFileName}|すべてのファイル|*.*",
        };
        if (ViewModel.ProjectFile is { } current) dlg.InitialDirectory = Path.GetDirectoryName(current);
        if (dlg.ShowDialog(this) != true) return;
        OpenProject(dlg.FileName);
    }

    /// <summary>絵コンテ（.vsboard、または以前のフォルダ形式）を開く。</summary>
    public void OpenProject(string path)
    {
        try
        {
            ViewModel.OpenProject(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "開けませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveProject(saveAs: false);

    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveProject(saveAs: true);

    private bool SaveProject(bool saveAs)
    {
        var file = ViewModel.ProjectFile;
        if (saveAs || file is null)
        {
            var suggested = ViewModel.SuggestedSavePath;
            var dlg = new SaveFileDialog
            {
                Title = "絵コンテを保存（絵もまとめて 1 つのファイルに保存します）",
                Filter = $"絵コンテ（*{ProjectArchive.Extension}）|*{ProjectArchive.Extension}",
                DefaultExt = ProjectArchive.Extension,
                AddExtension = true,
                FileName = suggested is null ? SafeFileName(ViewModel.Project.Name) : Path.GetFileName(suggested),
            };
            if (suggested is not null && Directory.Exists(Path.GetDirectoryName(suggested))) dlg.InitialDirectory = Path.GetDirectoryName(suggested);
            if (dlg.ShowDialog(this) != true) return false;
            file = dlg.FileName;
        }
        try
        {
            ViewModel.Save(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "保存できませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "絵コンテ" : s;
    }

    private void ImportScript_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "台本を読み込む（話者,セリフ）",
            Filter = "台本（*.csv;*.txt）|*.csv;*.txt|すべてのファイル|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        Try(() => ViewModel.ImportScripts(dlg.FileNames), "台本を読み込めませんでした");
    }

    private void FileMenu_Click(object sender, RoutedEventArgs e)
    {
        RecentMenu.Items.Clear();
        foreach (var path in App.Settings.RecentProjects)
        {
            var item = new MenuItem { Header = path };
            item.Click += (_, _) =>
            {
                if (ConfirmDiscard()) OpenProject(path);
            };
            RecentMenu.Items.Add(item);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
        FileMenuButton.ContextMenu.PlacementTarget = FileMenuButton;
        FileMenuButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        FileMenuButton.ContextMenu.IsOpen = true;
    }

    private void ImportVoiScripterJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "VoiScripter のプロジェクト JSON", Filter = "JSON（*.json）|*.json|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        Try(() => ViewModel.ImportVoiScripterProject(dlg.FileName), "読み込めませんでした");
    }

    private void ImportPackage_Click(object sender, RoutedEventArgs e)
    {
        var ext = Core.Exchange.StoryboardPackage.Extension;
        var dlg = new OpenFileDialog { Title = "絵コンテのパッケージを読み込む", Filter = $"絵コンテのパッケージ（*{ext}）|*{ext}|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        ImportPackage(dlg.FileName);
    }

    public void ImportPackage(string path)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            ViewModel.ImportPackage(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "読み込めませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void ImportCharacters_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "VoiScripter のキャラクター設定 CSV", Filter = "CSV（*.csv）|*.csv|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        Try(() => ViewModel.ImportCharacters(dlg.FileName), "読み込めませんでした");
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var overrides = ViewModel.Project.AllCuts().Count(c => c.Time.SilenceGapMs is not null);
        var wasDark = App.IsDark;
        var ok = SettingsDialog.Show(this, App.Settings, ViewModel.Project.SpeakerColors, overrides, ViewModel.ResetGapOverrides);
        if (App.IsDark != wasDark) ViewModel.RebuildScriptItems();
        if (!ok) return;
        ViewModel.ApplyTimingSettings();
        App.Settings.Save();
        ViewModel.StatusMessage = "設定を変えました";
    }

    // ===================== カメラ・場面転換・プレビュー =====================

    private StoryboardExporter CreateExporter() =>
        new(ViewModel.Project, ViewModel.ToAbsolute) { Font = (FontFamily)FindResource("UiFont") };

    private void EditDirection_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Cut cut) OpenDirection(cut);
    }

    private void EditDirectionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } cut) OpenDirection(cut);
    }

    private void OpenDirection(Cut cut)
    {
        var all = ViewModel.Project.AllCuts().ToList();
        var index = all.IndexOf(cut);
        var previous = index > 0 ? all[index - 1] : null;
        var window = new CutDirectionWindow(cut, previous, ViewModel.Project.Video, CreateExporter().LoadCanvasImage(cut)) { Owner = this };
        if (window.ShowDialog() != true) return;
        cut.Camera = window.ResultCamera;
        cut.Transition = window.ResultTransition;
        ViewModel.CommitChange();
    }

    private void Preview_Click(object sender, RoutedEventArgs e) => OpenPreview(ViewModel.SelectedCut);

    private void PreviewFromCut_Click(object sender, RoutedEventArgs e) => OpenPreview(ViewModel.SelectedCut);

    private void OpenPreview(Cut? startCut)
    {
        if (!ViewModel.Project.AllCuts().Any())
        {
            MessageBox.Show(this, "まだカットがありません。", "プレビュー");
            return;
        }
        var exporter = CreateExporter();
        var window = new PreviewWindow(ViewModel.Project, ViewModel.SelectedScene, startCut, exporter.LoadCanvasImage) { Owner = this };
        window.Show();
    }

    // ===================== 書き出し =====================

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var project = ViewModel.Project;
        if (!project.AllCuts().Any() && !project.Scripts.Any(s => s.Lines.Count > 0))
        {
            MessageBox.Show(this, "まだカットがありません。台本の行を選んでカットを作ってから書き出してください。", "書き出し");
            return;
        }
        var request = ExportDialog.Show(this, project, ViewModel.SelectedScene, App.Settings, ViewModel.SelectedScript, ViewModel.SelectedCut);
        if (request is null) return;
        App.Settings.Save();

        var exporter = CreateExporter();
        // 書き出すファイルの名前は、保存した絵コンテのファイル名（まだなら絵コンテの名前）から作る
        var sourceName = ViewModel.ProjectFile is { } projectPath ? SafeFileName(Path.GetFileNameWithoutExtension(projectPath)) : SafeFileName(project.Name);
        var baseName = sourceName;
        if (request.Scenes.Count == 1 && project.Scenes.Count > 1) baseName += "_" + SafeFileName(request.Scenes[0].Name);
        if (request.SingleCut is { } single) baseName += $"_C{single.Number:000}";
        var initialDir = App.Settings.LastExportFolder is { } last && Directory.Exists(last) ? last
            : ViewModel.ProjectFile is { } projectFile ? Path.GetDirectoryName(projectFile) : null;

        string? target = null;
        string summary;
        try
        {
            switch (request.Format)
            {
                case ExportFormat.Package:
                {
                    var dlg = new SaveFileDialog
                    {
                        Title = "VoiScripter 用の絵コンテを書き出す",
                        Filter = $"絵コンテのパッケージ（*{Core.Exchange.StoryboardPackage.Extension}）|*{Core.Exchange.StoryboardPackage.Extension}",
                        FileName = baseName + Core.Exchange.StoryboardPackage.Extension,
                        InitialDirectory = initialDir ?? "",
                    };
                    if (dlg.ShowDialog(this) != true) return;
                    var cuts = RunBusy(() => exporter.ExportPackage(request.Scenes, dlg.FileName, SettingsDialog.AppVersion));
                    target = dlg.FileName;
                    summary = $"VoiScripter 用の絵コンテ（{cuts} カット）を書き出しました。\n{dlg.FileName}";
                    break;
                }
                case ExportFormat.Script:
                {
                    var lines = request.ScriptSource == ScriptExportSource.CurrentScript && ViewModel.SelectedScript is { } script
                        ? script.Lines.ToList()
                        : Core.Script.ScriptSync.FromCuts(request.Scenes.SelectMany(s => s.Cuts), request.ScriptIncludeAction).Lines;
                    var name = request.ScriptSource == ScriptExportSource.CurrentScript && ViewModel.SelectedScript is { } named ? named.Name
                        : request.Scenes.Count == 1 ? request.Scenes[0].Name : "カット";
                    if (lines.Count == 0)
                    {
                        MessageBox.Show(this, "書き出す台詞がありません。", "書き出し");
                        return;
                    }
                    if (SaveScript(lines, name, initialDir) is not { } saved) return;
                    target = saved;
                    summary = $"台本を書き出しました（{lines.Count} 行）。\n{saved}";
                    break;
                }
                case ExportFormat.Ymmp:
                {
                    var dlg = new SaveFileDialog { Title = "YMM4 プロジェクトを書き出す", Filter = "YMM4 プロジェクト（*.ymmp）|*.ymmp", FileName = baseName + ".ymmp", InitialDirectory = initialDir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    var result = RunBusy(() => exporter.ExportYmmp(request.Scenes, dlg.FileName, request.YmmpOptions));
                    target = result.YmmpPath;
                    summary = $"YMM4 のプロジェクトを書き出しました。\n{result.YmmpPath}\n\nカットの絵: {result.ImageFolder}";
                    if (result.Warnings.Count > 0)
                        summary += "\n\n注意:\n" + string.Join("\n", result.Warnings.Take(8)) + (result.Warnings.Count > 8 ? $"\nほか {result.Warnings.Count - 8} 件" : "");
                    break;
                }
                case ExportFormat.Video:
                {
                    var ffmpeg = VideoExporter.FindFfmpeg(App.Settings.FfmpegPath);
                    if (ffmpeg is null)
                    {
                        MessageBox.Show(this, "動画の書き出しには FFmpeg（ffmpeg.exe）が必要です。次の画面で ffmpeg.exe を選んでください。\n\n入手先: https://ffmpeg.org/download.html", "FFmpeg が見つかりません");
                        while (true)
                        {
                            var pick = new OpenFileDialog { Title = "ffmpeg.exe を選ぶ", Filter = "ffmpeg.exe|ffmpeg.exe|実行ファイル（*.exe）|*.exe" };
                            if (pick.ShowDialog(this) != true) return;
                            if (RunBusy(() => VideoExporter.IsFfmpeg(pick.FileName)))
                            {
                                ffmpeg = pick.FileName;
                                break;
                            }
                            MessageBox.Show(this, $"選んだファイルは FFmpeg ではありません。ffmpeg.exe を選んでください。\n\n{pick.FileName}", "FFmpeg ではありません", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        App.Settings.FfmpegPath = ffmpeg;
                        App.Settings.Save();
                    }
                    var dlg = new SaveFileDialog { Title = "動画を書き出す", Filter = "MP4 動画（*.mp4）|*.mp4", FileName = baseName + ".mp4", InitialDirectory = initialDir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    var plan = Core.Export.PlaybackPlan.Build(request.Scenes.SelectMany(s => s.Cuts),
                        new Core.Export.SubtitleOptions { Enabled = request.VideoSubtitles, WithoutSpeaker = request.YmmpOptions.SubtitleWithoutSpeaker });
                    if (!VideoExportWindow.Run(this, plan, project.Video, exporter, request.VideoSubtitles ? App.Settings.Subtitle : null,
                            project.SpeakerColors, ffmpeg, dlg.FileName))
                        return;
                    target = dlg.FileName;
                    summary = $"動画を書き出しました（{CutTiming.Format(plan.TotalMs)}）。\n{dlg.FileName}";
                    break;
                }
                case ExportFormat.SheetPdf:
                {
                    var dlg = new SaveFileDialog { Title = "絵コンテシートを書き出す", Filter = "PDF（*.pdf）|*.pdf", FileName = baseName + ".pdf", InitialDirectory = initialDir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    var pages = RunBusy(() => exporter.ExportSheetPdf(request.Scenes, dlg.FileName));
                    target = dlg.FileName;
                    summary = $"絵コンテシート（{pages} ページ）を書き出しました。\n{dlg.FileName}";
                    break;
                }
                case ExportFormat.CutImages:
                case ExportFormat.SheetPng:
                {
                    var isSheet = request.Format == ExportFormat.SheetPng;
                    var dlg = new OpenFolderDialog { Title = isSheet ? "絵コンテシートの画像を保存するフォルダ" : "カットの画像を保存するフォルダ", InitialDirectory = initialDir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    var files = RunBusy(() => isSheet
                        ? exporter.ExportSheetPngs(request.Scenes, dlg.FolderName, baseName)
                        : exporter.ExportCutImages(request.Scenes, dlg.FolderName, sourceName));
                    target = files.FirstOrDefault();
                    summary = isSheet
                        ? $"絵コンテシートを {files.Count} 枚の画像で書き出しました。\n{dlg.FolderName}"
                        : $"カットの画像を {files.Count} 枚書き出しました（{Path.GetFileName(files.FirstOrDefault() ?? "")} など）。\n{dlg.FolderName}";
                    break;
                }
                default:
                    return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "書き出せませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (target is null) return;
        App.Settings.LastExportFolder = Path.GetDirectoryName(target);
        App.Settings.Save();
        ViewModel.StatusMessage = summary.Split('\n')[0];
        if (MessageBox.Show(this, summary + "\n\nフォルダを開きますか？", "書き出し", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
    }

    private static T RunBusy<T>(Func<T> work)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            return work();
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void Try(Action action, string title)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ===================== シーン =====================

    private void AddScene_Click(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Show(this, "新しいシーン", "シーン名", ViewModel.NextSceneName());
        if (name is null) return;
        ViewModel.AddScene(name);
        if (SceneTabs.SelectedItem is not null) SceneTabs.ScrollIntoView(SceneTabs.SelectedItem);
    }

    // ===================== 台本の切り替え =====================

    private void RenameScript_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScript is not { } script) return;
        var name = InputDialog.Show(this, "台本の名前を変更", "台本の名前", script.Name);
        if (name is not null) ViewModel.RenameScript(script, name);
    }

    private void RemoveScript_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScript is not { } script) return;
        if (MessageBox.Show(this, $"台本「{script.Name}」を外しますか？\nこの台本から作ったカットはそのまま残ります。", "台本を外す",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            ViewModel.RemoveScript(script);
    }

    private void RenameScene_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScene is not { } scene) return;
        var name = InputDialog.Show(this, "シーン名を変更", "シーン名", scene.Name);
        if (name is not null) ViewModel.RenameScene(scene, name);
    }

    private void DeleteScene_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScene is not { } scene) return;
        var msg = scene.Cuts.Count > 0
            ? $"シーン「{scene.Name}」と、その {scene.Cuts.Count} カットを削除しますか？"
            : $"シーン「{scene.Name}」を削除しますか？";
        if (MessageBox.Show(this, msg, "シーンを削除", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            ViewModel.DeleteScene(scene);
    }

    // ===================== 台本ビュー → カット =====================

    private void CreateCut_Click(object sender, RoutedEventArgs e) => CreateCutFromSelection();

    private void AppendToCut_Click(object sender, RoutedEventArgs e) => AppendSelectionToCut();

    /// <summary>選んだ行を、絵コンテ表で選んでいるカットの DIALOGUE（ト書きは ACTION）に足す。</summary>
    private void AppendSelectionToCut()
    {
        var selected = ScriptList.SelectedItems.OfType<ScriptLineItem>().ToList();
        if (selected.Count == 0)
        {
            ViewModel.StatusMessage = "台本の行を選んでください（Shift/Ctrl で範囲・複数選択）";
            return;
        }
        if (ViewModel.AppendToSelectedCut(selected) && ViewModel.SelectedCut is { } cut) CutGrid.ScrollIntoView(cut);
    }

    private void CreateCutFromSelection()
    {
        var selected = ScriptList.SelectedItems.OfType<ScriptLineItem>().ToList();
        if (selected.Count == 0)
        {
            ViewModel.StatusMessage = "台本の行を選んでください（Shift/Ctrl で範囲・複数選択）";
            return;
        }
        var cut = ViewModel.CreateCut(selected);
        if (cut is null) return;
        CutGrid.ScrollIntoView(cut);
        // 次に使う行へ選択を進める（続けてカットを作りやすくする）
        var last = selected.Max(i => i.Index);
        ScriptList.SelectedItems.Clear();
        if (last + 1 < ViewModel.ScriptItems.Count)
        {
            var next = ViewModel.ScriptItems[last + 1];
            ScriptList.SelectedItem = next;
            ScriptList.ScrollIntoView(next);
            // キーボード（Shift+↓ と Enter）で続けて選べるよう、行そのものにフォーカスを置く
            ScriptList.UpdateLayout();
            if (ScriptList.ItemContainerGenerator.ContainerFromItem(next) is ListBoxItem item) item.Focus();
            else ScriptList.Focus();
        }
        else
        {
            ScriptList.Focus();
        }
    }

    private void CreateCutsForUnused_Click(object sender, RoutedEventArgs e)
    {
        var unused = ViewModel.ScriptItems.Where(i => !i.IsUsed).ToList();
        if (unused.Count == 0) return;
        if (MessageBox.Show(this, $"未使用の {unused.Count} 行を、1行ずつカットにします。", "カットを作成",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        ViewModel.SelectedCut = ViewModel.SelectedScene?.Cuts.LastOrDefault();
        foreach (var item in unused) ViewModel.CreateCut([item]);
    }

    // ===================== カットの操作 =====================

    private Cut? CutFrom(object sender) =>
        (sender as FrameworkElement)?.DataContext as Cut ?? ViewModel.SelectedCut;

    private void InsertEmptyCut_Click(object sender, RoutedEventArgs e) => ViewModel.InsertEmptyCutCommand.Execute(null);

    private void MoveCutUp_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } c) ViewModel.MoveCut(c, -1);
    }

    private void MoveCutDown_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } c) ViewModel.MoveCut(c, +1);
    }

    private void MergeCut_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } c) ViewModel.MergeWithNext(c);
    }

    private void DeleteCut_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is not { } c) return;
        if (MessageBox.Show(this, $"カット {c.Number} を削除しますか？", "カットを削除",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            ViewModel.DeleteCut(c);
    }

    private void ClearAudio_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectedCut?.Time.ClearClips();
        ViewModel.CommitChange();
    }

    private void CutGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (ViewModel.SelectedCut is not { } c) return;
        if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is Key.Up or Key.Down)
        {
            ViewModel.MoveCut(c, e.SystemKey == Key.Up ? -1 : 1);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Delete)
        {
            DeleteCut_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
        {
            PasteImage();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
        {
            CopyPicture(c);
            e.Handled = true;
        }
    }

    // ----- ドラッグで並べ替え（CUT 列のつまみ） -----

    private void DragHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragCut = (sender as FrameworkElement)?.DataContext as Cut;
    }

    private void DragHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragCut is null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        var cut = _dragCut;
        _dragStart = null;
        _dragCut = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(CutDragFormat, cut), DragDropEffects.Move);
    }

    private void CutGrid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(CutDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>カットをドラッグして表の上端・下端に近づけたら、表を自動でスクロールする（端に近いほど速く）。</summary>
    private void CutGrid_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(CutDragFormat) || Services.RightDragScroll.FindViewer(CutGrid) is not { } viewer) return;
        var y = e.GetPosition(viewer).Y;
        var step = AutoScrollStep(y, viewer.ActualHeight);
        if (step != 0) viewer.ScrollToVerticalOffset(viewer.VerticalOffset + step);
    }

    /// <summary>端から <c>edge</c> px の中に入ったら、端に近いほど大きく（最大 <c>max</c> px）動かす。</summary>
    public static double AutoScrollStep(double y, double height, double edge = 56, double max = 28)
    {
        if (height <= 0) return 0;
        edge = Math.Min(edge, height / 3);
        if (y < edge) return -max * (1 - Math.Max(0, y) / edge);
        if (y > height - edge) return max * (1 - Math.Max(0, height - y) / edge);
        return 0;
    }

    private void CutGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(CutDragFormat) is not Cut cut || ViewModel.SelectedScene is not { } scene) return;
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        var target = row?.Item as Cut;
        var to = target is null ? scene.Cuts.Count - 1 : scene.Cuts.IndexOf(target);
        ViewModel.MoveCutTo(cut, to);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // ===================== PICTURE =====================

    private void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Cut cut) EditPicture(cut);
    }

    private void EditPictureMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } cut) EditPicture(cut);
    }

    private void EditPicture(Cut cut)
    {
        ViewModel.SelectedCut = cut;
        var window = new PaintWindow(ViewModel, cut) { Owner = this };
        window.ShowDialog();
    }

    // ----- ほかのソフトで描いた画像の取り込み（ドロップ・ファイル選択・貼り付け） -----

    private static string[] ImageFiles(IDataObject data)
    {
        try
        {
            return data.GetData(DataFormats.FileDrop) is string[] files ? files.Where(ImageImport.IsImageFile).ToArray() : [];
        }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException)
        {
            return [];
        }
    }

    private static bool HasImage(IDataObject data) =>
        ImageFiles(data).Length > 0 || data.GetDataPresent(DataFormats.Bitmap);

    private void Picture_DragOver(object sender, DragEventArgs e)
    {
        // カットの並べ替えなど、画像でないドラッグは表へそのまま流す
        if (e.Data.GetDataPresent(CutDragFormat) || !HasImage(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        SetDropHint(sender, true);
        e.Handled = true;
    }

    private void Picture_DragLeave(object sender, DragEventArgs e) => SetDropHint(sender, false);

    private void Picture_Drop(object sender, DragEventArgs e)
    {
        SetDropHint(sender, false);
        if (e.Data.GetDataPresent(CutDragFormat) || (sender as FrameworkElement)?.DataContext is not Cut cut) return;
        var files = ImageFiles(e.Data);
        if (files.Length > 0)
        {
            e.Handled = true;
            ImportImageFile(cut, files[0], files.Length);
        }
        else if (TryGetBitmap(e.Data) is { } bitmap)
        {
            e.Handled = true;
            ImportImage(cut, bitmap, "画像");
        }
    }

    private static void SetDropHint(object sender, bool visible)
    {
        if ((sender as Border)?.Child is not Grid grid) return;
        var hint = grid.Children.OfType<Border>().FirstOrDefault(b => b.Name == "DropHint");
        if (hint is not null) hint.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static BitmapSource? TryGetBitmap(IDataObject data) => ClipboardImage.TryGet(data);

    private void ImportImageMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is not { } cut) return;
        var exts = string.Join(";", ImageImport.Extensions.Select(x => "*" + x));
        var dlg = new OpenFileDialog { Title = $"カット {cut.Number} に取り込む画像", Filter = $"画像|{exts}|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        ImportImageFile(cut, dlg.FileName, 1);
    }

    private void PasteImageMenu_Click(object sender, RoutedEventArgs e) => PasteImage();

    // ----- カットの絵のコピー・貼り付け -----

    private const string PictureClipboardFormat = "VoiScripterBoard.Picture";
    private CopiedPicture? _copiedPicture;

    private void CopyPictureIcon_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Cut cut) return;
        ViewModel.SelectedCut = cut;
        CopyPicture(cut);
        e.Handled = true;
    }

    private void CopyPictureMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is { } cut) CopyPicture(cut);
    }

    /// <summary>
    /// カットの絵をコピーする。アプリの中ではレイヤーごと覚え、クリップボードには統合した画像も入れる
    /// （ほかのソフトにも貼り付けられる）。
    /// </summary>
    private void CopyPicture(Cut cut)
    {
        if (PictureStore.Copy(ViewModel.WorkingFolder, cut) is not { } copied)
        {
            ViewModel.StatusMessage = $"カット {cut.Number} にはまだ絵がありません";
            return;
        }
        _copiedPicture = copied;
        var data = new DataObject();
        data.SetData(PictureClipboardFormat, copied.Token);
        try
        {
            var flat = ViewModel.ToAbsolute(cut.Picture.FlatFile!);
            if (File.Exists(flat))
            {
                data.SetData("PNG", new MemoryStream(File.ReadAllBytes(flat)));
                if (ImageIo.LoadForDisplay(flat) is { } bmp) data.SetImage(bmp);
            }
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (Exception ex) when (ex is COMException or IOException or ExternalException)
        {
            // クリップボードが使えなくても、アプリの中での貼り付けはできる
        }
        ViewModel.StatusMessage = $"カット {cut.Number} の絵をコピーしました。貼り付けたいカットを選んで Ctrl+V";
    }

    /// <summary>クリップボードの中身が、このウィンドウでコピーした絵なら返す。</summary>
    private CopiedPicture? CopiedPictureOnClipboard(IDataObject? data)
    {
        if (_copiedPicture is not { } copied || data is null) return null;
        try
        {
            return data.GetDataPresent(PictureClipboardFormat) && data.GetData(PictureClipboardFormat) as string == copied.Token ? copied : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private void PastePicture(Cut cut, CopiedPicture copied)
    {
        if (!PictureStore.IsAvailable(copied))
        {
            MessageBox.Show(this, "コピーした絵のファイルが見つかりません（別の絵コンテを開いたあとなど）。もう一度コピーしてください。",
                "絵の貼り付け", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ViewModel.SelectedCut = cut;
        if (PicturePasteDialog.Ask(this, copied, cut) is not { } options) return;
        var hadCamera = cut.Camera.IsSet;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            PictureStore.Paste(ViewModel.WorkingFolder, cut, copied, options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            MessageBox.Show(this, ex.Message, "絵を貼り付けられませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        ViewModel.PictureChanged();
        var how = options.Mode switch
        {
            PicturePasteMode.Replace => "複製しました",
            PicturePasteMode.Overlay => "上に重ねました",
            _ => "下絵にしました",
        };
        var camera = hadCamera && !cut.Camera.IsSet ? "。キャンバスの大きさが変わったのでカメラ設定を外しました" : "";
        ViewModel.StatusMessage = $"カット {copied.SourceNumber} の絵をカット {cut.Number} に{how}（Ctrl+Z で元に戻せます）{camera}";
    }

    private void PasteImage()
    {
        if (ViewModel.SelectedCut is not { } cut) return;
        IDataObject? data;
        try
        {
            data = Clipboard.GetDataObject();
        }
        catch (COMException)
        {
            data = null;
        }
        if (CopiedPictureOnClipboard(data) is { } copied)
        {
            PastePicture(cut, copied);
            return;
        }
        var files = data is null ? [] : ImageFiles(data);
        if (files.Length > 0)
        {
            ImportImageFile(cut, files[0], files.Length);
            return;
        }
        if (data is not null && TryGetBitmap(data) is { } bitmap)
        {
            ImportImage(cut, bitmap, "貼り付けた画像");
            return;
        }
        ViewModel.StatusMessage = "クリップボードに画像がありません";
    }

    private void ImportImageFile(Cut cut, string path, int fileCount)
    {
        BitmapSource image;
        try
        {
            image = ImageImport.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or InvalidOperationException or COMException or OverflowException)
        {
            MessageBox.Show(this,
                $"{Path.GetFileName(path)} を画像として読めませんでした。\nPNG や JPEG で書き出したものをドロップしてください。\n\n{ex.Message}",
                "画像の取り込み", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ImportImage(cut, image, PictureStore.LayerNameFor(path),
            fileCount > 1 ? $"。{fileCount} 枚ドロップされたので 1 枚目（{Path.GetFileName(path)}）だけ使いました" : "");
    }

    private void ImportImage(Cut cut, BitmapSource image, string layerName, string note = "")
    {
        ViewModel.SelectedCut = cut;
        var mode = ImageImportMode.Replace;
        if (!cut.Picture.IsEmpty)
        {
            if (ImageImportDialog.Ask(this, cut) is not { } chosen) return;
            mode = chosen;
        }

        var hadCamera = cut.Camera.IsSet;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            PictureStore.Import(ViewModel.WorkingFolder, cut, image, layerName, mode);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "画像を取り込めませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        ViewModel.PictureChanged();
        // 描画画面の「最近の画像」から、ほかのカットでもすぐ使えるようにする
        ViewModel.RecentImages.Add(image, layerName);

        var pic = cut.Picture;
        var what = mode == ImageImportMode.AddLayer ? "画像をレイヤーとして重ねました" : $"画像を取り込みました（{pic.CanvasWidth}×{pic.CanvasHeight}）";
        var camera = hadCamera && !cut.Camera.IsSet ? "。キャンバスの大きさが変わったのでカメラ設定を外しました" : "";
        ViewModel.StatusMessage = $"カット {cut.Number}: {what}{note}{camera}";
    }

    // ===================== TIME =====================

    private void Time_DragOver(object sender, DragEventArgs e)
    {
        // カットの並べ替えは表へそのまま流す
        if (e.Data.GetDataPresent(CutDragFormat)) return;
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Time_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(CutDragFormat)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || CutFrom(sender) is not { } cut) return;
        e.Handled = true;
        var failed = ViewModel.AddAudio(cut, files);
        if (failed.Count > 0)
            MessageBox.Show(this, "次のファイルは音声として読めませんでした:\n" + string.Join("\n", failed),
                "音声の追加", MessageBoxButton.OK, MessageBoxImage.Information);
        ViewModel.StatusMessage = $"カット {cut.Number}: 音声 {files.Length - failed.Count} 件を追加（合計 {CutTiming.Format(cut.TotalMs)}）";
    }

    private void RemoveClip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AudioClip clip) return;
        var cut = ViewModel.SelectedScene?.Cuts.FirstOrDefault(c => c.Time.Clips.Contains(clip));
        if (cut is not null) ViewModel.RemoveClip(cut, clip);
    }
}
