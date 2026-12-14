using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// PICTURE の描画ウィンドウ。ブラシは libmypaint。閉じると PNG に保存して表の PICTURE に反映する。
/// </summary>
public partial class PaintWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Cut _cut;
    private readonly PaintDocument _doc;
    private readonly MyPaintBrush _brush = new();
    private readonly List<BrushPreset> _presets;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastEventTime;
    private Color _color;
    private bool _discard;
    private bool _mouseStroke;

    // 表示の移動（中ボタン・Space＋ドラッグ）
    private bool _spaceHeld;
    private Point? _panStart;
    private Point _panScrollStart;

    private static readonly string[] SwatchColors =
    [
        "#2B2B2B", "#6F6A64", "#B8B3AD", "#FFFFFF", "#D33949", "#F08A24", "#F2C94C",
        "#3BA55D", "#00A7C4", "#2F6FDB", "#7B5BD6", "#E06FA8",
    ];

    public PaintWindow(MainViewModel vm, Cut cut)
    {
        InitializeComponent();
        _vm = vm;
        _cut = cut;
        TitleText.Text = $"カット {cut.Number} の PICTURE";

        _doc = LoadDocument();
        _doc.Layers.CollectionChanged += (_, _) => RefreshLayerList();
        _doc.PropertyChanged += Doc_PropertyChanged;
        LayerStack.ItemsSource = _doc.Layers;
        RefreshLayerList();
        ApplyCanvasSize();

        _presets = BrushLibrary.Load();
        BrushList.ItemsSource = _presets;
        if (!SpeakerPalette.TryParse(App.Settings.PaintColor, out _color)) _color = Color.FromRgb(0x2B, 0x2B, 0x2B);
        BuildSwatches();
        SetColor(_color);
        SizeSlider.Value = SizeToSlider(App.Settings.PaintBrushSize);
        BrushList.SelectedItem = _presets.FirstOrDefault(p => p.Name == App.Settings.PaintBrushName) ?? _presets.FirstOrDefault();
        if (_presets.Count == 0)
        {
            _brush.LoadDefaults();
            ApplyBrushOverrides();
        }

        UpdateUndoButtons();
        Loaded += (_, _) => ZoomFit();
    }

    private PaintDocument LoadDocument()
    {
        var pic = _cut.Picture;
        if (pic.Layers.Count == 0) return PaintDocument.CreateBlank(pic.CanvasWidth, pic.CanvasHeight);
        var files = pic.Layers.Select(l => new LayerFile(l.Name, _vm.ToAbsolute(l.File), l.Opacity, l.IsVisible)).ToList();
        return PaintDocument.Load(pic.CanvasWidth, pic.CanvasHeight, files);
    }

    private void Doc_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PaintDocument.CanUndo):
            case nameof(PaintDocument.CanRedo):
                UpdateUndoButtons();
                break;
            case nameof(PaintDocument.ActiveLayer):
                LayerList.SelectedItem = _doc.ActiveLayer;
                OpacitySlider.Value = _doc.ActiveLayer?.Opacity ?? 1;
                break;
        }
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _doc.CanUndo;
        RedoButton.IsEnabled = _doc.CanRedo;
    }

    // ===================== 保存して閉じる =====================

    private void Done_Click(object sender, RoutedEventArgs e) => Close();

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.IsDirty && MessageBox.Show(this, "この絵の変更を破棄して閉じますか？", "変更を破棄",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _discard = true;
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_doc.IsStroking) _doc.EndStroke();
        if (!_discard && _doc.IsDirty)
        {
            try
            {
                SaveToCut();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "絵を保存できませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Cancel = true;
                return;
            }
        }
        App.Settings.PaintColor = _color.ToString();
        App.Settings.PaintBrushSize = SliderToSize(SizeSlider.Value);
        App.Settings.PaintBrushName = (BrushList.SelectedItem as BrushPreset)?.Name;
        _doc.Dispose();
        _brush.Dispose();
    }

    /// <summary>レイヤーと統合画像を PNG に保存し、カットの PICTURE を更新する。</summary>
    private void SaveToCut()
    {
        var dir = _vm.PictureFolder(_cut);
        var files = _doc.SaveLayers(dir);
        var flatPath = Path.Combine(dir, "flat.png");
        ImageIo.SavePng(_doc.Flatten(), flatPath);

        var pic = _cut.Picture;
        pic.Layers = files.Select(f => new PictureLayer
        {
            Name = f.Name,
            File = _vm.ToRelative(f.Path),
            Opacity = f.Opacity,
            IsVisible = f.IsVisible,
        }).ToList();
        // キャンバスの大きさが変わったら、前の大きさで決めたカメラ枠は意味がなくなるので外す
        if ((pic.CanvasWidth != _doc.Width || pic.CanvasHeight != _doc.Height) && _cut.Camera.IsSet)
            _cut.Camera = Core.Models.CameraMove.None;
        pic.CanvasWidth = _doc.Width;
        pic.CanvasHeight = _doc.Height;
        pic.FlatFile = _vm.ToRelative(flatPath);
        pic.Revision++;
        _vm.IsDirty = true;
    }

    // ===================== ブラシ・色・太さ =====================

    private void BrushList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BrushList.SelectedItem is not BrushPreset preset) return;
        if (!_brush.Load(preset.Json)) _brush.LoadDefaults();
        EraserToggle.IsChecked = preset.IsEraser;
        ApplyBrushOverrides();
    }

    /// <summary>プリセットの上から、選んでいる色・太さ・消しゴムを当てる。</summary>
    private void ApplyBrushOverrides()
    {
        var preset = BrushList.SelectedItem as BrushPreset;
        _brush.RadiusPixels = (float)SliderToSize(SizeSlider.Value);
        _brush.SetColor(_color);
        _brush.IsEraser = EraserToggle.IsChecked == true || preset?.IsEraser == true;
    }

    private void Eraser_Changed(object sender, RoutedEventArgs e) => ApplyBrushOverrides();

    // スライダー 0..1 を半径 0.5〜200px に対数で割り当てる
    private static double SliderToSize(double v) => Math.Round(0.5 * Math.Pow(400, Math.Clamp(v, 0, 1)), 1);
    private static double SizeToSlider(double size) => Math.Clamp(Math.Log(Math.Max(0.5, size) / 0.5) / Math.Log(400), 0, 1);

    private void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var size = SliderToSize(SizeSlider.Value);
        if (SizeText is not null) SizeText.Text = $"{size:0.#}px";
        if (BrushList is not null) ApplyBrushOverrides();
    }

    private void BuildSwatches()
    {
        foreach (var hex in SwatchColors)
        {
            SpeakerPalette.TryParse(hex, out var c);
            var b = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(0),
                Background = SpeakerPalette.Brush(c),
                ToolTip = hex,
                Style = (Style)FindResource("ButtonBase"),
            };
            b.SetResourceReference(BorderBrushProperty, "ButtonBorderBrush");
            b.BorderThickness = new Thickness(1);
            b.Click += (_, _) => SetColor(c);
            Swatches.Children.Add(b);
        }
    }

    private void SetColor(Color c)
    {
        _color = c;
        CurrentColor.Background = SpeakerPalette.Brush(c);
        ColorText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        if (EraserToggle.IsChecked == true && (BrushList.SelectedItem as BrushPreset)?.IsEraser != true) EraserToggle.IsChecked = false;
        ApplyBrushOverrides();
    }

    private void ColorText_Commit(object sender, RoutedEventArgs e)
    {
        if (SpeakerPalette.TryParse(ColorText.Text.Trim(), out var c)) SetColor(Color.FromRgb(c.R, c.G, c.B));
        else ColorText.Text = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}";
    }

    private void ColorText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ColorText_Commit(sender, e);
    }

    // ===================== 描画（ペン・マウス） =====================

    private double TakeDtime()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _lastEventTime;
        _lastEventTime = now;
        return Math.Clamp(dt, 0.001, 0.5);
    }

    private bool BeginStroke(Point p, float pressure, float xtilt = 0, float ytilt = 0)
    {
        if (_doc.ActiveLayer is { IsVisible: false })
        {
            ShowHint("非表示のレイヤーには描けません");
            return false;
        }
        _doc.BeginStroke(_brush, (float)p.X, (float)p.Y, pressure, xtilt, ytilt);
        _lastEventTime = _clock.Elapsed.TotalSeconds;
        return _doc.IsStroking;
    }

    private void EndStroke()
    {
        _doc.EndStroke();
        UpdateUndoButtons();
    }

    private static (float X, float Y) Tilt(StylusPoint p)
    {
        float xt = 0, yt = 0;
        if (p.HasProperty(StylusPointProperties.XTiltOrientation))
            xt = Math.Clamp(p.GetPropertyValue(StylusPointProperties.XTiltOrientation) / 9000f, -1f, 1f);
        if (p.HasProperty(StylusPointProperties.YTiltOrientation))
            yt = Math.Clamp(p.GetPropertyValue(StylusPointProperties.YTiltOrientation) / 9000f, -1f, 1f);
        return (xt, yt);
    }

    private void FeedStylusPoints(StylusEventArgs e, int skip = 0)
    {
        var points = e.GetStylusPoints(InputLayer);
        if (points.Count <= skip) return;
        var dt = TakeDtime() / (points.Count - skip);
        for (var i = skip; i < points.Count; i++)
        {
            var p = points[i];
            var (xt, yt) = Tilt(p);
            _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, p.PressureFactor, xt, yt, dt);
        }
    }

    private void Input_StylusDown(object sender, StylusDownEventArgs e)
    {
        if (IsPanning || e.InAir) return;
        var points = e.GetStylusPoints(InputLayer);
        if (points.Count == 0) return;
        var first = points[0];
        var (xt, yt) = Tilt(first);
        if (!BeginStroke(new Point(first.X, first.Y), first.PressureFactor, xt, yt)) return;
        InputLayer.CaptureStylus();
        FeedStylusPoints(e, skip: 1);
        e.Handled = true;
    }

    private void Input_StylusMove(object sender, StylusEventArgs e)
    {
        if (!_doc.IsStroking) return;
        FeedStylusPoints(e);
        e.Handled = true;
    }

    private void Input_StylusUp(object sender, StylusEventArgs e)
    {
        if (!_doc.IsStroking) return;
        FeedStylusPoints(e);
        EndStroke();
        InputLayer.ReleaseStylusCapture();
        e.Handled = true;
    }

    private void Input_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || IsPanning) return;
        if (!BeginStroke(e.GetPosition(InputLayer), 0.6f)) return;
        InputLayer.CaptureMouse();
        _mouseStroke = true;
        e.Handled = true;
    }

    private void Input_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice is not null || !_mouseStroke || !_doc.IsStroking) return;
        var p = e.GetPosition(InputLayer);
        _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, 0.6f, 0, 0, TakeDtime());
    }

    private void Input_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || !_mouseStroke) return;
        var p = e.GetPosition(InputLayer);
        _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, 0f, 0, 0, TakeDtime());
        _mouseStroke = false;
        EndStroke();
        InputLayer.ReleaseMouseCapture();
    }

    private void Input_LostCapture(object sender, MouseEventArgs e)
    {
        if (!_mouseStroke) return;
        _mouseStroke = false;
        EndStroke();
    }

    // ===================== アンドゥ・キー操作 =====================

    private void Undo_Click(object sender, RoutedEventArgs e) { _doc.Undo(); UpdateUndoButtons(); }

    private void Redo_Click(object sender, RoutedEventArgs e) { _doc.Redo(); UpdateUndoButtons(); }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Z when ctrl && shift:
            case Key.Y when ctrl:
                Redo_Click(sender, e); e.Handled = true; break;
            case Key.Z when ctrl:
                Undo_Click(sender, e); e.Handled = true; break;
            case Key.E when !ctrl:
                EraserToggle.IsChecked = EraserToggle.IsChecked != true; e.Handled = true; break;
            case Key.OemOpenBrackets:
                SizeSlider.Value = Math.Max(0, SizeSlider.Value - 0.04); e.Handled = true; break;
            case Key.OemCloseBrackets:
                SizeSlider.Value = Math.Min(1, SizeSlider.Value + 0.04); e.Handled = true; break;
            case Key.Space:
                _spaceHeld = true; InputLayer.Cursor = Cursors.Hand; e.Handled = true; break;
            case Key.Escape:
                Close(); e.Handled = true; break;
        }
    }

    private void Window_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space) return;
        _spaceHeld = false;
        InputLayer.Cursor = Cursors.Pen;
    }

    private void ShowHint(string text) => TitleText.Text = $"カット {_cut.Number} の PICTURE — {text}";

    // ===================== 表示（拡大縮小・移動） =====================

    private double Zoom => StageScale.ScaleX;

    private void SetZoom(double zoom, Point? anchorInViewport = null)
    {
        zoom = Math.Clamp(zoom, 0.05, 8);
        var anchor = anchorInViewport ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        // 拡大の前後で、アンカー位置のキャンバス座標が動かないようにスクロールを合わせる
        var before = Scroller.TranslatePoint(anchor, Stage);
        StageScale.ScaleX = StageScale.ScaleY = zoom;
        ZoomText.Text = $"{zoom * 100:0}%";
        Scroller.UpdateLayout();
        var after = Stage.TranslatePoint(before, Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + (after.X - anchor.X));
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + (after.Y - anchor.Y));
    }

    private void ZoomFit()
    {
        var w = Math.Max(100, Scroller.ViewportWidth - 80);
        var h = Math.Max(100, Scroller.ViewportHeight - 80);
        SetZoom(Math.Min(w / _doc.Width, h / _doc.Height));
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(Zoom * 1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(Zoom / 1.25);
    private void ZoomFit_Click(object sender, RoutedEventArgs e) => ZoomFit();
    private void Zoom100_Click(object sender, RoutedEventArgs e) => SetZoom(1);

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        SetZoom(Zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), e.GetPosition(Scroller));
        e.Handled = true;
    }

    private bool IsPanning => _panStart is not null || _spaceHeld;

    private void Scroller_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle && !(e.ChangedButton == MouseButton.Left && _spaceHeld)) return;
        _panStart = e.GetPosition(Scroller);
        _panScrollStart = new Point(Scroller.HorizontalOffset, Scroller.VerticalOffset);
        Scroller.CaptureMouse();
        e.Handled = true;
    }

    private void Scroller_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_panStart is not { } start) return;
        var d = e.GetPosition(Scroller) - start;
        Scroller.ScrollToHorizontalOffset(_panScrollStart.X - d.X);
        Scroller.ScrollToVerticalOffset(_panScrollStart.Y - d.Y);
        e.Handled = true;
    }

    private void Scroller_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panStart is null) return;
        _panStart = null;
        Scroller.ReleaseMouseCapture();
        e.Handled = true;
    }

    // ===================== キャンバスサイズ =====================

    private void ApplyCanvasSize()
    {
        Stage.Width = _doc.Width;
        Stage.Height = _doc.Height;
        // 16:9 のカメラ枠（キャンバスに収まる最大の 16:9 を中央に）
        var is169 = _doc.Width * 9 == _doc.Height * 16;
        CameraGuide.Visibility = is169 ? Visibility.Collapsed : Visibility.Visible;
        double fw = _doc.Width, fh = _doc.Width * 9.0 / 16.0;
        if (fh > _doc.Height) { fh = _doc.Height; fw = _doc.Height * 16.0 / 9.0; }
        CameraGuide.Width = fw;
        CameraGuide.Height = fh;
        Canvas.SetLeft(CameraGuide, (_doc.Width - fw) / 2);
        Canvas.SetTop(CameraGuide, (_doc.Height - fh) / 2);
        Title = $"PICTURE（{_doc.Width}×{_doc.Height}）";
    }

    private void CanvasSize_Click(object sender, RoutedEventArgs e)
    {
        var result = CanvasSizeDialog.Show(this, _doc.Width, _doc.Height);
        if (result is not { } r) return;
        if (_doc.CanUndo && MessageBox.Show(this, "キャンバスサイズを変えると、元に戻す履歴は消えます。続けますか？", "キャンバスサイズ",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _doc.Resize(r.Width, r.Height, r.AnchorX, r.AnchorY);
        ApplyCanvasSize();
        UpdateUndoButtons();
        Dispatcher.BeginInvoke(ZoomFit, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ===================== レイヤー =====================

    /// <summary>レイヤー一覧は上のレイヤーを上に表示する（Layers は下から順なので逆にする）。</summary>
    private void RefreshLayerList()
    {
        LayerList.ItemsSource = _doc.Layers.Reverse().ToList();
        LayerList.SelectedItem = _doc.ActiveLayer;
    }

    private void LayerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LayerList.SelectedItem is PaintLayer layer && layer != _doc.ActiveLayer) _doc.ActiveLayer = layer;
        OpacitySlider.Value = _doc.ActiveLayer?.Opacity ?? 1;
    }

    private void AddLayer_Click(object sender, RoutedEventArgs e) => _doc.AddLayer();

    private void RemoveLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.ActiveLayer is not { } layer) return;
        if (_doc.Layers.Count <= 1)
        {
            ShowHint("最後のレイヤーは削除できません");
            return;
        }
        if (MessageBox.Show(this, $"レイヤー「{layer.Name}」を削除しますか？", "レイヤーを削除",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
        {
            _doc.RemoveLayer(layer);
            UpdateUndoButtons();
        }
    }

    private void ClearLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.ActiveLayer is { } layer) _doc.ClearLayer(layer);
        UpdateUndoButtons();
    }

    private void LayerUp_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.ActiveLayer is { } layer) _doc.MoveLayer(layer, +1);
    }

    private void LayerDown_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.ActiveLayer is { } layer) _doc.MoveLayer(layer, -1);
    }

    private void RenameLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_doc.ActiveLayer is not { } layer) return;
        var name = InputDialog.Show(this, "レイヤー名", "レイヤー名", layer.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        layer.Name = name.Trim();
        _doc.IsDirty = true;
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_doc?.ActiveLayer is not { } layer || Math.Abs(layer.Opacity - e.NewValue) < 0.001) return;
        layer.Opacity = e.NewValue;
        _doc.IsDirty = true;
    }
}
