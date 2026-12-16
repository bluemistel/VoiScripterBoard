using System.Windows;
using System.Windows.Controls;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Ymmp;

namespace VoiScripterBoard.App.Views;

public enum ExportFormat
{
    Ymmp,
    CutImages,
    SheetPdf,
    SheetPng,
    Video,
    Script,
    Package,
}

/// <summary>台本として書き出すときの元。</summary>
public enum ScriptExportSource
{
    /// <summary>台本の欄で選んでいる台本。</summary>
    CurrentScript,
    /// <summary>選んだシーンのカットの DIALOGUE の順。</summary>
    CutOrder,
}

public sealed record ExportRequest(ExportFormat Format, IReadOnlyList<Scene> Scenes, YmmpExportOptions YmmpOptions, bool VideoSubtitles,
    ScriptExportSource ScriptSource = ScriptExportSource.CurrentScript, bool ScriptIncludeAction = false, Cut? SingleCut = null);

/// <summary>書き出しの設定（形式・対象シーン・YMM4 の設定）。</summary>
public static class ExportDialog
{
    private static readonly (ExportFormat Format, string Label, string Note)[] Formats =
    [
        (ExportFormat.Ymmp, "YMM4 プロジェクト（.ymmp）", "カットの絵を TIME の長さで並べ、音声と字幕も配置します"),
        (ExportFormat.Video, "動画（MP4）", "カメラワーク・場面転換・音声を入れた動画。FFmpeg を使います"),
        (ExportFormat.CutImages, "カットの画像（PNG）", "1カット1枚。動画サイズで、カメラ枠の中を書き出します"),
        (ExportFormat.SheetPdf, "絵コンテシート（PDF）", "A4 縦・1ページ5カットの用紙形式"),
        (ExportFormat.SheetPng, "絵コンテシート（PNG）", "PDF と同じ用紙を1ページ1枚の画像で"),
        (ExportFormat.Script, "台本（CSV / TXT）", "「話者,セリフ」形式。VoiScripter で読み込めます"),
        (ExportFormat.Package, "VoiScripter 用の絵コンテ（.vsbx）", "台本とカットの絵。VoiScripter のストーリーボードに差し込めます"),
    ];

