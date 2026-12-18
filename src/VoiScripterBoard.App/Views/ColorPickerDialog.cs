using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using VoiScripterBoard.App.Services;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 色を選ぶダイアログ。彩度・明度の面と色相のバーで選ぶか、RGB・#RRGGBB を入力する。
/// スポイトで画面上の色を拾える。OK で選んだ色、キャンセルで null を返す。
/// </summary>
public static class ColorPickerDialog
{
    private const double AreaWidth = 280;
    private const double AreaHeight = 160;

    public static Color? Show(Window owner, Color initial, string title = "色を選ぶ")
    {
        var window = Create(owner, initial, title, out var result);
        return window.ShowDialog() == true ? result() : null;
    }

    /// <summary>ダイアログを作る（表示はしない）。result は今選んでいる色を返す。</summary>
    public static Window Create(Window? owner, Color initial, string title, out Func<Color> result)
    {
        var res = Application.Current;
        var (h, s, v) = ToHsv(initial);
        var updating = false;

        // ----- 彩度（左→右）・明度（上→下）の面 -----
        var hueFill = new SolidColorBrush(FromHsv(h, 1, 1));
        var area = new Grid { Width = AreaWidth, Height = AreaHeight, Cursor = Cursors.Cross, Background = Brushes.Transparent };
        area.Children.Add(new Rectangle { Fill = hueFill });
        area.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        area.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        var marker = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
        var markerOuter = new Ellipse { Width = 16, Height = 16, Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), StrokeThickness = 1, IsHitTestVisible = false };
        var markerLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        markerLayer.Children.Add(markerOuter);
        markerLayer.Children.Add(marker);
        // 角を丸めて切り抜く。印は端からはみ出しても見えるよう、切り抜きの外に重ねる
        var areaFrame = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        areaFrame.Children.Add(new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = area });
        areaFrame.Children.Add(markerLayer);

        // ----- 色相のバー -----
        var hueBar = new Border
        {
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = HueGradient(),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var hueThumb = new Ellipse { Width = 18, Height = 18, Stroke = Brushes.White, StrokeThickness = 3, IsHitTestVisible = false };
        hueThumb.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.5 };
        var hueThumbLayer = new Canvas { IsHitTestVisible = false };
        hueThumbLayer.Children.Add(hueThumb);
        var hueHost = new Grid { Height = 22, Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(9, 0, 9, 0) };
        hueHost.Children.Add(hueBar);
        hueHost.Children.Add(hueThumbLayer);

        // ----- スポイト・今の色・RGB -----
        var dropper = new Button
        {
            Style = (Style)res.FindResource("IconButton"),
            Content = "",
            ToolTip = "スポイト（画面上の色を拾う）\nクリックした所の色になります。Esc か右クリックでやめる",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-6, 0, 4, 0),
        };
        var swatch = new Ellipse { Width = 34, Height = 34, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        swatch.SetResourceReference(Shape.StrokeProperty, "ButtonBorderBrush");
        var topRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(dropper, Dock.Left);
        DockPanel.SetDock(swatch, Dock.Left);
        topRow.Children.Add(dropper);
        topRow.Children.Add(swatch);
        topRow.Children.Add(hueHost);

        TextBox NumberBox() => new() { TextAlignment = TextAlignment.Center, MaxLength = 3 };
        var rBox = NumberBox();
        var gBox = NumberBox();
        var bBox = NumberBox();
        var hexBox = new TextBox { TextAlignment = TextAlignment.Center, MaxLength = 7, ToolTip = "#RRGGBB" };
        var inputs = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        var column = 0;
        void Labeled(TextBox box, string label, double width)
        {
            var text = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), FontSize = 11.5 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "FgSubBrush");
            var cell = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0), Children = { box, text } };
            inputs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            Grid.SetColumn(cell, column++);
            inputs.Children.Add(cell);
        }
        Labeled(rBox, "R", 1);
        Labeled(gBox, "G", 1);
        Labeled(bBox, "B", 1);
        Labeled(hexBox, "16進数", 1.4);

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Style = (Style)res.FindResource("PrimaryButton") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { ok, cancel } };

        var panel = new StackPanel { Margin = new Thickness(20), Width = AreaWidth, Children = { areaFrame, topRow, inputs, buttons } };
        var window = new Window
        {
            Title = title,
            Owner = owner,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = (FontFamily)res.FindResource("UiFont"),
        };
        window.SetResourceReference(Window.BackgroundProperty, "PanelBrush");
        window.SetResourceReference(Window.ForegroundProperty, "FgBrush");

        Color Current() => FromHsv(h, s, v);

        // 面・バー・見本・入力欄を今の色にそろえる。except の欄は打っている途中なので書き換えない
        void Sync(TextBox? except = null)
        {
            updating = true;
            var c = Current();
            hueFill.Color = FromHsv(h, 1, 1);
            Canvas.SetLeft(marker, s * AreaWidth - 7);
            Canvas.SetTop(marker, (1 - v) * AreaHeight - 7);
            Canvas.SetLeft(markerOuter, s * AreaWidth - 8);
            Canvas.SetTop(markerOuter, (1 - v) * AreaHeight - 8);
            var barWidth = AreaWidth - 34 - 10 - 34 - 18;   // スポイト・見本・余白を除いた幅（Loaded 前でも位置が決まるように）
            if (hueHost.ActualWidth > 0) barWidth = hueHost.ActualWidth;
            Canvas.SetLeft(hueThumb, h / 360 * barWidth - 9);
            Canvas.SetTop(hueThumb, 2);
            hueThumb.Fill = new SolidColorBrush(FromHsv(h, 1, 1));
            swatch.Fill = new SolidColorBrush(c);
            if (except != rBox) rBox.Text = c.R.ToString(CultureInfo.InvariantCulture);
            if (except != gBox) gBox.Text = c.G.ToString(CultureInfo.InvariantCulture);
            if (except != bBox) bBox.Text = c.B.ToString(CultureInfo.InvariantCulture);
            if (except != hexBox) hexBox.Text = Hex(c);
            updating = false;
        }

        void SetColor(Color c, TextBox? except = null)
        {
            var (nh, ns, nv) = ToHsv(c);
            // 無彩色のときは色相を変えない（バーが左端に飛ばないように）
            if (ns > 0 && nv > 0) h = nh;
            s = ns;
            v = nv;
            Sync(except);
        }

        // ----- マウスで選ぶ -----
        void PickArea(Point p)
        {
            s = Math.Clamp(p.X / AreaWidth, 0, 1);
            v = 1 - Math.Clamp(p.Y / AreaHeight, 0, 1);
            Sync();
        }
        area.MouseLeftButtonDown += (_, e) => { area.CaptureMouse(); PickArea(e.GetPosition(area)); e.Handled = true; };
        area.MouseMove += (_, e) => { if (area.IsMouseCaptured) PickArea(e.GetPosition(area)); };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();

        void PickHue(Point p)
        {
            var w = Math.Max(1, hueHost.ActualWidth);
            h = Math.Clamp(p.X / w, 0, 1) * 360;
            if (h >= 360) h = 359.999;
            Sync();
        }
        hueHost.MouseLeftButtonDown += (_, e) => { hueHost.CaptureMouse(); PickHue(e.GetPosition(hueHost)); e.Handled = true; };
        hueHost.MouseMove += (_, e) => { if (hueHost.IsMouseCaptured) PickHue(e.GetPosition(hueHost)); };
        hueHost.MouseLeftButtonUp += (_, _) => hueHost.ReleaseMouseCapture();
        hueHost.SizeChanged += (_, _) => Sync();

        // ----- 入力欄 -----
        foreach (var box in new[] { rBox, gBox, bBox })
        {
            var target = box;
            target.TextChanged += (_, _) =>
            {
                if (updating) return;
                if (!TryByte(rBox.Text, out var r) || !TryByte(gBox.Text, out var g) || !TryByte(bBox.Text, out var b)) return;
                SetColor(Color.FromRgb(r, g, b), except: target);
            };
            target.LostFocus += (_, _) => Sync();
            target.GotKeyboardFocus += (_, _) => target.SelectAll();
        }
        hexBox.TextChanged += (_, _) =>
        {
            if (updating) return;
            var text = hexBox.Text.Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            if (text.Length == 7 && SpeakerPalette.TryParse(text, out var c)) SetColor(Color.FromRgb(c.R, c.G, c.B), except: hexBox);
        };
        hexBox.LostFocus += (_, _) => Sync();

        // ----- スポイト -----
        dropper.Click += (_, _) =>
        {
            var before = Current();
            var picked = ScreenColorPicker.Pick(window, preview => swatch.Fill = new SolidColorBrush(preview));
            if (picked is { } c) SetColor(c);
            else SetColor(before);
        };

        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => Sync();
        Sync();
        result = Current;
        return window;
    }

    private static bool TryByte(string text, out byte value) =>
        byte.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static LinearGradientBrush HueGradient()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) brush.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6.0));
        brush.Freeze();
        return brush;
    }

    /// <summary>色相 0〜360、彩度・明度 0〜1 から色を作る。</summary>
    public static Color FromHsv(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte B(double d) => (byte)Math.Clamp(Math.Round(d * 255), 0, 255);
        return Color.FromRgb(B(r + m), B(g + m), B(b + m));
    }

    public static (double H, double S, double V) ToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }
}
