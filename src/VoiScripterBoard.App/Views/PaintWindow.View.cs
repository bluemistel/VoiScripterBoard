using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 表示の回転・左右反転、操作の結果の表示、画像のドロップ、範囲の変形（反転・回転・自由変形）と塗りつぶし。
/// </summary>
public partial class PaintWindow
{
    // ===================== 表示の回転・左右反転（見た目だけ） =====================

    /// <summary>表示を回す1回の角度。</summary>
    public const double ViewRotateStep = 5;

    private double _viewAngle;
    private bool _viewFlipped;

    public double ViewAngle => _viewAngle;

    public bool IsViewFlipped => _viewFlipped;

    /// <summary>拡大率・左右反転・回転をキャンバスの表示に当てる。描く位置は WPF が逆変換するので、見たとおりに描ける。</summary>
    private void ApplyViewTransform()
    {
        StageScale.ScaleX = _viewFlipped ? -_zoom : _zoom;
        StageScale.ScaleY = _zoom;
        StageRotate.Angle = _viewAngle;
    }

    /// <summary>見ている中心を変えずに、表示の向きを変える。</summary>
    private void ChangeView(Action change)
    {
        var anchor = new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        var before = Scroller.TranslatePoint(anchor, Stage);
        change();
        ApplyViewTransform();
        UpdateViewAngleText();
        Scroller.UpdateLayout();
        var after = Stage.TranslatePoint(before, Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + (after.X - anchor.X));
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + (after.Y - anchor.Y));
    }

    public void RotateView(double delta) => ChangeView(() => _viewAngle = FloatingSelection.NormalizeAngle(Math.Round((_viewAngle + delta) / ViewRotateStep) * ViewRotateStep));

    private void ResetViewRotation() => ChangeView(() => _viewAngle = 0);

    public void ToggleViewFlip()
    {
        ChangeView(() => _viewFlipped = !_viewFlipped);
        ShowHint(_viewFlipped ? "表示を左右反転しました（絵は変わりません）" : "表示の左右反転を戻しました");
    }

    private void UpdateViewAngleText()
    {
        if (ViewAngleText is null) return;
        ViewAngleText.Content = $"{_viewAngle:0}°";
        ViewFlipButton.IsChecked = _viewFlipped;
    }

    private void RotateViewLeft_Click(object sender, RoutedEventArgs e) => RotateView(-ViewRotateStep);

    private void RotateViewRight_Click(object sender, RoutedEventArgs e) => RotateView(ViewRotateStep);

    private void ResetViewRotation_Click(object sender, RoutedEventArgs e)
    {
        ResetViewRotation();
        e.Handled = true;
    }

    private void ViewFlip_Click(object sender, RoutedEventArgs e) => ToggleViewFlip();

    // ===================== 操作の結果（キャンバスの左上に数秒だけ出す） =====================

    private DispatcherTimer? _toastTimer;

    public string? LastHint { get; private set; }

    private void ShowHint(string text)
    {
        LastHint = text;
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(3.5), DispatcherPriority.Normal, (_, _) =>
        {
            Toast.Visibility = Visibility.Collapsed;
            _toastTimer!.Stop();
        }, Dispatcher);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ===================== 画像のドロップ（新しいレイヤーに置く） =====================

    private static string[] DroppedImages(IDataObject data)
    {
        try
        {
            return data.GetData(DataFormats.FileDrop) is string[] files ? files.Where(ImageImport.IsImageFile).ToArray() : [];
        }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException)
        {
            return [];
        }
    }

    private void Scroller_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(RecentImage)) || DroppedImages(e.Data).Length > 0 || e.Data.GetDataPresent(DataFormats.Bitmap)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Scroller_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(typeof(RecentImage)) is RecentImage recent)
        {
            PlaceRecent(recent, e.GetPosition(InputLayer));
            return;
        }
        var files = DroppedImages(e.Data);
        BitmapSource? image = null;
        string name = "画像";
        if (files.Length > 0)
        {
            try
            {
                image = ImageImport.Load(files[0]);
                name = PictureStore.LayerNameFor(files[0]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                           or InvalidOperationException or COMException or OverflowException)
            {
                ShowHint($"{Path.GetFileName(files[0])} を画像として読めませんでした");
                return;
            }
        }
        else image = ClipboardImage.TryGet(e.Data);
        if (image is null) return;
        Activate();
        PlaceImage(image, name, files.Length > 1 ? $"（{files.Length} 枚のうち 1 枚目）" : "", at: e.GetPosition(InputLayer));
    }

    /// <summary>
    /// 画像を新しいレイヤーに置き、範囲の道具で動かしている途中にする（Enter で確定）。
    /// remember なら「最近の画像」に覚える（最近の画像から置いたときは覚え直さない）。at を渡すと、その点が画像の中心になる。
    /// </summary>
    public bool PlaceImage(BitmapSource image, string layerName, string note = "", bool remember = true, Point? at = null)
    {
        if (_doc.IsStroking) return false;
        _doc.CommitFloating();
        var pixels = ClipPixels.FromBitmap(image);
        Point? origin = at is { } c ? new Point(Math.Round(c.X - pixels.Width / 2.0), Math.Round(c.Y - pixels.Height / 2.0)) : null;
        if (!PlaceFloating(pixels, origin, layerName)) return false;
        if (remember) _vm.RecentImages.Add(image, layerName);
        ShowHint($"画像を新しいレイヤー「{layerName}」に置きました{note}。動かして Enter で確定します");
        return true;
    }

    // ===================== 範囲の変形 =====================

    private void AfterTransform(bool ok)
    {
        if (!ok)
        {
            ShowHint(_doc.ActiveLayer is { IsVisible: false } ? "非表示のレイヤーは変形できません" : "変形できませんでした");
            return;
        }
        if (!IsSelectShape(_tool) || _tool == PaintTool.Fill) SetTool(PaintTool.Rect);
        UpdateSelectionVisual();
        UpdateUndoButtons();
    }

    private void FlipH_Click(object sender, RoutedEventArgs e) => AfterTransform(_doc.FlipFloating(horizontal: true));

    private void FlipV_Click(object sender, RoutedEventArgs e) => AfterTransform(_doc.FlipFloating(horizontal: false));

    private void RotateLeft_Click(object sender, RoutedEventArgs e) => AfterTransform(_doc.RotateFloating90(clockwise: false));

    private void RotateRight_Click(object sender, RoutedEventArgs e) => AfterTransform(_doc.RotateFloating90(clockwise: true));

    private void AngleText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AngleText_Commit(sender, e);
        InputLayer.Focus();
        e.Handled = true;
    }

    private void AngleText_Commit(object sender, RoutedEventArgs e)
    {
        var text = AngleText.Text.Trim().TrimEnd('°');
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var degrees))
        {
            UpdateAngleText();
            return;
        }
        var current = _doc.Floating?.Rotation ?? 0;
        if (Math.Abs(FloatingSelection.NormalizeAngle(degrees) - current) < 0.01) return;
        AfterTransform(_doc.SetFloatingRotation(degrees));
    }

    private void UpdateAngleText()
    {
        if (AngleText is null || AngleText.IsKeyboardFocused) return;
        AngleText.Text = (_doc?.Floating?.Rotation ?? 0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ----- 回転のつまみ（浮いている絵の上の丸） -----

    private double RotateHandleDistance => 26 / Zoom;

    private Point RotateHandleLocal(FloatingSelection f) => new(f.Bounds.X + f.Bounds.Width / 2, f.Bounds.Y - RotateHandleDistance);

    private bool HitRotateHandle(FloatingSelection f, Point local)
    {
        var h = RotateHandleLocal(f);
        return (local - h).Length <= 9 / Zoom;
    }

    private void UpdateRotateHandle(FloatingSelection? f, double t)
    {
        var show = f is not null && _dragGeometry is null;
        RotateHandle.Visibility = RotateStem.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var top = f!.ToCanvas(new Point(f.Bounds.X + f.Bounds.Width / 2, f.Bounds.Y));
        var handle = f.ToCanvas(RotateHandleLocal(f));
        var size = 10 * t;
        RotateHandle.Width = RotateHandle.Height = size;
        RotateHandle.StrokeThickness = t;
        Canvas.SetLeft(RotateHandle, handle.X - size / 2);
        Canvas.SetTop(RotateHandle, handle.Y - size / 2);
        RotateStem.X1 = top.X;
        RotateStem.Y1 = top.Y;
        RotateStem.X2 = handle.X;
        RotateStem.Y2 = handle.Y;
        RotateStem.StrokeThickness = t;
    }

    /// <summary>回転のつまみをドラッグしたときの角度（snap なら 15° ごと）。</summary>
    private double RotationFor(Point p, bool snap)
    {
        var c = new Point(_dragOrigin.X + _dragOrigin.Width / 2, _dragOrigin.Y + _dragOrigin.Height / 2);
        var start = Math.Atan2(_dragStart.Y - c.Y, _dragStart.X - c.X);
        var now = Math.Atan2(p.Y - c.Y, p.X - c.X);
        var degrees = _dragRotation + (now - start) * 180 / Math.PI;
        if (snap) degrees = Math.Round(degrees / 15) * 15;
        return FloatingSelection.NormalizeAngle(degrees);
    }

    // ===================== 塗りつぶし =====================

    private void FillAt(Point p)
    {
        var x = (int)Math.Floor(p.X);
        var y = (int)Math.Floor(p.Y);
        if (_doc.ActiveLayer is { IsVisible: false })
        {
            ShowHint("非表示のレイヤーには塗れません");
            return;
        }
        if (_doc.HasSelection && !InSelection(p))
        {
            ShowHint("選んだ範囲の中をクリックしてください（範囲を外すときは Ctrl+D）");
            return;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        bool filled;
        try
        {
            filled = _doc.Fill(x, y, _color, sampleAllLayers: FillAllLayers.IsChecked == true);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        UpdateUndoButtons();
        if (!filled) ShowHint("塗る所がありませんでした");
    }
}
