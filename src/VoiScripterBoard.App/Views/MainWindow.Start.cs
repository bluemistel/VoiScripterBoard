using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Storage;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 起動したときのスタート画面。台本（CSV）・絵コンテのパッケージ（.vsbx）の読み込みか、新規作成を選ぶ。
/// 絵コンテを開いたり読み込んだりしたら閉じる。
/// </summary>
public partial class MainWindow
{
    /// <summary>VoiScripter の配布ページ。</summary>
    public const string VoiScripterUrl = "https://bluemist.booth.pm/items/7272767";

    public bool IsStartScreenVisible => StartScreen.Visibility == Visibility.Visible;

    public void ShowStartScreen()
    {
        SkipStartCheck.IsChecked = !App.Settings.ShowStartScreen;
        StartScreen.Visibility = Visibility.Visible;
        ViewModel.PropertyChanged -= HideStartOnProjectChange;
        ViewModel.PropertyChanged += HideStartOnProjectChange;
    }

    public void HideStartScreen()
    {
        StartScreen.Visibility = Visibility.Collapsed;
        ViewModel.PropertyChanged -= HideStartOnProjectChange;
    }

    // ショートカットキー（Ctrl+O など）で開いたときも閉じる
    private void HideStartOnProjectChange(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Project) or nameof(MainViewModel.WindowTitle) or nameof(MainViewModel.HasScript))
            HideStartScreen();
    }

    private void StartScript_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "台本を読み込む（話者,セリフ）",
            Filter = "台本（*.csv;*.txt）|*.csv;*.txt|すべてのファイル|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        HideStartScreen();
        ImportScriptFiles(dlg.FileNames);
    }

    private void StartPackage_Click(object sender, RoutedEventArgs e)
    {
        var ext = Core.Exchange.StoryboardPackage.Extension;
        var dlg = new OpenFileDialog { Title = "絵コンテのパッケージを読み込む", Filter = $"絵コンテのパッケージ（*{ext}）|*{ext}|すべてのファイル|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        HideStartScreen();
        ImportPackage(dlg.FileName);
    }

    // 台本がないとどこから始めるか分からないので、空のト書きとカットを1つずつ用意する
    // （台本の読み込みは、台本からカットを作るのでカットを用意しない）
    private void StartNew_Click(object sender, RoutedEventArgs e)
    {
        HideStartScreen();
        ViewModel.StartBlankStoryboard();
    }

    private void StartOpen_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "絵コンテを開く",
            Filter = $"絵コンテ（*{ProjectArchive.Extension}）|*{ProjectArchive.Extension}|以前のフォルダ形式（{ProjectStore.ProjectFileName}）|{ProjectStore.ProjectFileName}|すべてのファイル|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        HideStartScreen();
        OpenProject(dlg.FileName);
    }

    private void StartDownload_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(VoiScripterUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"ブラウザを開けませんでした。\n{VoiScripterUrl}", "VoiScripter");
        }
    }

    private void SkipStart_Changed(object sender, RoutedEventArgs e) => App.Settings.ShowStartScreen = SkipStartCheck.IsChecked != true;

    private void StartScreen_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedStartFiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void StartScreen_Drop(object sender, DragEventArgs e)
    {
        var files = DroppedStartFiles(e);
        if (files.Length == 0) return;
        e.Handled = true;
        HideStartScreen();
        if (files.FirstOrDefault(f => f.EndsWith(ProjectArchive.Extension, StringComparison.OrdinalIgnoreCase)) is { } project) OpenProject(project);
        else ImportScriptFiles(files);
    }

    /// <summary>スタート画面に落とせるファイル（台本・VoiScripter のプロジェクト・パッケージ・絵コンテ）。</summary>
    private static string[] DroppedStartFiles(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return [];
        return files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".csv" or ".txt" or ".json"
                                || f.EndsWith(Core.Exchange.StoryboardPackage.Extension, StringComparison.OrdinalIgnoreCase)
                                || f.EndsWith(ProjectArchive.Extension, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
