using System.Windows;
using Microsoft.Win32;
using VoiScripterBoard.App.ViewModels;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 音声フォルダ（音声と同じ名前の txt）から、カットの台詞に音声を割り当てる確認画面。
/// 適用すると、決めた内容（<see cref="Plans"/>）を返す。
/// </summary>
public partial class VoiceAssignWindow : Window
{
    public VoiceAssignViewModel ViewModel { get; }

    public List<VoiceCutPlan> Plans { get; private set; } = [];

    public VoiceAssignWindow(MainViewModel main, string folder)
    {
        InitializeComponent();
        ViewModel = new VoiceAssignViewModel(main, folder);
        DataContext = ViewModel;
        CurrentSceneRadio.IsChecked = !ViewModel.AllScenes;
        Loaded += (_, _) => ViewModel.Rescan();
    }

    /// <summary>フォルダを選ぶ。選ばなければ null。</summary>
    public static string? PickFolder(Window owner, string? initial)
    {
        var dlg = new OpenFolderDialog { Title = "音声フォルダを選ぶ（合成音声ソフトから出力した音声と txt を検出）" };
        if (!string.IsNullOrEmpty(initial) && System.IO.Directory.Exists(initial)) dlg.InitialDirectory = initial;
        return dlg.ShowDialog(owner) == true ? dlg.FolderName : null;
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder(this, ViewModel.Folder) is { } folder) ViewModel.Folder = folder;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var plans = ViewModel.BuildPlan();
        if (plans.Count == 0)
        {
            MessageBox.Show(this, "割り当てる音声がありません。", Title);
            return;
        }
        Plans = plans;
        DialogResult = true;
    }
}
