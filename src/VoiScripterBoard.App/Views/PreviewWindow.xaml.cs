using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 絵コンテを音声付きで再生する（カメラワーク・場面転換・字幕を含む）。
/// 時刻はストップウォッチで進め、音声は同じ位置から鳴らす。
/// </summary>
public partial class PreviewWindow : Window
{
    private readonly StoryboardProject _project;
    private readonly Func<Cut, BitmapSource?> _loadCanvas;
    private readonly Dictionary<Cut, BitmapSource?> _images = [];

    private PlaybackPlan _plan = PlaybackPlan.Build([]);
    private double _positionMs;
    private readonly Stopwatch _clock = new();
    private double _clockBaseMs;
    private bool _playing;
    private bool _seeking;
    private bool _updatingSlider;
    private WaveOutEvent? _output;
    private AudioMixer? _mixer;

    public PreviewWindow(StoryboardProject project, Scene? scene, Cut? startCut, Func<Cut, BitmapSource?> loadCanvas)
    {
        InitializeComponent();
        _project = project;
        _loadCanvas = loadCanvas;
        View.Video = project.Video;

        SceneBox.Items.Add(new ComboBoxItem { Content = "すべてのシーン", Tag = null });
        foreach (var s in project.Scenes.Where(s => s.Cuts.Count > 0))
            SceneBox.Items.Add(new ComboBoxItem { Content = s.Name, Tag = s });
        SceneBox.SelectedItem = SceneBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == scene) ?? SceneBox.Items[0];

        if (startCut is not null) Seek(_plan.StartOf(startCut));
        Closed += (_, _) => Stop();
    }

    // 絵は一度だけ読み、範囲や字幕を切り替えても使い回す
    private BitmapSource? Image(Cut cut)
    {
        if (!_images.TryGetValue(cut, out var img)) _images[cut] = img = _loadCanvas(cut);
        return img;
    }

    private void Rebuild()
    {
        var scene = (SceneBox.SelectedItem as ComboBoxItem)?.Tag as Scene;
        var cuts = scene is null ? _project.AllCuts() : scene.Cuts;
        _plan = PlaybackPlan.Build(cuts, new SubtitleOptions { Enabled = SubtitleCheck.IsChecked == true, WithoutSpeaker = App.Settings.YmmpSubtitleWithoutSpeaker });
        View.Renderer = new FrameRenderer(_plan, _project.Video, Image, SubtitleCheck.IsChecked == true ? App.Settings.Subtitle : null, _project.SpeakerColors);
        _updatingSlider = true;
        SeekSlider.Maximum = Math.Max(1, _plan.TotalMs);
        _updatingSlider = false;
    }

    private void SceneBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var playing = _playing;
        Stop();
        Rebuild();
        Seek(0);
        if (playing) Play();
    }

    private void Subtitle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var playing = _playing;
        var at = _positionMs;
        Stop();
        Rebuild();
        Seek(at);
        if (playing) Play();
    }

    // ===================== 再生 =====================

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_playing) Stop();
        else Play();
    }

    private void Play()
    {
        if (_plan.Cuts.Count == 0) return;
        if (_positionMs >= _plan.TotalMs - 1) Seek(0);
        _playing = true;
        PlayButton.Content = "❚❚ 一時停止";

        _mixer = new AudioMixer(_plan, _positionMs);
        if (_mixer.Output is not null)
        {
            try
            {
                _output = new WaveOutEvent { DesiredLatency = 120 };
                _output.Init(_mixer.Output);
                _output.Play();
            }
            catch (NAudio.MmException)
            {
                _output?.Dispose();
                _output = null; // 音が出せなくても絵は動かす
            }
        }
        _clockBaseMs = _positionMs;
        _clock.Restart();
        CompositionTarget.Rendering += OnRendering;
    }

    private void Stop()
    {
        if (_playing)
        {
            CompositionTarget.Rendering -= OnRendering;
            _playing = false;
            PlayButton.Content = "▶ 再生";
        }
        _output?.Stop();
        _output?.Dispose();
        _output = null;
        _mixer?.Dispose();
        _mixer = null;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var ms = _clockBaseMs + _clock.Elapsed.TotalMilliseconds;
        if (ms >= _plan.TotalMs)
        {
            Stop();
            ShowAt(_plan.TotalMs);
            return;
        }
        ShowAt(ms);
    }

    private void Seek(double ms)
    {
        var playing = _playing;
        if (playing) Stop();
        ShowAt(Math.Clamp(ms, 0, _plan.TotalMs));
        if (playing) Play();
    }

    private void ShowAt(double ms)
    {
        _positionMs = ms;
        View.TimeMs = ms;
        if (!_seeking)
        {
            _updatingSlider = true;
            SeekSlider.Value = ms;
            _updatingSlider = false;
        }
        TimeText.Text = $"{CutTiming.Format((long)ms)} / {CutTiming.Format(_plan.TotalMs)}";
        var i = _plan.IndexAt(ms);
        if (i >= 0)
        {
            var cut = _plan.Cuts[i].Cut;
            var scene = _project.Scenes.FirstOrDefault(s => s.Cuts.Contains(cut));
            CutLabel.Text = $"C{cut.Number}　{scene?.Name}";
        }
        else
        {
            CutLabel.Text = "カットがありません";
        }
    }

    // ===================== 操作 =====================

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider) return;
        if (_seeking) ShowAt(e.NewValue);
        else Seek(e.NewValue);
    }

    private bool _resumeAfterSeek;

    private void Seek_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _resumeAfterSeek = _playing;
        Stop();
        _seeking = true;
    }

    private void Seek_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _seeking = false;
        ShowAt(SeekSlider.Value);
        if (_resumeAfterSeek) Play();
    }

    private void PrevCut_Click(object sender, RoutedEventArgs e) => JumpCut(-1);

    private void NextCut_Click(object sender, RoutedEventArgs e) => JumpCut(+1);

    private void JumpCut(int delta)
    {
        if (_plan.Cuts.Count == 0) return;
        var i = _plan.IndexAt(_positionMs);
        // 再生中にカットの途中で「前」を押したら、そのカットの頭へ
        if (delta < 0 && _positionMs - _plan.Cuts[i].StartMs > 500) delta = 0;
        i = Math.Clamp(i + delta, 0, _plan.Cuts.Count - 1);
        Seek(_plan.Cuts[i].StartMs);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space:
                Play_Click(sender, e);
                e.Handled = true;
                break;
            case Key.Left:
                JumpCut(-1);
                e.Handled = true;
                break;
            case Key.Right:
                JumpCut(+1);
                e.Handled = true;
                break;
            case Key.Home:
                Seek(0);
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }
}
