using System.Windows;
using System.Windows.Threading;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.App.Views;

namespace VoiScripterBoard.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        Settings = AppSettings.Load();
        UseAppIconForAllWindows();
        Core.Models.CutTiming.Defaults = Settings.CreateTiming();
        SetTheme(Settings.Theme);

        // 異常終了などで残った古い作業フォルダを片付ける
        MainViewModel.CleanupStaleWorkFolders(TimeSpan.FromDays(7));

        var window = new MainWindow();
        MainWindow = window;
        // ファイルを指定せずに起動したときはスタート画面から始める
        if (e.Args.Length == 0 && Settings.ShowStartScreen) window.ShowStartScreen();
        window.Show();
        // .vsboard をアプリにドロップして起動したとき・「プログラムから開く」で開いたとき
        if (e.Args.Length > 0) window.OpenProject(e.Args[0]);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Settings.Save();
        base.OnExit(e);
    }

    /// <summary>配色を切り替える（"Light" / "Dark"）。</summary>
    public static void SetTheme(string theme)
    {
        var dicts = Current.Resources.MergedDictionaries;
        var source = new Uri(theme == "Dark" ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        dicts[0] = new ResourceDictionary { Source = source };
        Settings.Theme = theme == "Dark" ? "Dark" : "Light";
    }

    /// <summary>どのウィンドウ（ダイアログも）のタイトルバーにもアプリのアイコンを出す。</summary>
    private static void UseAppIconForAllWindows()
    {
        var icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window { Icon: null } w) w.Icon = icon;
        }));
    }

    public static bool IsDark => Settings.Theme == "Dark";

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(MainWindow, e.Exception.Message, "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
