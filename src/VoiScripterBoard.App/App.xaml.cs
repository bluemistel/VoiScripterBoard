using System.Windows;
using System.Windows.Threading;
using VoiScripterBoard.App.Services;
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
        SetTheme(Settings.Theme);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length > 0) window.ViewModel.OpenProjectFolder(e.Args[0]);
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

    public static bool IsDark => Settings.Theme == "Dark";

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(MainWindow, e.Exception.Message, "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
