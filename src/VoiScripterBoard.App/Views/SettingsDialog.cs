using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 設定（アプリ全体）: 全般（カットの長さ・字幕・表示）・更新履歴・バグ報告のタブ。
/// 字幕の見本をその場で描き直す。OK で設定を書き換えたら true。
/// </summary>
public static class SettingsDialog
{
    private static readonly ProjectVideoSettings PreviewVideo = new() { Width = 1920, Height = 1080 };

    /// <param name="resetGaps">「カットごとの余韻を設定にそろえる」を押したとき。そろえたカットの数を返す。</param>
    public static bool Show(Window owner, AppSettings settings, IReadOnlyDictionary<string, string> speakerColors,
        int gapOverrideCount, Func<int> resetGaps) =>
        Create(owner, settings, speakerColors, gapOverrideCount, resetGaps).ShowDialog() == true;

    /// <summary>設定のウィンドウを作る（表示はしない）。OK で設定を書き換えて DialogResult を true にする。</summary>
    public static Window Create(Window? owner, AppSettings settings, IReadOnlyDictionary<string, string> speakerColors,
        int gapOverrideCount, Func<int> resetGaps)
    {
        var res = Application.Current;
        var style = settings.Subtitle.Clone();

        // ----- 長さ -----
        var wait = NumberBox(settings.LineWaitMs / 1000.0, "0.0#");
        var gap = NumberBox(settings.DefaultSilenceGapMs / 1000.0, "0.0#");
        var resetButton = new Button
        {
            Content = "カットごとに変えた余韻をこの値にそろえる",
            ToolTip = $"余韻を個別に変えたカット: {gapOverrideCount}",
            Style = (Style)res.FindResource("SmallButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
            IsEnabled = gapOverrideCount > 0,
        };
        resetButton.Click += (_, _) =>
        {
            var n = resetGaps();
            resetButton.Content = $"{n} カットの余韻をそろえました";
            resetButton.IsEnabled = false;
        };

        // ----- 字幕 -----
        var fonts = new ComboBox { IsEditable = true, Width = 260, Text = style.FontFamily, ItemsSource = FontNames() };
        var size = NumberBox(style.FontSize, "0.#");
        var textColor = ColorRow(style.TextColor, out var textColorBox);
        var outlineColor = ColorRow(style.OutlineColor, out var outlineColorBox);
        var fromSpeaker = new CheckBox
        {
            Content = "縁取りを話者の色にする",
            ToolTip = "台本の話者の色を使います。色のない話者は上の縁取りの色になります",
            IsChecked = style.OutlineFromSpeaker,
            Margin = new Thickness(0, 6, 0, 0),
        };
        var outlineWidth = NumberBox(style.OutlineWidth, "0.#");
        outlineWidth.ToolTip = "プレビューと動画で使います。YMM4 では使われません";
        var bottom = NumberBox(style.BottomOffset, "0.#");
        bottom.ToolTip = "画面の下端から字幕の中心まで";
        gap.ToolTip = "台詞（音声）ごとのあとに入れる無音";

        var preview = new Image { Width = 480, Height = 270, Stretch = Stretch.Uniform };
        var sampleSpeaker = speakerColors.Keys.FirstOrDefault();
        var sampleText = sampleSpeaker is null ? "字幕の見本です" : $"{sampleSpeaker}の字幕の見本です";

        void Refresh()
        {
            if (!ReadStyle(style)) return;
            preview.Source = RenderPreview(style, sampleText, sampleSpeaker, speakerColors);
        }
        bool ReadStyle(SubtitleStyle s)
        {
            s.FontFamily = string.IsNullOrWhiteSpace(fonts.Text) ? SubtitleStyle.DefaultFont : fonts.Text.Trim();
            if (TryNumber(size, out var v) && v > 0) s.FontSize = v;
            if (SubtitleStyle.TryParseColor(textColorBox.Text, out _, out _, out _, out _)) s.TextColor = Normalize(textColorBox.Text);
            if (SubtitleStyle.TryParseColor(outlineColorBox.Text, out _, out _, out _, out _)) s.OutlineColor = Normalize(outlineColorBox.Text);
            s.OutlineFromSpeaker = fromSpeaker.IsChecked == true;
            if (TryNumber(outlineWidth, out v) && v >= 0) s.OutlineWidth = v;
            if (TryNumber(bottom, out v)) s.BottomOffset = v;
            return true;
        }
        foreach (var box in new[] { size, textColorBox, outlineColorBox, outlineWidth, bottom }) box.TextChanged += (_, _) => Refresh();
        fonts.SelectionChanged += (_, _) => preview.Dispatcher.BeginInvoke(Refresh);
        fonts.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Refresh()));
        fromSpeaker.Checked += (_, _) => Refresh();
        fromSpeaker.Unchecked += (_, _) => Refresh();

