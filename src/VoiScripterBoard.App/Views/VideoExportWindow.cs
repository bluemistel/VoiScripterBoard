using System.IO;
using System.Windows;
using System.Windows.Controls;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>動画書き出しの進み具合を出し、中止できるようにする。描画は別の STA スレッドで行う。</summary>
public static class VideoExportWindow
{
    /// <summary>書き出しが終われば true。中止や失敗なら false（失敗はここで知らせる）。</summary>
    public static bool Run(Window owner, PlaybackPlan plan, ProjectVideoSettings video, StoryboardExporter exporter,
        SubtitleStyle? subtitles, IReadOnlyDictionary<string, string>? speakerColors, string ffmpeg, string output)
    {
        var res = Application.Current;
        var total = VideoExporter.TotalFrames(plan, Math.Max(1, video.Fps));
        var bar = new ProgressBar { Height = 10, Minimum = 0, Maximum = total, Margin = new Thickness(0, 10, 0, 6) };
        var label = new TextBlock { Text = "準備しています…" };
        var detail = new TextBlock { Text = Path.GetFileName(output), Style = (Style)res.FindResource("SubText"), FontSize = 11 };
        var cancelButton = new Button { Content = "中止", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var panel = new StackPanel { Margin = new Thickness(20), Width = 420, Children = { label, bar, detail, cancelButton } };

        var window = new Window
        {
            Title = "動画を書き出しています",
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

        using var cts = new CancellationTokenSource();
        Exception? error = null;
        var finished = false;
        var started = DateTime.Now;

        var progress = new Progress<VideoProgress>(p =>
        {
            bar.Value = p.Frame;
            var elapsed = DateTime.Now - started;
            var remain = p.Frame > 0 ? TimeSpan.FromTicks(elapsed.Ticks * (p.TotalFrames - p.Frame) / p.Frame) : TimeSpan.Zero;
            label.Text = $"{p.Frame} / {p.TotalFrames} フレーム（残り 約{(int)remain.TotalMinutes}分{remain.Seconds:00}秒）";
        });

        var thread = new Thread(() =>
        {
            try
            {
                VideoExporter.Export(plan, video, exporter.LoadCanvasImage, subtitles, speakerColors, ffmpeg, output, progress, cts.Token);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                window.Dispatcher.BeginInvoke(() =>
                {
                    finished = true;
                    window.Close();
                });
            }
        }) { IsBackground = true, Name = "VideoExport" };
        thread.SetApartmentState(ApartmentState.STA);

        cancelButton.Click += (_, _) =>
        {
            cts.Cancel();
            cancelButton.IsEnabled = false;
            label.Text = "中止しています…";
        };
        window.Closing += (_, e) =>
        {
            if (finished) return;
            e.Cancel = true; // 書き出し中は閉じずに中止を待つ
            cts.Cancel();
            cancelButton.IsEnabled = false;
        };
        window.Loaded += (_, _) => thread.Start();
        window.ShowDialog();

        if (error is OperationCanceledException) return false;
        if (error is not null)
        {
            MessageBox.Show(owner, error.Message, "動画を書き出せませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        return true;
    }
}
