using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace VoiScripterBoard.App.Views;

public readonly record struct CanvasSizeResult(int Width, int Height, double AnchorX, double AnchorY);

/// <summary>
/// キャンバスサイズの変更。横長・縦長にするとパン用の絵になる。
/// 元の絵をどこに寄せるか（アンカー）を3×3で選ぶ。
/// </summary>
public static class CanvasSizeDialog
{
    private static readonly (string Label, int W, int H)[] Presets =
    [
        ("16:9（1920×1080）", 1920, 1080),
        ("横パン 2画面分（3840×1080）", 3840, 1080),
        ("横パン 1.5画面分（2880×1080）", 2880, 1080),
        ("縦パン 2画面分（1920×2160）", 1920, 2160),
        ("ズーム用 1.5倍（2880×1620）", 2880, 1620),
    ];

    public static CanvasSizeResult? Show(Window owner, int currentWidth, int currentHeight)
    {
        var width = new TextBox { Text = currentWidth.ToString(), Width = 90 };
        var height = new TextBox { Text = currentHeight.ToString(), Width = 90 };

        var presetPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 12), MaxWidth = 460 };
        foreach (var (label, w, h) in Presets)
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6), Style = (Style)Application.Current.FindResource("SmallButton") };
            b.Click += (_, _) => { width.Text = w.ToString(); height.Text = h.ToString(); };
            presetPanel.Children.Add(b);
        }

        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        sizeRow.Children.Add(new TextBlock { Text = "幅", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        sizeRow.Children.Add(width);
        sizeRow.Children.Add(new TextBlock { Text = "高さ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 6, 0) });
        sizeRow.Children.Add(height);
        sizeRow.Children.Add(new TextBlock { Text = "px", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });

        // アンカー 3×3
        var anchorGrid = new UniformGrid { Rows = 3, Columns = 3, Width = 108, Height = 108, HorizontalAlignment = HorizontalAlignment.Left };
        double ax = 0.5, ay = 0.5;
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var x = col / 2.0;
                var y = row / 2.0;
                var rb = new RadioButton
                {
                    GroupName = "anchor",
                    IsChecked = row == 1 && col == 1,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                rb.Checked += (_, _) => { ax = x; ay = y; };
                anchorGrid.Children.Add(rb);
            }
        }

        var ok = new Button { Content = "変更", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Style = (Style)Application.Current.FindResource("PrimaryButton") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "よく使うサイズ", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(presetPanel);
        panel.Children.Add(sizeRow);
        panel.Children.Add(new TextBlock { Text = "元の絵を寄せる位置", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(anchorGrid);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = "キャンバスサイズ",
            Owner = owner,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("UiFont"),
        };
        window.SetResourceReference(Window.BackgroundProperty, "PanelBrush");
        window.SetResourceReference(Window.ForegroundProperty, "FgBrush");
        ok.Click += (_, _) =>
        {
            if (int.TryParse(width.Text, out var w) && int.TryParse(height.Text, out var h) && w is >= 16 and <= 16384 && h is >= 16 and <= 16384)
                window.DialogResult = true;
            else
                MessageBox.Show(window, "幅と高さは 16〜16384 の数で入力してください。", "キャンバスサイズ");
        };
        if (window.ShowDialog() != true) return null;
        return new CanvasSizeResult(int.Parse(width.Text), int.Parse(height.Text), ax, ay);
    }
}