        var resetStyle = new Button { Content = "字幕を最初の見た目に戻す", Style = (Style)res.FindResource("SmallButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        resetStyle.Click += (_, _) =>
        {
            var d = new SubtitleStyle();
            fonts.Text = d.FontFamily;
            size.Text = d.FontSize.ToString("0.#", CultureInfo.InvariantCulture);
            textColorBox.Text = d.TextColor;
            outlineColorBox.Text = d.OutlineColor;
            fromSpeaker.IsChecked = d.OutlineFromSpeaker;
            outlineWidth.Text = d.OutlineWidth.ToString("0.#", CultureInfo.InvariantCulture);
            bottom.Text = d.BottomOffset.ToString("0.#", CultureInfo.InvariantCulture);
        };

        // ----- 表示（ライト／ダーク。選んだらすぐ切り替え、キャンセルで戻す） -----
        var originalTheme = settings.Theme;
        var light = new RadioButton { Content = "ライト", GroupName = "Theme", IsChecked = !App.IsDark, Margin = new Thickness(0, 0, 18, 0) };
        var dark = new RadioButton { Content = "ダーク", GroupName = "Theme", IsChecked = App.IsDark };
        light.Checked += (_, _) => App.SetTheme("Light");
        dark.Checked += (_, _) => App.SetTheme("Dark");
        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { light, dark } };
        var startScreen = new CheckBox { Content = "起動時にスタート画面を表示する", IsChecked = settings.ShowStartScreen, Margin = new Thickness(0, 6, 0, 0) };

        // ----- 全般タブ -----
        var left = new StackPanel { Width = 470, Margin = new Thickness(0, 0, 24, 0) };
        left.Children.Add(Heading("カットの長さ"));
        left.Children.Add(Note("音声のある台詞は「音声の長さ＋余韻」、ない台詞は「待ち時間」で、その合計がカットの長さになります。"));
        left.Children.Add(Row("1台詞あたりの待ち時間", wait, "秒"));
        left.Children.Add(Row("台詞ごとの余韻", gap, "秒"));
        left.Children.Add(resetButton);

        left.Children.Add(Heading("字幕", top: 22));
        left.Children.Add(Note("プレビュー・動画・YMM4 に使います。大きさと位置は 1920×1080 のときの px です。"));
        left.Children.Add(Row("フォント", fonts, ""));
        left.Children.Add(Row("文字の大きさ", size, "px"));
        left.Children.Add(Row("文字の色", textColor, ""));
        left.Children.Add(Row("縁取りの色", outlineColor, ""));
        left.Children.Add(fromSpeaker);
        left.Children.Add(Row("縁取りの太さ", outlineWidth, "px"));
        left.Children.Add(Row("下からの位置", bottom, "px"));
        left.Children.Add(resetStyle);

        var right = new StackPanel();
        right.Children.Add(Heading("見本"));
        right.Children.Add(new Border { Child = preview, CornerRadius = new CornerRadius(6), ClipToBounds = true });
        right.Children.Add(Heading("表示", top: 22));
        right.Children.Add(themeRow);
        right.Children.Add(Heading("起動", top: 22));
        right.Children.Add(startScreen);

        var general = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } },
        };

        // ----- タブ -----
        var pages = new (string Name, FrameworkElement Page)[]
        {
            ("全般", general),
            ("更新履歴", ChangelogPage()),
            ("バグ報告", BugReportPage()),
        };
        var tabs = new ListBox { Style = (Style)res.FindResource("ScriptTabList"), ItemsSource = pages.Select(p => p.Name).ToList(), SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 0) };
        var tabLine = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 16) };
        tabLine.SetResourceReference(Border.BackgroundProperty, "HairlineBrush");
        var host = new ContentControl { Content = general, Focusable = false };
        tabs.SelectionChanged += (_, _) => host.Content = pages[Math.Max(0, tabs.SelectedIndex)].Page;

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Style = (Style)res.FindResource("PrimaryButton") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } };

        var panel = new DockPanel { Margin = new Thickness(22, 14, 22, 18) };
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(tabLine, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(tabs);
        panel.Children.Add(tabLine);
        panel.Children.Add(buttons);
        panel.Children.Add(host);

        // 大きさは固定（タブを切り替えても伸び縮みしない）
        var window = new Window
        {
            Title = "設定",
            Owner = owner,
            Content = panel,
            Width = 1040,
            Height = 720,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = (FontFamily)res.FindResource("UiFont"),
        };
        window.Closed += (_, _) =>
        {
            if (window.DialogResult != true && settings.Theme != originalTheme) App.SetTheme(originalTheme);
        };
        window.SetResourceReference(Window.BackgroundProperty, "PanelBrush");
        window.SetResourceReference(Window.ForegroundProperty, "FgBrush");
        window.Loaded += (_, _) => Refresh();

        ok.Click += (_, _) =>
        {
            if (!TryNumber(wait, out var w) || w < 0 || w > 60 || !TryNumber(gap, out var g) || g < 0 || g > 10)
            {
                MessageBox.Show(window, "待ち時間は 0〜60 秒、余韻は 0〜10 秒で入力してください。", "設定");
                return;
            }
            if (!SubtitleStyle.TryParseColor(textColorBox.Text, out _, out _, out _, out _) || !SubtitleStyle.TryParseColor(outlineColorBox.Text, out _, out _, out _, out _))
            {
                MessageBox.Show(window, "色は #RRGGBB の形で入力してください（例: #FFFFFF）。", "設定");
                return;
            }
            ReadStyle(style);
            settings.LineWaitMs = (int)Math.Round(w * 1000);
            settings.DefaultSilenceGapMs = (int)Math.Round(g * 1000);
            settings.Subtitle = style;
            settings.ShowStartScreen = startScreen.IsChecked == true;
            window.DialogResult = true;
        };
        return window;
    }

    // ===================== 更新履歴・バグ報告 =====================

    public const string BugReportUrl = "https://ionian-gallimimus-e47.notion.site/32b8c5bf8aa481978f37e470a25e1e01";

    private static FrameworkElement ChangelogPage()
    {
        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        foreach (var entry in Changelog.Entries)
        {
            var head = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 14.5, Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 20, 0, 6) };
            head.Inlines.Add(new System.Windows.Documents.Run(entry.Version));
            var date = new System.Windows.Documents.Run("  " + entry.Date) { FontWeight = FontWeights.Normal, FontSize = 12 };
            date.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "FgSubBrush");
            head.Inlines.Add(date);
            list.Children.Add(head);
            AddItems(list, entry.Items, 0);
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list };
    }

    private static void AddItems(Panel target, IEnumerable<ChangeItem> items, int depth)
    {
        foreach (var item in items)
        {
            var row = new DockPanel { Margin = new Thickness(depth * 18, 2, 0, 2) };
            var bullet = new TextBlock { Text = depth == 0 ? "•" : "◦", Width = 14 };
            bullet.SetResourceReference(TextBlock.ForegroundProperty, "FgSubBrush");
            DockPanel.SetDock(bullet, Dock.Left);
            row.Children.Add(bullet);
            var text = new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            if (depth > 0) text.SetResourceReference(TextBlock.ForegroundProperty, "FgSubBrush");
            row.Children.Add(text);
            target.Children.Add(row);
            if (item.Children is { Count: > 0 } children) AddItems(target, children, depth + 1);
        }
    }

    private static FrameworkElement BugReportPage()
    {
        var panel = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(Heading("バグ報告"));
        foreach (var text in new[]
                 {
                     "不具合の内容を以下のフォームから記載して送信してください。\n不具合の内容は確認でき次第修正いたしますが、すぐに修正されるわけではありません。",
                     "可能な限り「何をしたら発生するか」「必ず発生するか」「アプリの版」「表示されたエラー情報」など情報を頂けると助かります。",
                     "ご報告いただいた後に個別に連絡を差し上げることは難しいためご了承ください。",
                 })
        {
            var t = Note(text);
            t.FontSize = 13;
            t.LineHeight = 22;
            t.Margin = new Thickness(0, 6, 0, 8);
            panel.Children.Add(t);
        }
        var version = Note($"この版: {AppVersion}");
        panel.Children.Add(version);
        var open = new Button { Content = "バグ報告フォーム", Style = (Style)Application.Current.FindResource("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), ToolTip = BugReportUrl };
        open.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(BugReportUrl) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(open), $"ブラウザを開けませんでした。\n{BugReportUrl}", "バグ報告");
            }
        };
        panel.Children.Add(open);
        return panel;
    }

    public static string AppVersion =>
        typeof(SettingsDialog).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0]
        ?? typeof(SettingsDialog).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>字幕の見本を 1920×1080 で描いて縮小する。</summary>
    public static BitmapSource RenderPreview(SubtitleStyle style, string text, string? speaker, IReadOnlyDictionary<string, string> speakerColors)
    {
        var typeface = new Typeface(new FontFamily(style.FontFamily), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var (geometry, fill, stroke) = FrameRenderer.BuildSubtitle(text, style, typeface, PreviewVideo, style.OutlineFor(speaker, speakerColors));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(0.25, 0.25));
            // 絵コンテの紙（白）と、絵がある感じの灰色の帯
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, PreviewVideo.Width, PreviewVideo.Height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xD8, 0xD4, 0xCE)), null, new Rect(0, 640, PreviewVideo.Width, 440));
            if (stroke is not null) dc.DrawGeometry(null, stroke, geometry);
            dc.DrawGeometry(fill, null, geometry);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(480, 270, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>インストールされているフォント（日本語名があれば日本語名）。</summary>
    private static List<string> FontNames()
    {
        var ja = XmlLanguage.GetLanguage("ja-jp");
        return Fonts.SystemFontFamilies
            .Select(f => f.FamilyNames.TryGetValue(ja, out var n) ? n : f.Source)
            .Distinct()
            .OrderBy(n => n, StringComparer.CurrentCulture)
            .ToList();
    }

    private static string Normalize(string color)
    {
        SubtitleStyle.TryParseColor(color, out var a, out var r, out var g, out var b);
        return a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{a:X2}{r:X2}{g:X2}{b:X2}";
    }

    private static TextBox NumberBox(double value, string format) =>
        new() { Text = value.ToString(format, CultureInfo.InvariantCulture), Width = 70, TextAlignment = TextAlignment.Right };

    private static bool TryNumber(TextBox box, out double value) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>色の入力欄と、その色の見本。</summary>
    private static FrameworkElement ColorRow(string color, out TextBox box)
    {
        var text = new TextBox { Text = color, Width = 90 };
        var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), Margin = new Thickness(8, 0, 0, 0), BorderThickness = new Thickness(1) };
        swatch.SetResourceReference(Border.BorderBrushProperty, "ButtonBorderBrush");
        void Update()
        {
            swatch.Background = SubtitleStyle.TryParseColor(text.Text, out var a, out var r, out var g, out var b)
                ? new SolidColorBrush(Color.FromArgb(a, r, g, b))
                : Brushes.Transparent;
        }
        text.TextChanged += (_, _) => Update();
        Update();
        box = text;
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { text, swatch } };
    }

    private static FrameworkElement Row(string label, FrameworkElement input, string unit)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var l = new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(l, Dock.Left);
        row.Children.Add(l);
        input.VerticalAlignment = VerticalAlignment.Center;
        var inner = new StackPanel { Orientation = Orientation.Horizontal, Children = { input } };
        if (unit.Length > 0)
        {
            var u = new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
            u.SetResourceReference(TextBlock.ForegroundProperty, "FgSubBrush");
            inner.Children.Add(u);
        }
        row.Children.Add(inner);
        return row;
    }

    private static TextBlock Heading(string text, double top = 0) =>
        new() { Text = text, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, top, 0, 4) };

    private static TextBlock Note(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgSubBrush");
        return t;
    }
}
