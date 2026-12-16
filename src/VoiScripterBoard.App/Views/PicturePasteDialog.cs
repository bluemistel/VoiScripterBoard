using System.Windows;
using System.Windows.Controls;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>コピーしたカットの絵を、どう貼り付けるかを選ぶ。</summary>
public static class PicturePasteDialog
{
    public static PicturePasteOptions? Ask(Window owner, CopiedPicture copied, Cut target)
    {
        var src = $"カット {copied.SourceNumber}";
        var hasPicture = !target.Picture.IsEmpty;
        var panel = new StackPanel { Margin = new Thickness(20), Width = 440 };
        panel.Children.Add(new TextBlock
        {
            Text = $"{src} の絵をカット {target.Number} に貼り付けます",
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });

        RadioButton Choice(string label, string description)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.Bold });
            content.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.8 });
            var radio = new RadioButton { Content = content, GroupName = "mode", Margin = new Thickness(0, 0, 0, 10) };
            panel.Children.Add(radio);
            return radio;
        }

        var replace = Choice("そのまま複製する",
            hasPicture ? $"{src} の絵をレイヤーごと複製します。カット {target.Number} の今の絵は置き換わります。"
                       : $"{src} の絵をレイヤーごと複製します。そのまま描き加えられます。");
        var overlay = hasPicture
            ? Choice("今の絵の上に重ねる", $"{src} の絵を1枚のレイヤーにまとめ、今の絵の一番上に足します。")
            : null;
        var underlay = Choice("下絵にする",
            hasPicture ? $"{src} の絵を薄くして、今の絵の一番下に敷きます。"
                       : $"{src} の絵を薄くして敷き、その上に空のレイヤーを用意します。上からなぞって描き直すときに。");

        var opacityRow = new DockPanel { Margin = new Thickness(22, 0, 0, 10) };
        var opacityText = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(opacityText, Dock.Right);
        var opacityLabel = new TextBlock { Text = "不透明度", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(opacityLabel, Dock.Left);
        var opacity = new Slider { Minimum = 0.05, Maximum = 1, SmallChange = 0.05, LargeChange = 0.1, VerticalAlignment = VerticalAlignment.Center };
        opacity.ValueChanged += (_, _) => opacityText.Text = $"{opacity.Value * 100:0}%";
        opacityRow.Children.Add(opacityText);
        opacityRow.Children.Add(opacityLabel);
        opacityRow.Children.Add(opacity);
        panel.Children.Add(opacityRow);

        var direction = new CheckBox
        {
            Content = $"カメラワークと場面転換も {src} と同じにする",
            Margin = new Thickness(0, 4, 0, 16),
            IsEnabled = false,
        };
        panel.Children.Add(direction);

        void Update()
        {
            var isReplace = replace.IsChecked == true;
            opacityRow.IsEnabled = !isReplace;
            direction.IsEnabled = isReplace;
        }
        replace.Checked += (_, _) => Update();
        if (overlay is not null) overlay.Checked += (_, _) => { opacity.Value = 1.0; Update(); };
        underlay.Checked += (_, _) => { opacity.Value = 0.35; Update(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "貼り付け", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Style = (Style)Application.Current.FindResource("PrimaryButton") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = "絵の貼り付け",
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
        ok.Click += (_, _) => window.DialogResult = true;

        opacity.Value = 0.35;
        replace.IsChecked = true;
        Update();
        if (window.ShowDialog() != true) return null;

        var mode = replace.IsChecked == true ? PicturePasteMode.Replace
            : overlay?.IsChecked == true ? PicturePasteMode.Overlay
            : PicturePasteMode.Underlay;
        return new PicturePasteOptions(mode, opacity.Value, direction.IsChecked == true);
    }
}
