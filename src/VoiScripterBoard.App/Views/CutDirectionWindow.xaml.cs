using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// カットのカメラワーク（開始枠・終了枠・止まる位置・動き方）と場面転換（入り・フェードアウト）を決める。
/// 決定を押すまで Cut は書き換えない。
/// </summary>
public partial class CutDirectionWindow : Window
{
    private enum DragMode { None, Move, Resize }

    private readonly Cut _cut;
    private readonly bool _hasPrevious;
    private readonly ProjectVideoSettings _video;
    private readonly BitmapSource? _bitmap;
    private readonly int _cw;
    private readonly int _ch;
    private readonly double _aspect;
    private readonly List<Rectangle> _handles = [];

    private CameraFrame _start;
    private CameraFrame _end;
    private bool _cameraSet;
    private bool _loading = true;

    private double _scale = 1;
    private DragMode _drag;
    private Point _dragOffset;
    private Point _anchor;
    private Point _anchorSign;

    private readonly Stopwatch _clock = new();
    private bool _playing;

    public CameraMove ResultCamera { get; private set; } = CameraMove.None;
    public CutTransition ResultTransition { get; private set; } = CutTransition.None;

    public CutDirectionWindow(Cut cut, Cut? previous, ProjectVideoSettings video, BitmapSource? bitmap)
    {
        InitializeComponent();
        _cut = cut;
        _hasPrevious = previous is not null;
        _video = video;
        _bitmap = bitmap;
        _cw = cut.Picture.CanvasWidth;
        _ch = cut.Picture.CanvasHeight;
        _aspect = (double)video.Width / video.Height;
        Title = $"カメラと場面転換 — C{cut.Number}";

        for (var i = 0; i < 4; i++)
        {
            var h = new Rectangle { Width = 12, Height = 12, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), StrokeThickness = 1.5, IsHitTestVisible = false };
            _handles.Add(h);
            Stage.Children.Add(h);
        }
        CanvasImage.Source = bitmap;

        var full = CameraFraming.DefaultFrame(_cw, _ch, _aspect);
        var camera = cut.Camera;
        _cameraSet = camera.IsSet;
        _start = CameraFraming.Clamp(camera.Start ?? full, _cw, _ch, _aspect);
        _end = CameraFraming.Clamp(camera.End ?? _start, _cw, _ch, _aspect);
        MovingCheck.IsChecked = camera.IsMoving;
        MoveEndSlider.Value = Math.Round(Math.Clamp(camera.MoveEnd, 0.1, 1) * 100 / 5) * 5;
        SelectByTag(EasingBox, camera.Easing.ToString());

        var t = cut.Transition;
        SelectByTag(InBox, t.In.ToString());
        InSeconds.Text = t.InSeconds.ToString("0.##", CultureInfo.InvariantCulture);
        FadeOutCheck.IsChecked = t.FadeOut;
        OutSeconds.Text = t.OutSeconds.ToString("0.##", CultureInfo.InvariantCulture);

