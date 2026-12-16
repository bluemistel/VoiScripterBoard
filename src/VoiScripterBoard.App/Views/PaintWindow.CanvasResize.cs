using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// キャンバスの端・角をドラッグして大きさを変える。つまみはキャンバスのすぐ外に置き、描く邪魔をしない。
/// 大きさは画面（プロジェクトの動画サイズ）の 5% ごとに吸着する（Alt を押している間は吸着しない）。
/// 左や上に広げたときは、絵が動かないよう中身の位置を合わせる。
/// </summary>
public partial class PaintWindow
{
    private const int MinCanvas = 16;
    private const int MaxCanvas = 16384;

    private readonly List<(Rectangle Handle, int Hx, int Hy)> _resizeHandles = [];
    private (int Hx, int Hy)? _resizeDrag;
    private Rect _resizeRect;

    private double ScreenWidth => Math.Max(16, _vm.Project.Video.Width);
    private double ScreenHeight => Math.Max(16, _vm.Project.Video.Height);

    private void BuildResizeHandles()
    {
        for (var hy = -1; hy <= 1; hy++)
        {
            for (var hx = -1; hx <= 1; hx++)
            {
                if (hx == 0 && hy == 0) continue;
                var handle = new Rectangle
                {
                    Cursor = (hx * hy) switch
                    {
                        0 when hx == 0 => Cursors.SizeNS,
                        0 => Cursors.SizeWE,
                        > 0 => Cursors.SizeNWSE,
                        _ => Cursors.SizeNESW,
                    },
                    ToolTip = "ドラッグでキャンバスの大きさを変える（画面の 5% ごとに吸着。Alt で自由に）",
                    RadiusX = 1,
                    RadiusY = 1,
                };
                // 目立たない灰色。マウスを重ねたときだけ少し濃くする
                handle.SetResourceReference(Shape.FillProperty, "FgFaintBrush");
                handle.MouseEnter += (_, _) => handle.SetResourceReference(Shape.FillProperty, "FgSubBrush");
                handle.MouseLeave += (_, _) => { if (_resizeDrag is null) handle.SetResourceReference(Shape.FillProperty, "FgFaintBrush"); };
                var (x, y) = (hx, hy);
                handle.MouseLeftButtonDown += (_, e) => ResizeHandle_Down(x, y, e);
                handle.MouseMove += ResizeHandle_Move;
                handle.MouseLeftButtonUp += ResizeHandle_Up;
                handle.LostMouseCapture += (_, _) => EndResizeDrag(apply: false);
                ResizeLayer.Children.Add(handle);
                _resizeHandles.Add((handle, hx, hy));
            }
        }
    }

    /// <summary>つまみの位置と大きさを、キャンバスの大きさと拡大率に合わせる。</summary>
    private void UpdateResizeHandles()
    {
        if (_resizeHandles.Count == 0) return;
        var zoom = Math.Max(0.01, Zoom);
        var size = 6 / zoom;
        var gap = 4 / zoom;
        double w = _doc.Width, h = _doc.Height;
        foreach (var (handle, hx, hy) in _resizeHandles)
        {
            // 辺の中央のつまみは辺に沿って長くして、つかみやすくする
            handle.Width = hx == 0 ? size * 4 : size;
            handle.Height = hy == 0 ? size * 4 : size;
            Canvas.SetLeft(handle, hx < 0 ? -gap - size : hx > 0 ? w + gap : (w - handle.Width) / 2);
            Canvas.SetTop(handle, hy < 0 ? -gap - size : hy > 0 ? h + gap : (h - handle.Height) / 2);
        }
        ResizePreview.StrokeThickness = 2 / zoom;
        ResizePreview.StrokeDashArray = [4, 3];
        ResizeLabel.LayoutTransform = new ScaleTransform(1 / zoom, 1 / zoom);
    }

    private void ResizeHandle_Down(int hx, int hy, MouseButtonEventArgs e)
    {
        if (_doc.IsStroking || _selectDrag != SelectDrag.None) return;
        _resizeDrag = (hx, hy);
        _resizeRect = new Rect(0, 0, _doc.Width, _doc.Height);
        ((UIElement)e.Source).CaptureMouse();
        ShowResizePreview();
        e.Handled = true;
    }

