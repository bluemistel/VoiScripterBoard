using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Storage;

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
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.S: SaveProject(saveAs: false); e.Handled = true; break;
            case Key.O: Open_Click(sender, e); e.Handled = true; break;
            case Key.N: New_Click(sender, e); e.Handled = true; break;
        }
    }

    // ===================== ファイル =====================

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        ViewModel.NewProject();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFolderDialog { Title = "絵コンテのプロジェクトフォルダを開く" };
        if (dlg.ShowDialog(this) != true) return;
        OpenFolder(dlg.FolderName);
    }

    private void OpenFolder(string folder)
    {
        try
        {
            ViewModel.OpenProjectFolder(folder);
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
        var folder = ViewModel.ProjectFolder;
        if (saveAs || folder is null)
        {
            var dlg = new OpenFolderDialog { Title = "保存先のフォルダを選ぶ（中にプロジェクトのファイルと絵を保存します）" };
            if (dlg.ShowDialog(this) != true) return false;
            folder = dlg.FolderName;
            // 関係のないファイルがあるフォルダなら、プロジェクト名のフォルダを作ってその中に保存する
            if (!File.Exists(ProjectStore.ProjectFilePath(folder)) && Directory.EnumerateFileSystemEntries(folder).Any())
                folder = Path.Combine(folder, SafeFileName(ViewModel.Project.Name));
        }
        try
        {
            ViewModel.Save(folder);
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

    private void More_Click(object sender, RoutedEventArgs e)
    {
        RecentMenu.Items.Clear();
        foreach (var path in App.Settings.RecentProjects)
        {
            var item = new MenuItem { Header = path };
            item.Click += (_, _) =>
            {
                if (ConfirmDiscard()) OpenFolder(path);
            };
            RecentMenu.Items.Add(item);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
        MoreButton.ContextMenu.PlacementTarget = MoreButton;
        MoreButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        MoreButton.ContextMenu.IsOpen = true;
    }

    private void ImportVoiScripterJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "VoiScripter のプロジェクト JSON", Filter = "JSON（*.json）|*.json|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        Try(() => ViewModel.ImportVoiScripterProject(dlg.FileName), "読み込めませんでした");
    }

    private void ImportCharacters_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "VoiScripter のキャラクター設定 CSV", Filter = "CSV（*.csv）|*.csv|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        Try(() => ViewModel.ImportCharacterColors(dlg.FileName), "読み込めませんでした");
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        App.SetTheme(App.IsDark ? "Light" : "Dark");
        ViewModel.RebuildScriptItems();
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
        ViewModel.IsDirty = true;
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
        if (!project.AllCuts().Any())
        {
            MessageBox.Show(this, "まだカットがありません。台本の行を選んでカットを作ってから書き出してください。", "書き出し");
            return;
        }
        var request = ExportDialog.Show(this, project, ViewModel.SelectedScene, App.Settings);
        if (request is null) return;
        App.Settings.Save();

        var exporter = CreateExporter();
        var baseName = SafeFileName(project.Name);
        if (request.Scenes.Count == 1 && project.Scenes.Count > 1) baseName += "_" + SafeFileName(request.Scenes[0].Name);
        var initialDir = App.Settings.LastExportFolder is { } last && Directory.Exists(last) ? last : ViewModel.ProjectFolder;

        string? target = null;
        string summary;
        try
        {
            switch (request.Format)
            {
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
                        var pick = new OpenFileDialog { Title = "ffmpeg.exe を選ぶ", Filter = "ffmpeg.exe|ffmpeg.exe|実行ファイル（*.exe）|*.exe" };
                        if (pick.ShowDialog(this) != true) return;
                        ffmpeg = pick.FileName;
                        App.Settings.FfmpegPath = ffmpeg;
                        App.Settings.Save();
                    }
                    var dlg = new SaveFileDialog { Title = "動画を書き出す", Filter = "MP4 動画（*.mp4）|*.mp4", FileName = baseName + ".mp4", InitialDirectory = initialDir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    var plan = Core.Export.PlaybackPlan.Build(request.Scenes.SelectMany(s => s.Cuts),
                        new Core.Export.SubtitleOptions { Enabled = request.VideoSubtitles, WithoutSpeaker = request.YmmpOptions.SubtitleWithoutSpeaker });
                    if (!VideoExportWindow.Run(this, plan, project.Video, exporter, ((FontFamily)FindResource("UiFont")).Source, request.VideoSubtitles, ffmpeg, dlg.FileName))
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
                        : exporter.ExportCutImages(request.Scenes, dlg.FolderName));
                    target = files.FirstOrDefault();
                    summary = isSheet
                        ? $"絵コンテシートを {files.Count} 枚の画像で書き出しました。\n{dlg.FolderName}"
                        : $"カットの画像を {files.Count} 枚書き出しました（C001.png〜）。\n{dlg.FolderName}";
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

    private void ScriptList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CreateCutFromSelection();
        e.Handled = true;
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

    private void ClearAudio_Click(object sender, RoutedEventArgs e) => ViewModel.SelectedCut?.Time.ClearClips();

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

    // ===================== TIME =====================

    private void Time_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Time_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || CutFrom(sender) is not { } cut) return;
        e.Handled = true;
        var failed = ViewModel.AddAudio(cut, files);
        if (failed.Count > 0)
            MessageBox.Show(this, "次のファイルは音声として読めませんでした:\n" + string.Join("\n", failed),
                "音声の追加", MessageBoxButton.OK, MessageBoxImage.Information);
        ViewModel.StatusMessage = $"カット {cut.Number}: 音声 {files.Length - failed.Count} 件を追加（合計 {CutTiming.Format(cut.Time.TotalMs)}）";
    }

    private void RemoveClip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AudioClip clip) return;
        var cut = ViewModel.SelectedScene?.Cuts.FirstOrDefault(c => c.Time.Clips.Contains(clip));
        if (cut is not null) ViewModel.RemoveClip(cut, clip);
    }
}