    public static ExportRequest? Show(Window owner, StoryboardProject project, Scene? currentScene, AppSettings settings, ScriptBook? currentScript = null, Cut? currentCut = null)
    {
        var res = Application.Current;
        Style Res(string key) => (Style)res.FindResource(key);

        // ---- 形式 ----
        var formatPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var formatButtons = new Dictionary<ExportFormat, RadioButton>();
        Enum.TryParse<ExportFormat>(settings.ExportFormat, out var lastFormat);
        foreach (var (format, label, note) in Formats)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = label });
            content.Children.Add(new TextBlock { Text = note, Style = Res("SubText"), FontSize = 11 });
            var rb = new RadioButton { GroupName = "format", Content = content, Margin = new Thickness(0, 0, 0, 8), IsChecked = format == lastFormat };
            formatButtons[format] = rb;
            formatPanel.Children.Add(rb);
        }

        // ---- 対象シーン ----
        var sceneChecks = new List<(Scene Scene, CheckBox Box)>();
        var sceneList = new StackPanel();
        foreach (var scene in project.Scenes)
        {
            var box = new CheckBox
            {
                Content = $"{scene.Name}（{scene.Cuts.Count} カット・{CutTiming.Format(scene.Cuts.Sum(c => c.TotalMs))}）",
                IsChecked = true,
                Margin = new Thickness(0, 0, 0, 4),
                IsEnabled = scene.Cuts.Count > 0,
            };
            if (scene.Cuts.Count == 0) box.IsChecked = false;
            sceneChecks.Add((scene, box));
            sceneList.Children.Add(box);
        }
        var sceneScroll = new ScrollViewer { Content = sceneList, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var allButton = new Button { Content = "すべて", Style = Res("SmallButton"), Margin = new Thickness(0, 0, 6, 0) };
        var currentButton = new Button { Content = "表示中のシーンだけ", Style = Res("SmallButton"), IsEnabled = currentScene is not null };
        allButton.Click += (_, _) => { foreach (var (s, b) in sceneChecks) b.IsChecked = s.Cuts.Count > 0; };
        currentButton.Click += (_, _) => { foreach (var (s, b) in sceneChecks) b.IsChecked = s == currentScene && s.Cuts.Count > 0; };
        var sceneButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 14), Children = { allButton, currentButton } };

        // 対象: シーンを選ぶか、表で選んでいるカットだけか
        var cutScene = currentCut is null ? null : project.Scenes.FirstOrDefault(s => s.Cuts.Contains(currentCut));
        var byScene = new RadioButton { GroupName = "target", Content = "シーンを選ぶ", IsChecked = true, Margin = new Thickness(0, 0, 18, 0) };
        var byCut = new RadioButton
        {
            GroupName = "target",
            Content = currentCut is null ? "選んでいるカットだけ" : $"選んでいるカット C{currentCut.Number} だけ",
            IsEnabled = cutScene is not null,
            ToolTip = cutScene is null ? "絵コンテの表でカットを選ぶと使えます" : $"{cutScene.Name} のカット {currentCut!.Number}",
        };
        var targetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8), Children = { byScene, byCut } };

        // ---- YMM4 の設定 ----
        var joined = new RadioButton { GroupName = "timeline", Content = "1本のタイムラインにつなげる", IsChecked = !settings.YmmpPerScene, Margin = new Thickness(0, 0, 0, 4) };
        var perScene = new RadioButton { GroupName = "timeline", Content = "シーンごとにタイムラインを分ける", IsChecked = settings.YmmpPerScene, Margin = new Thickness(0, 0, 0, 8) };
        var subtitles = new CheckBox { Content = "DIALOGUE を字幕にする", IsChecked = settings.YmmpSubtitles, Margin = new Thickness(0, 0, 0, 4) };
        var noSpeaker = new CheckBox { Content = "字幕から話者名を外す", ToolTip = "ずんだもん「…」→ …", IsChecked = settings.YmmpSubtitleWithoutSpeaker, Margin = new Thickness(20, 0, 0, 0) };
        noSpeaker.SetBinding(UIElement.IsEnabledProperty, new System.Windows.Data.Binding(nameof(CheckBox.IsChecked)) { Source = subtitles });
        var ymmpPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        ymmpPanel.Children.Add(Heading("YMM4 の設定"));
        ymmpPanel.Children.Add(joined);
        ymmpPanel.Children.Add(perScene);
        ymmpPanel.Children.Add(subtitles);
        ymmpPanel.Children.Add(noSpeaker);
        ymmpPanel.Children.Add(new TextBlock
        {
            Text = $"動画: {project.Video.Width}×{project.Video.Height}・{project.Video.Fps}fps。カットの絵は ymmp と同じ場所の「（名前）_カット画像」フォルダにコピーします。",
            Style = Res("SubText"), FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 8, 0, 0),
        });

        // ---- 動画の設定 ----
        var videoSubtitles = new CheckBox { Content = "DIALOGUE を字幕として焼き込む", IsChecked = settings.VideoSubtitles, Margin = new Thickness(0, 0, 0, 4) };
        var videoNoSpeaker = new CheckBox { Content = "字幕から話者名を外す", IsChecked = settings.YmmpSubtitleWithoutSpeaker, Margin = new Thickness(20, 0, 0, 0) };
        videoNoSpeaker.SetBinding(UIElement.IsEnabledProperty, new System.Windows.Data.Binding(nameof(CheckBox.IsChecked)) { Source = videoSubtitles });
        var videoPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        videoPanel.Children.Add(Heading("動画の設定"));
        videoPanel.Children.Add(videoSubtitles);
        videoPanel.Children.Add(videoNoSpeaker);
        videoPanel.Children.Add(new TextBlock
        {
            Text = $"{project.Video.Width}×{project.Video.Height}・{project.Video.Fps}fps・H.264 / AAC。",
            Style = Res("SubText"), FontSize = 11, Margin = new Thickness(0, 8, 0, 0),
        });

        // ---- 台本の設定 ----
        var hasScript = currentScript is { Lines.Count: > 0 };
        var fromScript = new RadioButton
        {
            GroupName = "scriptSource", Content = hasScript ? $"今の台本（{currentScript!.Name}・{currentScript.Lines.Count} 行）" : "今の台本",
            IsChecked = hasScript, IsEnabled = hasScript, Margin = new Thickness(0, 0, 0, 4),
        };
        var fromCuts = new RadioButton { GroupName = "scriptSource", Content = "選んだシーンのカットの順", IsChecked = !hasScript, Margin = new Thickness(0, 0, 0, 4),
            ToolTip = "カットの DIALOGUE を上から順に台本の行にします" };
        var withAction = new CheckBox { Content = "ACTION をト書きとして入れる", Margin = new Thickness(20, 0, 0, 0) };
        withAction.SetBinding(UIElement.IsEnabledProperty, new System.Windows.Data.Binding(nameof(RadioButton.IsChecked)) { Source = fromCuts });
        var scriptPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        scriptPanel.Children.Add(Heading("台本の元"));
        scriptPanel.Children.Add(fromScript);
        scriptPanel.Children.Add(fromCuts);
        scriptPanel.Children.Add(withAction);
        var sceneHeading = Heading("対象");

        void UpdateVisibility()
        {
            var isScript = formatButtons[ExportFormat.Script].IsChecked == true;
            scriptPanel.Visibility = isScript ? Visibility.Visible : Visibility.Collapsed;
            var showScenes = !isScript || fromCuts.IsChecked == true;
            foreach (var e in new UIElement[] { sceneHeading, targetRow }) e.Visibility = showScenes ? Visibility.Visible : Visibility.Collapsed;
            var showList = showScenes && byScene.IsChecked == true;
            foreach (var e in new UIElement[] { sceneScroll, sceneButtons }) e.Visibility = showList ? Visibility.Visible : Visibility.Collapsed;
            ymmpPanel.Visibility = formatButtons[ExportFormat.Ymmp].IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            videoPanel.Visibility = formatButtons[ExportFormat.Video].IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var rb in formatButtons.Values) rb.Checked += (_, _) => UpdateVisibility();
        fromScript.Checked += (_, _) => UpdateVisibility();
        fromCuts.Checked += (_, _) => UpdateVisibility();
        byScene.Checked += (_, _) => UpdateVisibility();
        byCut.Checked += (_, _) => UpdateVisibility();
        UpdateVisibility();

        var ok = new Button { Content = "書き出し", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Style = Res("PrimaryButton") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } };

        var panel = new StackPanel { Margin = new Thickness(20), MinWidth = 420 };
        panel.Children.Add(Heading("書き出す形式"));
        panel.Children.Add(formatPanel);
        panel.Children.Add(scriptPanel);
        panel.Children.Add(sceneHeading);
        panel.Children.Add(targetRow);
        panel.Children.Add(sceneScroll);
        panel.Children.Add(sceneButtons);
        panel.Children.Add(ymmpPanel);
        panel.Children.Add(videoPanel);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = "書き出し",
            Owner = owner,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = (System.Windows.Media.FontFamily)res.FindResource("UiFont"),
        };
        window.SetResourceReference(Window.BackgroundProperty, "PanelBrush");
        window.SetResourceReference(Window.ForegroundProperty, "FgBrush");
        ok.Click += (_, _) =>
        {
            var scriptOnly = formatButtons[ExportFormat.Script].IsChecked == true && fromScript.IsChecked == true;
            if (!scriptOnly && byScene.IsChecked == true && !sceneChecks.Any(x => x.Box.IsChecked == true))
            {
                MessageBox.Show(window, "書き出すシーンを選んでください（カットがあるシーンだけ選べます）。", "書き出し");
                return;
            }
            window.DialogResult = true;
        };
        if (window.ShowDialog() != true) return null;

        var selectedFormat = formatButtons.First(kv => kv.Value.IsChecked == true).Key;
        settings.ExportFormat = selectedFormat.ToString();
        settings.YmmpPerScene = perScene.IsChecked == true;
        settings.YmmpSubtitles = subtitles.IsChecked == true;
        settings.YmmpSubtitleWithoutSpeaker = selectedFormat == ExportFormat.Video ? videoNoSpeaker.IsChecked == true : noSpeaker.IsChecked == true;
        settings.VideoSubtitles = videoSubtitles.IsChecked == true;

        var options = new YmmpExportOptions
        {
            TimelineMode = settings.YmmpPerScene ? YmmpTimelineMode.PerScene : YmmpTimelineMode.Joined,
            IncludeSubtitles = settings.YmmpSubtitles,
            SubtitleWithoutSpeaker = settings.YmmpSubtitleWithoutSpeaker,
            Style = settings.Subtitle.Clone(),
            SpeakerColors = new Dictionary<string, string>(project.SpeakerColors),
        };
        var single = byCut.IsChecked == true && cutScene is not null ? currentCut : null;
        // カットだけのときは、そのカットだけを入れた仮のシーンにする（元のシーンは変えない）
        var scenes = single is not null
            ? [new Scene { Name = cutScene!.Name, Cuts = [single] }]
            : sceneChecks.Where(x => x.Box.IsChecked == true).Select(x => x.Scene).ToList();
        var source = fromScript.IsChecked == true ? ScriptExportSource.CurrentScript : ScriptExportSource.CutOrder;
        return new ExportRequest(selectedFormat, scenes, options, settings.VideoSubtitles, source, withAction.IsChecked == true, single);
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
}