    private void ResizeHandle_Move(object sender, MouseEventArgs e)
    {
        if (_resizeDrag is not { } drag) return;
        var p = e.GetPosition(ResizeLayer);
        var free = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        double left = 0, top = 0, right = _doc.Width, bottom = _doc.Height;
        if (drag.Hx < 0) left = right - SnapLength(right - p.X, ScreenWidth, free);
        if (drag.Hx > 0) right = left + SnapLength(p.X - left, ScreenWidth, free);
        if (drag.Hy < 0) top = bottom - SnapLength(bottom - p.Y, ScreenHeight, free);
        if (drag.Hy > 0) bottom = top + SnapLength(p.Y - top, ScreenHeight, free);
        _resizeRect = new Rect(left, top, right - left, bottom - top);
        ShowResizePreview();
        e.Handled = true;
    }

    /// <summary>吸着の単位（画面の長さに対する割合）。</summary>
    public const double SnapRatio = 0.05;

    /// <summary>長さを画面の 5% ごとにそろえる（free なら 1px ごと）。</summary>
    public static double SnapLength(double length, double screen, bool free)
    {
        var unit = free ? 1 : screen * SnapRatio;
        var snapped = Math.Round(length / unit) * unit;
        return Math.Clamp(Math.Round(snapped), free ? MinCanvas : Math.Max(MinCanvas, Math.Round(unit)), MaxCanvas);
    }

    private void ShowResizePreview()
    {
        ResizePreview.Visibility = Visibility.Visible;
        ResizePreview.Width = _resizeRect.Width;
        ResizePreview.Height = _resizeRect.Height;
        Canvas.SetLeft(ResizePreview, _resizeRect.X);
        Canvas.SetTop(ResizePreview, _resizeRect.Y);
        ResizeLabel.Visibility = Visibility.Visible;
        ResizeLabelText.Text = ResizeLabelFor(_resizeRect.Width, _resizeRect.Height);
        ResizeLabel.UpdateLayout();
        var zoom = Math.Max(0.01, Zoom);
        Canvas.SetLeft(ResizeLabel, _resizeRect.X + (_resizeRect.Width - ResizeLabel.ActualWidth / zoom) / 2);
        Canvas.SetTop(ResizeLabel, _resizeRect.Y + (_resizeRect.Height - ResizeLabel.ActualHeight / zoom) / 2);
    }

    private string ResizeLabelFor(double w, double h) =>
        $"{w:0}×{h:0}（横 {w / ScreenWidth:0.##} × 縦 {h / ScreenHeight:0.##} 画面）";

    private void ResizeHandle_Up(object sender, MouseButtonEventArgs e)
    {
        if (_resizeDrag is null) return;
        EndResizeDrag(apply: true);
        e.Handled = true;
    }

    private void EndResizeDrag(bool apply)
    {
        if (_resizeDrag is null) return;
        _resizeDrag = null;
        ResizePreview.Visibility = Visibility.Collapsed;
        ResizeLabel.Visibility = Visibility.Collapsed;
        if (Mouse.Captured is Rectangle r && _resizeHandles.Any(h => h.Handle == r)) r.ReleaseMouseCapture();
        foreach (var (handle, _, _) in _resizeHandles)
            if (!handle.IsMouseOver) handle.SetResourceReference(Shape.FillProperty, "FgFaintBrush");
        if (!apply) return;

        var w = (int)Math.Round(_resizeRect.Width);
        var h = (int)Math.Round(_resizeRect.Height);
        var offsetX = -(int)Math.Round(_resizeRect.X);
        var offsetY = -(int)Math.Round(_resizeRect.Y);
        if (w == _doc.Width && h == _doc.Height && offsetX == 0 && offsetY == 0) return;
        ResizeCanvas(w, h, offsetX, offsetY);
    }

    /// <summary>キャンバスの大きさを変える（ドラッグ・キャンバスサイズの画面で共通）。</summary>
    private void ResizeCanvas(int width, int height, int offsetX, int offsetY)
    {
        _doc.CommitFloating();
        if (_doc.CanUndo && MessageBox.Show(this, $"キャンバスを {width}×{height} にします。\n大きさを変えると、元に戻す履歴は消えます。続けますか？",
                "キャンバスサイズ", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _doc.ResizeWithOffset(width, height, offsetX, offsetY);
        ApplyCanvasSize();
        UpdateUndoButtons();
        ShowHint($"キャンバスを {ResizeLabelFor(width, height)} にしました");
        Dispatcher.BeginInvoke(ZoomFit, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
