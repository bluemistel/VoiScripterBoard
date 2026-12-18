using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastEventTime;
    private Color _color;
    private bool _discard;
    private bool _mouseStroke;
    private double _size = 3;          // いま選んでいる太さ（半径 px）。筆圧がいちばん強いときの太さ
    private bool _settingSize;         // 太さの表示を更新している間は ValueChanged を無視する
    private bool _strokeHasPressure;   // 今のストロークのペンが筆圧を送ってくるか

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
        _doc.SelectionChanged += (_, _) => UpdateSelectionVisual();
        LayerStack.ItemsSource = _doc.Layers;
        RefreshLayerList();
        BuildResizeHandles();
        ApplyCanvasSize();

        LoadBrushes();
        if (!SpeakerPalette.TryParse(App.Settings.PaintColor, out _color)) _color = Color.FromRgb(0x2B, 0x2B, 0x2B);
        BuildSwatches();
        SetColor(_color);
        SetSize(App.Settings.PaintBrushSize, remember: false);
        LoadPressure();
        ShowBrushesFor(eraser: false);
        if (_brushItems.Count == 0)
        {
            _brush.LoadDefaults();
            ApplyBrushOverrides();
        }

        UpdateUndoButtons();
        UpdateViewAngleText();
        InitRecentImages();
        Loaded += (_, _) => ZoomFit();
    }

    private PaintDocument LoadDocument() => PictureStore.Open(_vm.WorkingFolder, _cut);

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
            case nameof(PaintDocument.Floating):
                UpdateSelectionVisual();
                UpdateUndoButtons();
                break;
        }
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _doc.CanUndo || _doc.IsFloating;
        RedoButton.IsEnabled = _doc.CanRedo && !_doc.IsFloating;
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
        if (_discard) CancelShape(); else CommitShape();
        if (_discard) _doc.CancelFloating();
        else if (_doc.IsFloating)
        {
            _doc.CommitFloating();
            _doc.IsDirty = true;
        }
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
        App.Settings.PaintBrushSize = _size;
        _doc.Dispose();
        _brush.Dispose();
    }

    /// <summary>レイヤーと統合画像を PNG に保存し、カットの PICTURE を更新する。</summary>
    private void SaveToCut()
    {
        PictureStore.Save(_vm.WorkingFolder, _cut, _doc);
        _vm.PictureChanged();
    }

    // ===================== ブラシ・色・太さ =====================

    private void BrushList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BrushList.SelectedItem is not BrushItem item) return;
        var preset = item.Preset;
        if (!_brush.Load(preset.Json)) _brush.LoadDefaults();
        RememberBrush(item);
        // 太さはブラシごとに覚えておく。初めて使うブラシはプリセットの太さから始める
        var sizes = App.Settings.PaintBrushSizes;
        var size = sizes.TryGetValue(SizeKey(preset), out var remembered) ? remembered
            : preset.Name == App.Settings.PaintBrushName && sizes.Count == 0 ? App.Settings.PaintBrushSize
            : Math.Clamp(Math.Round(_brush.RadiusPixels, 1), MinSize, MaxSize);
        SetSize(size, remember: false);
        ApplyBrushOverrides();
        LoadPressure();
    }

    /// <summary>プリセットの上から、選んでいる色・太さ・消しゴムを当てる。</summary>
    private void ApplyBrushOverrides()
    {
        _brush.RadiusPixels = (float)_size;
        _brush.SetColor(_color);
        _brush.IsEraser = _tool == PaintTool.Eraser || CurrentPreset?.IsEraser == true;
    }

    private const double MinSize = 0.5;
    private const double MaxSize = 200;

    // スライダー 0..1 を半径 0.5〜200px に対数で割り当てる
    private static double SliderToSize(double v) => Math.Round(MinSize * Math.Pow(MaxSize / MinSize, Math.Clamp(v, 0, 1)), 1);
    private static double SizeToSlider(double size) => Math.Clamp(Math.Log(Math.Max(MinSize, size) / MinSize) / Math.Log(MaxSize / MinSize), 0, 1);

    /// <summary>太さを変えて、スライダーと数値の表示をそろえる。remember なら今のブラシの太さとして覚える。</summary>
    private void SetSize(double size, bool remember = true)
    {
        _size = Math.Clamp(Math.Round(size, 1), MinSize, MaxSize);
        _settingSize = true;
        SizeSlider.Value = SizeToSlider(_size);
        _settingSize = false;
        SizeText.Text = _size.ToString("0.#");
        if (remember && CurrentPreset is { } preset) App.Settings.PaintBrushSizes[SizeKey(preset)] = _size;
        if (BrushList.SelectedItem is not null) ApplyBrushOverrides();
    }

    /// <summary>[ ] で太さを 1px ずつ変える。端数は整数にそろえ、1px より細くするときは最小の太さにする。</summary>
    public static double StepSize(double size, int direction)
    {
        var next = direction > 0 ? Math.Floor(size) + 1 : Math.Ceiling(size) - 1;
        return Math.Clamp(next, MinSize, MaxSize);
    }

    private void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingSize || SizeText is null || BrushList is null) return;
        SetSize(SliderToSize(SizeSlider.Value));
    }

    private void SizeText_Commit(object sender, RoutedEventArgs e)
    {
        var text = SizeText.Text.Trim().Replace("px", "", StringComparison.OrdinalIgnoreCase);
        if (double.TryParse(text, out var v) && v > 0) SetSize(v);
        else SizeText.Text = _size.ToString("0.#");
    }

    private void SizeText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        SizeText_Commit(sender, e);
        InputLayer.Focus();
        e.Handled = true;
    }

    private void PressureSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PressureText is not null) PressureText.Text = $"{PressureSlider.Value * 100:0}%";
        if (_doc is not null) SavePressure(PressureSlider.Value);
    }

    /// <summary>ペンの筆圧に合わせてブラシの太さを決める。筆圧のないペン・マウスは設定した太さのまま。</summary>
    private void ApplyPressureSize(float pressure)
    {
        var scale = _strokeHasPressure ? PressureCurve.Scale(pressure, PressureSlider.Value) : 1.0;
        _brush.RadiusPixels = (float)(_size * scale);
    }

    /// <summary>カスタム色の数。</summary>
    public const int CustomColorCount = 9;

    private readonly List<Button> _customSwatches = [];

    private void BuildSwatches()
    {
        foreach (var hex in SwatchColors)
        {
            SpeakerPalette.TryParse(hex, out var c);
            var b = MakeSwatch(c, hex);
            b.Click += (_, _) => SetColor(c);
            Swatches.Children.Add(b);
        }
        // カスタム色: クリックでその色にし、ダブルクリックで色を選び直す。最初は白
        var saved = App.Settings.PaintCustomColors;
        for (var i = 0; i < CustomColorCount; i++)
        {
            var index = i;
            var c = i < saved.Count && SpeakerPalette.TryParse(saved[i], out var sc) ? Color.FromRgb(sc.R, sc.G, sc.B) : Colors.White;
            var b = MakeSwatch(c, CustomSwatchTip(c));
            b.Click += (_, _) => SetColor(CustomColor(index));
            b.MouseDoubleClick += (_, e) =>
            {
                e.Handled = true;
                EditCustomColor(index);
            };
            _customSwatches.Add(b);
            CustomSwatches.Children.Add(b);
        }
    }

    private Button MakeSwatch(Color c, string tip)
    {
        var b = new Button
        {
            Width = 26,
            Height = 26,
            Margin = new Thickness(0, 0, 4, 4),
            Padding = new Thickness(0),
            Background = SpeakerPalette.Brush(c),
            ToolTip = tip,
            Style = (Style)FindResource("ButtonBase"),
        };
        b.SetResourceReference(BorderBrushProperty, "ButtonBorderBrush");
        b.BorderThickness = new Thickness(1);
        return b;
    }

    private static string CustomSwatchTip(Color c) => $"{ColorPickerDialog.Hex(c)}\nダブルクリックで色を選ぶ";

    public Color CustomColor(int index) => ((SolidColorBrush)_customSwatches[index].Background).Color;

    /// <summary>カスタム色を変えて覚え、今の色にもする。</summary>
    public void SetCustomColor(int index, Color c)
    {
        _customSwatches[index].Background = SpeakerPalette.Brush(c);
        _customSwatches[index].ToolTip = CustomSwatchTip(c);
        App.Settings.PaintCustomColors = Enumerable.Range(0, CustomColorCount).Select(i => ColorPickerDialog.Hex(CustomColor(i))).ToList();
        SetColor(c);
    }

    private void EditCustomColor(int index)
    {
        if (ColorPickerDialog.Show(this, CustomColor(index), "カスタム色") is { } c) SetCustomColor(index, c);
    }

    private void SetColor(Color c)
    {
        _color = c;
        CurrentColor.Background = SpeakerPalette.Brush(c);
        ColorText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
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
        ApplyPressureSize(pressure);
        _doc.BeginStroke(_brush, (float)p.X, (float)p.Y, pressure, xtilt, ytilt);
        _lastEventTime = _clock.Elapsed.TotalSeconds;
        return _doc.IsStroking;
    }

    private void EndStroke()
    {
        _doc.EndStroke();
        _strokeHasPressure = false;
        _brush.RadiusPixels = (float)_size;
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
            ApplyPressureSize(p.PressureFactor);
            _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, p.PressureFactor, xt, yt, dt);
        }
    }

    private void Input_StylusDown(object sender, StylusDownEventArgs e)
    {
        // 範囲選択の道具はマウスのイベント（ペンからも来る）で扱う
        if (IsPanning || e.InAir || !IsDrawTool) return;
        var points = e.GetStylusPoints(InputLayer);
        if (points.Count == 0) return;
        var first = points[0];
        var (xt, yt) = Tilt(first);
        _strokeHasPressure = points.Description.HasProperty(StylusPointProperties.NormalPressure);
        if (!BeginStroke(new Point(first.X, first.Y), first.PressureFactor, xt, yt)) return;
        InputLayer.CaptureStylus();
        FeedStylusPoints(e, skip: 1);
        // ペンのイベントは処理済みにしない。処理済みにすると WPF がマウスのイベントを作らず、
        // マウスの状態がずれて、次にボタンなどをペンで押したときの1回目が効かなくなる。
        // （マウスのイベント側は StylusDevice を見てペン由来なら無視する）
    }

    private void Input_StylusMove(object sender, StylusEventArgs e)
    {
        if (!_doc.IsStroking || _mouseStroke) return;
        FeedStylusPoints(e);
    }

    private void Input_StylusUp(object sender, StylusEventArgs e)
    {
        if (!_doc.IsStroking || _mouseStroke) return;
        FeedStylusPoints(e);
        EndStroke();
        InputLayer.ReleaseStylusCapture();
        if (Mouse.Captured is not null) Mouse.Capture(null);
    }

    private void Input_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsPanning) return;
        if (_tool == PaintTool.Shape)
        {
            ShapeDown(e);
            return;
        }
        if (!IsDrawTool)
        {
            SelectDown(e);
            return;
        }
        if (e.StylusDevice is not null) return;
        if (!BeginStroke(e.GetPosition(InputLayer), 0.6f)) return;
        InputLayer.CaptureMouse();
        _mouseStroke = true;
        e.Handled = true;
    }

    private void Input_MouseMove(object sender, MouseEventArgs e)
    {
        if (_selectDrag != SelectDrag.None)
        {
            SelectMove(e.GetPosition(InputLayer));
            return;
        }
        if (_tool == PaintTool.Hand) return;
        if (_tool == PaintTool.Shape)
        {
            ShapeMove(e.GetPosition(InputLayer));
            return;
        }
        if (!IsDrawTool)
        {
            UpdateSelectCursor(e.GetPosition(InputLayer));
            return;
        }
        if (e.StylusDevice is not null || !_mouseStroke || !_doc.IsStroking) return;
        var p = e.GetPosition(InputLayer);
        _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, 0.6f, 0, 0, TakeDtime());
    }

    private void Input_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_selectDrag != SelectDrag.None)
        {
            SelectUp(e.GetPosition(InputLayer));
            return;
        }
        if (_tool == PaintTool.Shape)
        {
            ShapeUp(e.GetPosition(InputLayer));
            return;
        }
        if (e.StylusDevice is not null || !_mouseStroke) return;
        var p = e.GetPosition(InputLayer);
        _doc.StrokeTo(_brush, (float)p.X, (float)p.Y, 0f, 0, 0, TakeDtime());
        _mouseStroke = false;
        EndStroke();
        InputLayer.ReleaseMouseCapture();
    }

    private void Input_LostCapture(object sender, MouseEventArgs e)
    {
        if (_selectDrag != SelectDrag.None)
        {
            // 途中で捕捉が外れたら、そこまでの操作で終える
            SelectUp(Mouse.GetPosition(InputLayer));
            return;
        }
        if (_shapeDragging)
        {
            ShapeUp(Mouse.GetPosition(InputLayer));
            return;
        }
        if (!_mouseStroke) return;
        _mouseStroke = false;
        EndStroke();
    }

    // ===================== アンドゥ・キー操作 =====================

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        // 図形を決めている途中なら、まずそれを取り消す
        if (IsShaping) CancelShape();
        else _doc.Undo();
        UpdateUndoButtons();
    }

    private void Redo_Click(object sender, RoutedEventArgs e) { _doc.Redo(); UpdateUndoButtons(); }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (_selectDrag != SelectDrag.None) return;
        if (IsShaping)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    CommitShape(); e.Handled = true; return;
                case Key.Escape:
                    CancelShape(); e.Handled = true; return;
            }
        }
        switch (e.Key)
        {
            case Key.C when ctrl:
                CopySelection(); e.Handled = true; return;
            case Key.X when ctrl:
                CutSelection(); e.Handled = true; return;
            case Key.V when ctrl:
                Paste(newLayer: shift); e.Handled = true; return;
            case Key.A when ctrl:
                SelectAll(); e.Handled = true; return;
            case Key.D when ctrl:
                Deselect(); e.Handled = true; return;
            case Key.Delete or Key.Back when _doc.IsFloating || _doc.HasSelection:
                if (_doc.IsFloating) _doc.DropFloating(); else _doc.EraseSelection();
                UpdateUndoButtons(); e.Handled = true; return;
            case Key.Enter when _doc.IsFloating:
                _doc.CommitFloating(); UpdateUndoButtons(); e.Handled = true; return;
            case Key.Escape when _doc.IsFloating:
                _doc.CancelFloating(); UpdateUndoButtons(); e.Handled = true; return;
            case Key.Escape when _doc.HasSelection:
                _doc.Deselect(); e.Handled = true; return;
            case Key.Left or Key.Right or Key.Up or Key.Down when !(e.OriginalSource is ListBoxItem or Slider)
                && (_doc.IsFloating || (_doc.HasSelection && !IsDrawTool)):
                NudgeSelection(e.Key, shift ? 10 : 1); e.Handled = true; return;
            case Key.B when !ctrl:
                SelectBrushKind(BrushKind.Brush); e.Handled = true; return;
            case Key.P when !ctrl:
                SelectBrushKind(BrushKind.Pen); e.Handled = true; return;
            case Key.E when !ctrl:
                SetTool(PaintTool.Eraser); e.Handled = true; return;
            case Key.OemPlus or Key.Add when ctrl:
                SetZoom(Zoom * 1.25); e.Handled = true; return;
            case Key.OemMinus or Key.Subtract when ctrl:
                SetZoom(Zoom / 1.25); e.Handled = true; return;
            case Key.D0 or Key.NumPad0 when ctrl:
                ZoomFit(); e.Handled = true; return;
            case Key.D1 or Key.NumPad1 when ctrl:
                SetZoom(1); e.Handled = true; return;
            case Key.M when !ctrl:
                SetTool(PaintTool.Rect); e.Handled = true; return;
            case Key.L when !ctrl:
                SetTool(PaintTool.Lasso); e.Handled = true; return;
            case Key.G when !ctrl:
                SetTool(PaintTool.Fill); e.Handled = true; return;
            case Key.H when !ctrl:
                SetTool(PaintTool.Hand); e.Handled = true; return;
            case Key.U when !ctrl:
                SetTool(PaintTool.Shape); e.Handled = true; return;
            case Key.R when ctrl && !shift:
                ToggleViewFlip(); e.Handled = true; return;
            case Key.OemMinus or Key.Subtract when !ctrl:
                RotateView(-ViewRotateStep); e.Handled = true; return;
            case Key.Oem7 when !ctrl:   // 日本語キーボードの ^
                RotateView(ViewRotateStep); e.Handled = true; return;
        }
        switch (e.Key)
        {
            case Key.Z when ctrl && shift:
            case Key.Y when ctrl:
                Redo_Click(sender, e); e.Handled = true; break;
            case Key.Z when ctrl:
                Undo_Click(sender, e); e.Handled = true; break;
            case Key.OemOpenBrackets:
                SetSize(StepSize(_size, -1)); e.Handled = true; break;
            case Key.OemCloseBrackets:
                SetSize(StepSize(_size, +1)); e.Handled = true; break;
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
        InputLayer.Cursor = ToolCursor;
    }

    /// <summary>今のツールのときのキャンバスのカーソル。</summary>
    private Cursor ToolCursor => _tool switch
    {
        PaintTool.Brush or PaintTool.Eraser => Cursors.Pen,
        PaintTool.Hand => Cursors.Hand,
        _ => Cursors.Cross,
    };

    // ===================== 表示（拡大縮小・移動） =====================

    private double _zoom = 1;

    private double Zoom => _zoom;

    private void SetZoom(double zoom, Point? anchorInViewport = null)
    {
        zoom = Math.Clamp(zoom, 0.05, 8);
        var anchor = anchorInViewport ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        // 拡大の前後で、アンカー位置のキャンバス座標が動かないようにスクロールを合わせる
        var before = Scroller.TranslatePoint(anchor, Stage);
        _zoom = zoom;
        ApplyViewTransform();
        ZoomText.Content = $"{zoom * 100:0}%";
        UpdateSelectionVisual();
        UpdateResizeHandles();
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

    private bool IsPanning => _panStart is not null || _spaceHeld || _tool == PaintTool.Hand;

    private void Scroller_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle && !(e.ChangedButton == MouseButton.Left && (_spaceHeld || _tool == PaintTool.Hand))) return;
        // 手のひらでも、キャンバスの端のつまみはそのまま使える
        if (e.ChangedButton == MouseButton.Left && !_spaceHeld && e.OriginalSource is System.Windows.Shapes.Rectangle r && _resizeHandles.Any(h => h.Handle == r)) return;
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
        UpdateResizeHandles();
    }

    private void CanvasSize_Click(object sender, RoutedEventArgs e)
    {
        var result = CanvasSizeDialog.Show(this, _doc.Width, _doc.Height, (int)ScreenWidth, (int)ScreenHeight);
        if (result is not { } r) return;
        ResizeCanvas(r.Width, r.Height, (int)Math.Round((r.Width - _doc.Width) * r.AnchorX), (int)Math.Round((r.Height - _doc.Height) * r.AnchorY));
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
        if (LayerList.SelectedItem is PaintLayer layer && layer != _doc.ActiveLayer)
        {
            // 動かしている途中の絵は、元のレイヤーに置いてから切り替える
            if (_doc.Floating is { } f && f.Layer != layer) _doc.CommitFloating();
            _doc.ActiveLayer = layer;
        }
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

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "すべてのレイヤーの絵を消しますか？\n（「元に戻す」で戻せます）", "全レイヤーを消去",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _doc.ClearAllLayers();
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

    private void LayerList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(LayerList, d) is ListBoxItem
            && e.OriginalSource is not System.Windows.Controls.Primitives.ToggleButton)
            RenameLayer_Click(sender, e);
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

    // ===================== 範囲選択・切り取り・コピー・貼り付け =====================

    private enum PaintTool { Brush, Eraser, Rect, Lasso, Fill, Shape, Hand }

    private enum SelectDrag { None, NewRect, Lasso, Move, Scale, Rotate }

    private PaintTool _tool = PaintTool.Brush;
    private PaintTool _selectShape = PaintTool.Rect;   // 「範囲」に戻ったときの選び方
    private bool _updatingTool;

    /// <summary>ブラシか消しゴム（キャンバスに描く道具）か。</summary>
    private bool IsDrawTool => _tool is PaintTool.Brush or PaintTool.Eraser;

    /// <summary>「範囲」の道具の中の選び方か（四角・なげなわ・塗りつぶし）。</summary>
    private static bool IsSelectShape(PaintTool tool) => tool is PaintTool.Rect or PaintTool.Lasso or PaintTool.Fill;
    private SelectDrag _selectDrag;
    private Point _dragStart;
    private Rect _dragOrigin;
    private double _dragRotation;                  // ドラッグを始めたときの角度
    private int _dragCorner;                       // 0 左上, 1 右上, 2 右下, 3 左下
    private readonly List<Point> _lassoPoints = [];
    private Geometry? _dragGeometry;               // 選んでいる途中の形

    // アプリの中でのコピーは 16bit のまま覚えておく（別のカットの絵にも、同じ位置に貼り付けられる）
    private const string PixelsClipboardFormat = "VoiScripterBoard.PaintPixels";
    private static ClipPixels? s_clip;
    private static Point s_clipOrigin;
    private static string? s_clipToken;

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (_doc is null || _updatingTool) return; // InitializeComponent の途中・SetTool の中
        var tool = sender == EraserTool ? PaintTool.Eraser
            : sender == SelectTool ? _selectShape
            : sender == RectTool ? PaintTool.Rect
            : sender == LassoTool ? PaintTool.Lasso
            : sender == FillTool ? PaintTool.Fill
            : sender == HandTool ? PaintTool.Hand
            : sender == ShapeTool ? PaintTool.Shape
            : PaintTool.Brush;
        SetTool(tool);
    }

    /// <summary>
    /// ツールを切り替える。左の欄はツールに合わせて入れ替わる
    /// （ブラシ: ブラシ・太さ・色、消しゴム: 消す形・太さ、範囲: 選び方と切り取り・コピー・貼り付け、
    /// 図形: 図形の種類とブラシ・太さ・色）。
    /// </summary>
    private void SetTool(PaintTool tool)
    {
        if (IsSelectShape(tool)) _selectShape = tool;
        _updatingTool = true;
        try
        {
            var button = tool switch
            {
                PaintTool.Eraser => EraserTool,
                PaintTool.Rect or PaintTool.Lasso or PaintTool.Fill => SelectTool,
                PaintTool.Hand => HandTool,
                PaintTool.Shape => ShapeTool,
                _ => BrushTool,
            };
            button.IsChecked = true;
            if (tool == PaintTool.Rect) RectTool.IsChecked = true;
            else if (tool == PaintTool.Lasso) LassoTool.IsChecked = true;
            else if (tool == PaintTool.Fill) FillTool.IsChecked = true;
        }
        finally
        {
            _updatingTool = false;
        }
        if (tool == _tool) return;
        if (_tool == PaintTool.Shape) CommitShape();
        _tool = tool;
        if (IsDrawTool || tool is PaintTool.Fill or PaintTool.Shape)
        {
            _doc.CommitFloating();
            if (IsDrawTool || tool == PaintTool.Shape) ShowBrushesFor(eraser: tool == PaintTool.Eraser);
        }
        DrawPanel.Visibility = IsDrawTool || tool == PaintTool.Shape ? Visibility.Visible : Visibility.Collapsed;
        ShapePanel.Visibility = tool == PaintTool.Shape ? Visibility.Visible : Visibility.Collapsed;
        ColorPanel.Visibility = tool is PaintTool.Brush or PaintTool.Fill or PaintTool.Shape ? Visibility.Visible : Visibility.Collapsed;
        SelectPanel.Visibility = IsSelectShape(tool) ? Visibility.Visible : Visibility.Collapsed;
        FillAllLayers.Visibility = tool == PaintTool.Fill ? Visibility.Visible : Visibility.Collapsed;
        HandPanel.Visibility = tool == PaintTool.Hand ? Visibility.Visible : Visibility.Collapsed;
        InputLayer.Cursor = ToolCursor;
        UpdateSelectionVisual();
        UpdateUndoButtons();
    }

    private void SelectAll()
    {
        _doc.CommitFloating();
        _doc.SelectAll();
        if (!IsSelectShape(_tool) || _tool == PaintTool.Fill) SetTool(PaintTool.Rect);
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SelectAll();

    private void SelectDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(InputLayer);
        if (_tool == PaintTool.Fill && _doc.Floating is null)
        {
            FillAt(p);
            e.Handled = true;
            return;
        }
        if (_doc.Floating is { } f)
        {
            var local = f.ToLocal(p);
            var corner = HitCorner(f.Bounds, local);
            if (HitRotateHandle(f, local))
            {
                StartDrag(SelectDrag.Rotate, p, f.Bounds);
                _dragRotation = f.Rotation;
            }
            else if (corner >= 0)
            {
                StartDrag(SelectDrag.Scale, p, f.Bounds);
                _dragCorner = corner;
                _dragRotation = f.Rotation;
            }
            else if (f.Bounds.Contains(local))
            {
                if (e.ClickCount == 2)
                {
                    _doc.CommitFloating();
                    UpdateUndoButtons();
                    e.Handled = true;
                    return;
                }
                StartDrag(SelectDrag.Move, p, f.Bounds);
            }
            else
            {
                // 外をクリックしたら、置いてから新しく選び直す
                _doc.CommitFloating();
                UpdateUndoButtons();
            }
        }

        if (_selectDrag == SelectDrag.None)
        {
            if (_doc.HasSelection && InSelection(p))
            {
                if (_doc.ActiveLayer is { IsVisible: false })
                {
                    ShowHint("非表示のレイヤーの絵は動かせません");
                    e.Handled = true;
                    return;
                }
                // Ctrl＋ドラッグは複製して動かす
                if (_doc.LiftSelection(keepSource: Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
                    StartDrag(SelectDrag.Move, p, _doc.Floating!.Bounds);
            }
            else
            {
                _lassoPoints.Clear();
                _lassoPoints.Add(p);
                StartDrag(_tool == PaintTool.Lasso ? SelectDrag.Lasso : SelectDrag.NewRect, p, Rect.Empty);
            }
        }

        if (_selectDrag != SelectDrag.None) InputLayer.CaptureMouse();
        e.Handled = true;
    }

    private void StartDrag(SelectDrag drag, Point p, Rect origin)
    {
        _selectDrag = drag;
        _dragStart = p;
        _dragOrigin = origin;
    }

    private void SelectMove(Point p)
    {
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (_selectDrag)
        {
            case SelectDrag.NewRect:
                _dragGeometry = new RectangleGeometry(DragRect(_dragStart, p));
                UpdateSelectionVisual();
                break;
            case SelectDrag.Lasso:
                if ((p - _lassoPoints[^1]).Length * Zoom < 2) break;
                _lassoPoints.Add(p);
                _dragGeometry = PolygonGeometry(_lassoPoints, closed: false);
                UpdateSelectionVisual();
                break;
            case SelectDrag.Move:
                var d = p - _dragStart;
                if (shift)
                {
                    if (Math.Abs(d.X) > Math.Abs(d.Y)) d.Y = 0;
                    else d.X = 0;
                }
                _doc.SetFloatingBounds(new Rect(Math.Round(_dragOrigin.X + d.X), Math.Round(_dragOrigin.Y + d.Y), _dragOrigin.Width, _dragOrigin.Height));
                break;
            case SelectDrag.Scale:
                _doc.SetFloatingBounds(ScaledBounds(p, keepAspect: !shift));
                break;
            case SelectDrag.Rotate:
                _doc.SetFloatingTransform(_dragOrigin, RotationFor(p, snap: shift));
                UpdateAngleText();
                break;
        }
    }

    private void SelectUp(Point p)
    {
        var drag = _selectDrag;
        _selectDrag = SelectDrag.None;
        _dragGeometry = null;
        if (InputLayer.IsMouseCaptured) InputLayer.ReleaseMouseCapture();
        switch (drag)
        {
            case SelectDrag.NewRect:
                var r = DragRect(_dragStart, p);
                if (r.Width < 2 || r.Height < 2) _doc.Deselect();
                else _doc.Select(new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
                break;
            case SelectDrag.Lasso:
                _lassoPoints.Add(p);
                if (_lassoPoints.Count >= 3) _doc.SelectPolygon(_lassoPoints.ToList());
                else _doc.Deselect();
                break;
        }
        UpdateSelectionVisual();
        UpdateUndoButtons();
    }

    /// <summary>ドラッグした矩形（画素の境目にそろえ、キャンバスの中に収める）。</summary>
    private Rect DragRect(Point a, Point b)
    {
        var x0 = Math.Clamp(Math.Round(Math.Min(a.X, b.X)), 0, _doc.Width);
        var y0 = Math.Clamp(Math.Round(Math.Min(a.Y, b.Y)), 0, _doc.Height);
        var x1 = Math.Clamp(Math.Round(Math.Max(a.X, b.X)), 0, _doc.Width);
        var y1 = Math.Clamp(Math.Round(Math.Max(a.Y, b.Y)), 0, _doc.Height);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    private static Point Corner(Rect r, int i) => i switch
    {
        0 => r.TopLeft,
        1 => r.TopRight,
        2 => r.BottomRight,
        _ => r.BottomLeft,
    };

    /// <summary>浮いている絵の角（拡大縮小のつまみ）に当たっていればその番号、なければ -1。</summary>
    private int HitCorner(Rect bounds, Point p)
    {
        var reach = 9 / Zoom;
        for (var i = 0; i < 4; i++)
        {
            var c = Corner(bounds, i);
            if (Math.Abs(p.X - c.X) <= reach && Math.Abs(p.Y - c.Y) <= reach) return i;
        }
        return -1;
    }

    /// <summary>
    /// 角をドラッグしたときの新しい大きさ。反対の角を動かさない。
    /// 回しているときは、回す前の向きで大きさを決め、反対の角がキャンバスの上で動かないよう中心をずらす。
    /// </summary>
    private Rect ScaledBounds(Point p, bool keepAspect)
    {
        var c0 = new Point(_dragOrigin.X + _dragOrigin.Width / 2, _dragOrigin.Y + _dragOrigin.Height / 2);
        p = FloatingSelection.Rotate(p, c0, -_dragRotation);
        var r = ScaledBoundsLocal(p, keepAspect);
        if (Math.Abs(_dragRotation) < 0.01) return r;
        var c1 = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        var world = FloatingSelection.Rotate(c1, c0, _dragRotation);
        return new Rect(world.X - r.Width / 2, world.Y - r.Height / 2, r.Width, r.Height);
    }

    private Rect ScaledBoundsLocal(Point p, bool keepAspect)
    {
        var anchor = Corner(_dragOrigin, (_dragCorner + 2) % 4);
        var w = Math.Abs(p.X - anchor.X);
        var h = Math.Abs(p.Y - anchor.Y);
        if (keepAspect)
        {
            var s = Math.Max(w / _dragOrigin.Width, h / _dragOrigin.Height);
            w = _dragOrigin.Width * s;
            h = _dragOrigin.Height * s;
        }
        w = Math.Max(1, Math.Round(w));
        h = Math.Max(1, Math.Round(h));
        var left = _dragCorner is 0 or 3 ? anchor.X - w : anchor.X;
        var top = _dragCorner is 0 or 1 ? anchor.Y - h : anchor.Y;
        return new Rect(Math.Round(left), Math.Round(top), w, h);
    }

    private bool InSelection(Point p)
    {
        var r = _doc.SelectionRect;
        var x = (int)Math.Floor(p.X);
        var y = (int)Math.Floor(p.Y);
        if (x < r.X || y < r.Y || x >= r.X + r.Width || y >= r.Y + r.Height) return false;
        return _doc.SelectionMask is not { } m || m[(y - r.Y) * r.Width + (x - r.X)];
    }

    private void UpdateSelectCursor(Point p)
    {
        if (_spaceHeld) return;
        Cursor cursor = Cursors.Cross;
        if (_tool == PaintTool.Fill && _doc.Floating is null)
        {
            InputLayer.Cursor = Cursors.Cross;
            return;
        }
        if (_doc.Floating is { } f)
        {
            var local = f.ToLocal(p);
            var corner = HitCorner(f.Bounds, local);
            if (HitRotateHandle(f, local)) cursor = Cursors.Hand;
            else if (corner is 0 or 2) cursor = Cursors.SizeNWSE;
            else if (corner is 1 or 3) cursor = Cursors.SizeNESW;
            else if (f.Bounds.Contains(local)) cursor = Cursors.SizeAll;
        }
        else if (_doc.HasSelection && InSelection(p))
        {
            cursor = Cursors.SizeAll;
        }
        InputLayer.Cursor = cursor;
    }

    private void NudgeSelection(Key key, int step)
    {
        if (!_doc.IsFloating && !_doc.LiftSelection()) return;
        var d = key switch
        {
            Key.Left => new Vector(-step, 0),
            Key.Right => new Vector(step, 0),
            Key.Up => new Vector(0, -step),
            _ => new Vector(0, step),
        };
        _doc.MoveFloating(d);
        UpdateUndoButtons();
    }

    private static Geometry PolygonGeometry(IReadOnlyList<Point> points, bool closed)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], false, closed);
            ctx.PolyLineTo(points.Skip(1).ToList(), true, false);
        }
        g.Freeze();
        return g;
    }

    /// <summary>選択範囲の点線と、動かしている途中の絵を表示し直す。線の太さは表示の倍率によらず同じにする。</summary>
    private void UpdateSelectionVisual()
    {
        if (_doc is null || SelectionLayer is null) return;
        var t = 1 / Zoom;
        Geometry? outline = null;
        var f = _doc.Floating;
        if (f is not null)
        {
            FloatImage.Source = f.Bitmap;
            FloatImage.Width = f.Bounds.Width;
            FloatImage.Height = f.Bounds.Height;
            Canvas.SetLeft(FloatImage, f.Bounds.X);
            Canvas.SetTop(FloatImage, f.Bounds.Y);
            FloatImage.RenderTransform = f.IsRotated ? new RotateTransform(f.Rotation) : Transform.Identity;
            FloatImage.Opacity = f.Layer.Opacity;
            FloatImage.Visibility = Visibility.Visible;
            outline = new RectangleGeometry(f.Bounds) { Transform = f.IsRotated ? new RotateTransform(f.Rotation, f.Center.X, f.Center.Y) : null };
        }
        else
        {
            FloatImage.Visibility = Visibility.Collapsed;
            FloatImage.Source = null;
        }

        if (_dragGeometry is not null) outline = _dragGeometry;
        else if (f is null && _doc.HasSelection)
        {
            var r = _doc.SelectionRect;
            outline = _doc.SelectionOutline is { Count: >= 3 } pts ? PolygonGeometry(pts, closed: true) : new RectangleGeometry(new Rect(r.X, r.Y, r.Width, r.Height));
        }

        var visibility = outline is null ? Visibility.Collapsed : Visibility.Visible;
        SelectionBase.Data = outline;
        SelectionAnts.Data = outline;
        SelectionBase.StrokeThickness = SelectionAnts.StrokeThickness = 1.5 * t;
        SelectionAnts.StrokeDashArray = [4, 4];
        SelectionBase.Visibility = SelectionAnts.Visibility = visibility;

        var size = 9 * t;
        var handles = new[] { Handle0, Handle1, Handle2, Handle3 };
        for (var i = 0; i < 4; i++)
        {
            var h = handles[i];
            h.Visibility = f is null || _dragGeometry is not null ? Visibility.Collapsed : Visibility.Visible;
            if (f is null) continue;
            var c = f.ToCanvas(Corner(f.Bounds, i));
            h.Width = h.Height = size;
            h.StrokeThickness = t;
            Canvas.SetLeft(h, c.X - size / 2);
            Canvas.SetTop(h, c.Y - size / 2);
        }
        SelectionHint.Visibility = f is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRotateHandle(f, t);
        UpdateAngleText();
    }

    /// <summary>選択範囲（または動かしている途中の絵）の画素と、その左上の位置。</summary>
    private (ClipPixels? Pixels, Point Origin) SelectionPixels()
    {
        if (_doc.Floating is { } f)
        {
            var w = Math.Max(1, (int)Math.Round(f.Bounds.Width));
            var h = Math.Max(1, (int)Math.Round(f.Bounds.Height));
            return (f.IsScaled ? f.Pixels.Scale(w, h) : f.Pixels, new Point(Math.Round(f.Bounds.X), Math.Round(f.Bounds.Y)));
        }
        return (_doc.CopySelection(), new Point(_doc.SelectionRect.X, _doc.SelectionRect.Y));
    }

    private bool CheckCopyable(ClipPixels? pixels)
    {
        if (pixels is null)
        {
            ShowHint("先に範囲を選んでください（範囲・なげなわ。Ctrl+A で全体）");
            return false;
        }
        if (pixels.IsBlank())
        {
            ShowHint("選んだ範囲に、今のレイヤーの絵がありません");
            return false;
        }
        return true;
    }

    private void CopySelection()
    {
        var (pixels, origin) = SelectionPixels();
        if (!CheckCopyable(pixels)) return;
        PutOnClipboard(pixels!, origin);
        ShowHint("コピーしました");
    }

    private void CutSelection()
    {
        var (pixels, origin) = SelectionPixels();
        if (!CheckCopyable(pixels)) return;
        PutOnClipboard(pixels!, origin);
        if (_doc.IsFloating) _doc.DropFloating();
        else _doc.EraseSelection();
        UpdateUndoButtons();
        ShowHint("切り取りました");
    }

    /// <summary>アプリの中では 16bit のまま覚え、クリップボードには PNG も入れる（ほかのソフトにも貼り付けられる）。</summary>
    private static void PutOnClipboard(ClipPixels pixels, Point origin)
    {
        s_clip = pixels;
        s_clipOrigin = origin;
        s_clipToken = Guid.NewGuid().ToString("N");
        try
        {
            var bitmap = ImageIo.ToBitmap(pixels.ToBgra());
            var png = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0)));
            encoder.Save(png);
            png.Position = 0;
            var data = new DataObject();
            data.SetData(PixelsClipboardFormat, s_clipToken);
            data.SetData("PNG", png);
            data.SetImage(bitmap);
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (COMException)
        {
            // クリップボードが使えなくても、アプリの中では貼り付けられる
        }
    }

    /// <summary>貼り付ける。アプリの中でコピーした絵は同じ位置に、ほかのソフトの画像はキャンバスの中央に置く。</summary>
    private void Paste(bool newLayer)
    {
        ClipPixels? pixels = null;
        Point? origin = null;
        try
        {
            var data = Clipboard.GetDataObject();
            if (s_clip is not null && data?.GetDataPresent(PixelsClipboardFormat) == true
                && data.GetData(PixelsClipboardFormat) as string == s_clipToken)
            {
                pixels = s_clip;
                origin = s_clipOrigin;
            }
            else if (data is not null && ClipboardImage.TryGet(data) is { } bitmap)
            {
                pixels = ClipPixels.FromBitmap(bitmap);
                // ほかのソフトからの画像は「最近の画像」に覚えておく
                _vm.RecentImages.Add(bitmap, "貼り付けた画像");
            }
        }
        catch (COMException)
        {
            pixels = s_clip;
            origin = s_clipOrigin;
        }
        if (pixels is null)
        {
            ShowHint("貼り付ける絵がありません（範囲を選んでコピーするか、ほかのソフトで画像をコピーしてください）");
            return;
        }

        if (PlaceFloating(pixels, origin, newLayer ? "貼り付け" : null))
            ShowHint("貼り付けました。ドラッグで動かして、Enter で確定します");
    }

    /// <summary>
    /// 画素を浮かせて置く（範囲の道具で動かしている途中にする）。newLayerName を渡したら新しいレイヤーに置く。
    /// origin がキャンバスの中ならそこに、なければ中央に置き、キャンバスより大きければ収まるように縮める。
    /// </summary>
    private bool PlaceFloating(ClipPixels pixels, Point? origin, string? newLayerName)
    {
        if (newLayerName is not null) _doc.AddLayer(newLayerName);
        else if (_doc.ActiveLayer is { IsVisible: false })
        {
            ShowHint("非表示のレイヤーには貼り付けられません");
            return false;
        }

        var visible = origin is { } o && o.X < _doc.Width && o.Y < _doc.Height && o.X + pixels.Width > 0 && o.Y + pixels.Height > 0;
        var at = visible ? origin!.Value : new Point(Math.Round((_doc.Width - pixels.Width) / 2.0), Math.Round((_doc.Height - pixels.Height) / 2.0));
        if (!_doc.PasteFloating(pixels, at)) return false;
        // キャンバスより大きい画像は収まるように縮めておく（角のつまみで変えられる）
        if (pixels.Width > _doc.Width || pixels.Height > _doc.Height)
        {
            var s = Math.Min((double)_doc.Width / pixels.Width, (double)_doc.Height / pixels.Height);
            var w = Math.Max(1, Math.Round(pixels.Width * s));
            var h = Math.Max(1, Math.Round(pixels.Height * s));
            _doc.SetFloatingBounds(new Rect(Math.Round((_doc.Width - w) / 2), Math.Round((_doc.Height - h) / 2), w, h));
        }
        if (!IsSelectShape(_tool) || _tool == PaintTool.Fill) SetTool(_selectShape == PaintTool.Fill ? PaintTool.Rect : _selectShape);
        UpdateUndoButtons();
        return true;
    }

    private void Deselect()
    {
        _doc.CommitFloating();
        _doc.Deselect();
        UpdateUndoButtons();
    }

    private void CutSelection_Click(object sender, RoutedEventArgs e) => CutSelection();
    private void CopySelection_Click(object sender, RoutedEventArgs e) => CopySelection();
    private void PasteSelection_Click(object sender, RoutedEventArgs e) => Paste(newLayer: false);
    private void Deselect_Click(object sender, RoutedEventArgs e) => Deselect();

    /// <summary>キャンバスの右クリックで、選択範囲の操作を出す。</summary>
    private void Input_MouseRightUp(object sender, MouseButtonEventArgs e)
    {
        if (_selectDrag != SelectDrag.None || _doc.IsStroking) return;
        var hasSel = _doc.HasSelection || _doc.IsFloating;
        var menu = new ContextMenu();
        void Add(string header, string gesture, bool enabled, Action action)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("切り取り", "Ctrl+X", hasSel, CutSelection);
        Add("コピー", "Ctrl+C", hasSel, CopySelection);
        Add("貼り付け", "Ctrl+V", true, () => Paste(newLayer: false));
        Add("新しいレイヤーに貼り付け", "Ctrl+Shift+V", true, () => Paste(newLayer: true));
        menu.Items.Add(new Separator());
        if (_doc.IsFloating) Add("確定", "Enter", true, () => { _doc.CommitFloating(); UpdateUndoButtons(); });
        Add("選んだ範囲を消す", "Delete", hasSel, () =>
        {
            if (_doc.IsFloating) _doc.DropFloating();
            else _doc.EraseSelection();
            UpdateUndoButtons();
        });
        Add("全体を選択", "Ctrl+A", true, SelectAll);
        Add("選択解除", "Ctrl+D", hasSel, Deselect);
        menu.PlacementTarget = InputLayer;
        menu.IsOpen = true;
        e.Handled = true;
    }
}