        _loading = false;
        Preview.Video = video;
        UpdateAll();
        Closed += (_, _) => StopPlayback();
    }

    private static void SelectByTag(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items[0];

    private static string SelectedTag(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag;

    private bool Moving => MovingCheck.IsChecked == true;

    private bool EditingEnd => Moving && EditEnd.IsChecked == true;

    private CameraFrame Active
    {
        get => EditingEnd ? _end : _start;
        set
        {
            value = CameraFraming.Clamp(value, _cw, _ch, _aspect);
            if (EditingEnd) _end = value;
            else
            {
                // 動かさないときは終了枠も開始枠に合わせる
                _start = value;
                if (!Moving) _end = value;
            }
            _cameraSet = true;
            UpdateAll();
        }
    }

    // ===================== 結果 =====================

    private CameraMove BuildCamera()
    {
        if (!_cameraSet) return CameraMove.None;
        var easing = Enum.Parse<CameraEasing>(SelectedTag(EasingBox));
        return new CameraMove(_start, Moving ? _end : null, MoveEndSlider.Value / 100.0, easing);
    }

    private CutTransition BuildTransition()
    {
        var kind = Enum.Parse<TransitionIn>(SelectedTag(InBox));
        return new CutTransition(kind, ParseSeconds(InSeconds.Text, 0.5), FadeOutCheck.IsChecked == true, ParseSeconds(OutSeconds.Text, 0.5));
    }

    private static double ParseSeconds(string text, double fallback) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? Math.Min(v, 10) : fallback;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ResultCamera = BuildCamera();
        ResultTransition = BuildTransition();
        DialogResult = true;
    }

    // ===================== 表示の更新 =====================

    private void UpdateAll()
    {
        if (_loading) return;
        EditEnd.IsEnabled = Moving;
        if (!Moving && EditEnd.IsChecked == true) EditStart.IsChecked = true;
        MotionPanel.IsEnabled = Moving;
        MoveEndLabel.Text = $"{MoveEndSlider.Value:0}%";
        MoveTimeHint.Text = MoveTimeText(_cut.TotalMs, MoveEndSlider.Value / 100.0);
        LayoutStage();
        UpdateSummary();
        RebuildPreview();
    }

    /// <summary>「0.0秒 → 2.4秒で動く（カットの長さ 3.0秒）」</summary>
    public static string MoveTimeText(long totalMs, double moveEnd)
    {
        var total = totalMs / 1000.0;
        var end = total * Math.Clamp(moveEnd, 0, 1);
        return string.Create(CultureInfo.InvariantCulture, $"0.0秒 → {end:0.0}秒で動く（カットの長さ {total:0.0}秒）");
    }

    private void UpdateSummary()
    {
        var camera = BuildCamera();
        var (a, b) = CameraFraming.Endpoints(camera, _cw, _ch, _video);
        CameraSummary.Text = !camera.IsSet
            ? "カメラは中央に固定（キャンバス中央の最大の 16:9）。"
            : camera.IsMoving
                ? $"拡大率 {a.Zoom:0.#}% → {b.Zoom:0.#}%、位置 ({a.X:0}, {a.Y:0}) → ({b.X:0}, {b.Y:0})。YMM4 でも同じ値になります。"
                : $"拡大率 {a.Zoom:0.#}%、位置 ({a.X:0}, {a.Y:0})。";

        var t = BuildTransition();
        TransitionNote.Text = t.In == TransitionIn.CrossFade && !_hasPrevious
            ? "最初のカットなので、クロスフェードはフェードインとして書き出します。"
            : t.In == TransitionIn.CrossFade
                ? "YMM4 では、このカットの頭に場面切り替え（フェード）アイテムを置きます。"
                : "";
    }

    private void StageHost_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutStage();

    private void LayoutStage()
    {
        var hw = StageHost.ActualWidth;
        var hh = StageHost.ActualHeight;
        if (hw <= 0 || hh <= 0) return;
        _scale = Math.Min(hw / _cw, hh / _ch);
        Stage.Width = _cw * _scale;
        Stage.Height = _ch * _scale;
        CanvasImage.Width = Stage.Width;
        CanvasImage.Height = Stage.Height;

        var sr = ToDisplay(_start);
        var er = ToDisplay(_end);
        Place(StartRect, sr);
        Place(EndRect, er);
        EndRect.Visibility = EndLabel.Visibility = MoveArrow.Visibility = Moving ? Visibility.Visible : Visibility.Collapsed;
        StartRect.Opacity = EditingEnd ? 0.5 : 1;
        EndRect.Opacity = EditingEnd ? 1 : 0.5;
        Canvas.SetLeft(StartLabel, sr.X);
        Canvas.SetTop(StartLabel, sr.Y);
        Canvas.SetLeft(EndLabel, er.X);
        Canvas.SetTop(EndLabel, er.Bottom - 16);
        MoveArrow.X1 = sr.X + sr.Width / 2;
        MoveArrow.Y1 = sr.Y + sr.Height / 2;
        MoveArrow.X2 = er.X + er.Width / 2;
        MoveArrow.Y2 = er.Y + er.Height / 2;

        var active = EditingEnd ? er : sr;
        var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
        shade.Children.Add(new RectangleGeometry(new Rect(0, 0, Stage.Width, Stage.Height)));
        shade.Children.Add(new RectangleGeometry(active));
        Shade.Data = shade;

        LayoutThirds(active, EditingEnd ? EndRect.Stroke : StartRect.Stroke);

        var corners = new[] { active.TopLeft, active.TopRight, active.BottomLeft, active.BottomRight };
        for (var i = 0; i < 4; i++)
        {
            Canvas.SetLeft(_handles[i], corners[i].X - 6);
            Canvas.SetTop(_handles[i], corners[i].Y - 6);
        }
    }

    /// <summary>編集中の枠を縦横3つずつに分ける線と、線の交点を描く（3分割構図の目安）。</summary>
    private void LayoutThirds(Rect frame, Brush color)
    {
        var lines = new GeometryGroup();
        var points = new GeometryGroup();
        var radius = Math.Clamp(Math.Min(frame.Width, frame.Height) / 60, 2.5, 4.5);
        for (var i = 1; i <= 2; i++)
        {
            var x = frame.X + frame.Width * i / 3;
            var y = frame.Y + frame.Height * i / 3;
            lines.Children.Add(new LineGeometry(new Point(x, frame.Top), new Point(x, frame.Bottom)));
            lines.Children.Add(new LineGeometry(new Point(frame.Left, y), new Point(frame.Right, y)));
        }
        for (var i = 1; i <= 2; i++)
            for (var j = 1; j <= 2; j++)
                points.Children.Add(new EllipseGeometry(
                    new Point(frame.X + frame.Width * i / 3, frame.Y + frame.Height * j / 3), radius, radius));
        ThirdsLines.Data = lines;
        ThirdsLines.Stroke = color;
        ThirdsPoints.Data = points;
        ThirdsPoints.Fill = color;
    }

    private static void Place(FrameworkElement e, Rect r)
    {
        Canvas.SetLeft(e, r.X);
        Canvas.SetTop(e, r.Y);
        e.Width = Math.Max(1, r.Width);
        e.Height = Math.Max(1, r.Height);
    }

    private Rect ToDisplay(CameraFrame f)
    {
        var h = f.HeightFor(_aspect);
        return new Rect((f.Cx - f.Width / 2) * _scale, (f.Cy - h / 2) * _scale, f.Width * _scale, h * _scale);
    }

    // ===================== 枠のドラッグ =====================

    private void Stage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Stage);
        var r = ToDisplay(Active);
        var corners = new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight };
        var opposite = new[] { r.BottomRight, r.BottomLeft, r.TopRight, r.TopLeft };
        for (var i = 0; i < 4; i++)
        {
            if ((corners[i] - p).Length <= 12)
            {
                _drag = DragMode.Resize;
                _anchor = new Point(opposite[i].X / _scale, opposite[i].Y / _scale);
                _anchorSign = new Point(Math.Sign(corners[i].X - opposite[i].X), Math.Sign(corners[i].Y - opposite[i].Y));
                Stage.CaptureMouse();
                return;
            }
        }
        if (r.Contains(p))
        {
            _drag = DragMode.Move;
            _dragOffset = new Point(p.X / _scale - Active.Cx, p.Y / _scale - Active.Cy);
            Stage.CaptureMouse();
        }
        else
        {
            // 枠の外をクリックしたら、そこを中心に枠を移す
            Active = Active with { Cx = p.X / _scale, Cy = p.Y / _scale };
            _drag = DragMode.Move;
            _dragOffset = new Point(0, 0);
            Stage.CaptureMouse();
        }
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Stage);
        var c = new Point(p.X / _scale, p.Y / _scale);
        if (_drag == DragMode.None)
        {
            var r = ToDisplay(Active);
            var onCorner = new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight }.Any(k => (k - p).Length <= 12);
            Stage.Cursor = onCorner ? Cursors.SizeNWSE : r.Contains(p) ? Cursors.SizeAll : Cursors.Cross;
            return;
        }
        if (_drag == DragMode.Move)
        {
            Active = Active with { Cx = c.X - _dragOffset.X, Cy = c.Y - _dragOffset.Y };
        }
        else
        {
            var w = Math.Max(Math.Abs(c.X - _anchor.X), Math.Abs(c.Y - _anchor.Y) * _aspect);
            var h = w / _aspect;
            Active = new CameraFrame(_anchor.X + _anchorSign.X * w / 2, _anchor.Y + _anchorSign.Y * h / 2, w);
        }
    }

    private void Stage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _drag = DragMode.None;
        Stage.ReleaseMouseCapture();
    }

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var f = e.Delta > 0 ? 0.92 : 1 / 0.92;
        Active = Active with { Width = Active.Width * f };
        e.Handled = true;
    }

    // ===================== 設定の変更 =====================

    private void EditTarget_Checked(object sender, RoutedEventArgs e) => UpdateAll();

    private void Moving_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (Moving && _end == _start)
        {
            // 終了枠は開始枠と同じ大きさ・位置から始め、編集の対象を終了枠にする（大きさは利用者が変えたときだけ変わる）
            EditEnd.IsChecked = true;
        }
        _cameraSet = true;
        UpdateAll();
    }

    private void MoveEnd_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateAll();

    private void Easing_Changed(object sender, SelectionChangedEventArgs e) => UpdateAll();

    private void Transition_Changed(object sender, RoutedEventArgs e) => UpdateAll();

    private void ResetCamera_Click(object sender, RoutedEventArgs e)
    {
        _cameraSet = false;
        _start = _end = CameraFraming.DefaultFrame(_cw, _ch, _aspect);
        _loading = true;
        MovingCheck.IsChecked = false;
        _loading = false;
        UpdateAll();
    }

    // ===================== よく使う動き =====================

    private CameraFrame Full => CameraFraming.DefaultFrame(_cw, _ch, _aspect);

    private void SetMotion(CameraFrame start, CameraFrame? end)
    {
        _start = CameraFraming.Clamp(start, _cw, _ch, _aspect);
        _end = CameraFraming.Clamp(end ?? start, _cw, _ch, _aspect);
        _cameraSet = true;
        _loading = true;
        MovingCheck.IsChecked = end is not null;
        if (end is null) EditStart.IsChecked = true;
        _loading = false;
        UpdateAll();
    }

    private void PresetWhole_Click(object sender, RoutedEventArgs e) => SetMotion(Full, null);

    private void PresetZoomIn_Click(object sender, RoutedEventArgs e) => SetMotion(Full, Full with { Width = Full.Width * 0.75 });

    private void PresetZoomOut_Click(object sender, RoutedEventArgs e) => SetMotion(Full with { Width = Full.Width * 0.75 }, Full);

    /// <summary>キャンバスが横長ならその端から端へ。16:9 なら少し寄った枠で左右に動かす。</summary>
    private (CameraFrame Left, CameraFrame Right) HorizontalPan()
    {
        var w = _cw > Full.Width + 1 ? Full.Width : Full.Width * 0.8;
        return (new CameraFrame(w / 2, _ch / 2.0, w), new CameraFrame(_cw - w / 2, _ch / 2.0, w));
    }

    private (CameraFrame Top, CameraFrame Bottom) VerticalPan()
    {
        var w = _ch > Full.HeightFor(_aspect) + 1 ? Full.Width : Full.Width * 0.8;
        var h = w / _aspect;
        return (new CameraFrame(_cw / 2.0, h / 2, w), new CameraFrame(_cw / 2.0, _ch - h / 2, w));
    }

    private void PresetPanRight_Click(object sender, RoutedEventArgs e)
    {
        var (l, r) = HorizontalPan();
        SetMotion(l, r);
    }

    private void PresetPanLeft_Click(object sender, RoutedEventArgs e)
    {
        var (l, r) = HorizontalPan();
        SetMotion(r, l);
    }

    private void PresetPanDown_Click(object sender, RoutedEventArgs e)
    {
        var (t, b) = VerticalPan();
        SetMotion(t, b);
    }

    private void PresetPanUp_Click(object sender, RoutedEventArgs e)
    {
        var (t, b) = VerticalPan();
        SetMotion(b, t);
    }

    // ===================== 動きの確認 =====================

    private PlaybackPlan? _plan;

    private void RebuildPreview()
    {
        var temp = new Cut
        {
            Number = _cut.Number,
            Picture = _cut.Picture,
            DialogueText = _cut.DialogueText,
            Time = _cut.Time,
            Camera = BuildCamera(),
            Transition = BuildTransition(),
        };
        _plan = PlaybackPlan.Build([temp], new SubtitleOptions { Enabled = false });
        Preview.Renderer = new FrameRenderer(_plan, _video, _ => _bitmap, subtitles: null);
        PreviewSlider.Maximum = Math.Max(1, _plan.TotalMs);
        if (!_playing) ShowPreviewAt(PreviewSlider.Value);
    }

    private void ShowPreviewAt(double ms)
    {
        Preview.TimeMs = ms;
        PreviewTime.Text = $"{CutTiming.Format((long)ms)} / {CutTiming.Format(_plan?.TotalMs ?? 0)}";
    }

    private void PreviewSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_playing) ShowPreviewAt(e.NewValue);
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_playing)
        {
            StopPlayback();
            return;
        }
        _playing = true;
        PlayButton.Content = "■ 止める";
        _clock.Restart();
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var total = _plan?.TotalMs ?? 0;
        var ms = (double)_clock.ElapsedMilliseconds;
        if (ms >= total)
        {
            StopPlayback();
            PreviewSlider.Value = total;
            ShowPreviewAt(total);
            return;
        }
        PreviewSlider.Value = ms;
        ShowPreviewAt(ms);
    }

    private void StopPlayback()
    {
        if (!_playing) return;
        _playing = false;
        CompositionTarget.Rendering -= OnRendering;
        PlayButton.Content = "▶ 動きを確認";
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox)
        {
            Play_Click(sender, e);
            e.Handled = true;
        }
    }
}
