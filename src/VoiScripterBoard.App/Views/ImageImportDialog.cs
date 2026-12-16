using System.Windows;
using System.Windows.Controls;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>すでに絵があるカットに画像を取り込むとき、置き換えるか重ねるかを聞く。</summary>
public static class ImageImportDialog
{
    public static ImageImportMode? Ask(Window owner, Cut cut)
    {
        ImageImportMode? result = null;
        Window? window = null;

        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = 440 };
        panel.Children.Add(new TextBlock
        {
            Text = $"カット {cut.Number} にはもう絵があります。取り込む画像をどうしますか？",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 12),
        });

        Button Choice(string label, string description, ImageImportMode? mode, bool primary = false)
        {
            var content = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
            content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.Bold });
            var desc = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.85 };
            content.Children.Add(desc);
            var button = new Button
            {
                Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8),
                IsDefault = primary,
            };
            if (primary) button.Style = (Style)Application.Current.FindResource("PrimaryButton");
            button.Click += (_, _) =>
            {
                result = mode;
                window!.DialogResult = true;
            };
            return button;
        }

        panel.Children.Add(Choice("置き換える", "今の絵を消して、画像を新しい絵にします。キャンバスの大きさは画像に合わせます。",
            ImageImportMode.Replace, primary: true));
        panel.Children.Add(Choice("レイヤーとして重ねる", "今の絵の一番上に画像のレイヤーを足します。キャンバスの大きさは変えません。",
            ImageImportMode.AddLayer));
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(cancel);

        window = new Window
        {
            Title = "画像の取り込み",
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
        return window.ShowDialog() == true ? result : null;
    }
}
