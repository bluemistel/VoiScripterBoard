using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 図形ツール（直線・折れ線・ベジェ曲線・四角形・楕円）。
/// 形を決めている間は下書き（ShapePreview）を出し、確定したら今のブラシ・太さ・色でなぞる。
/// </summary>
public partial class PaintWindow
{
    private ShapeKind _shapeKind = ShapeKind.Line;

    // 形を決めている途中の点。直線・四角形・楕円は [始点, 終点]、折れ線はクリックした点、
    // ベジェ曲線は [始点, 制御点1, 制御点2, 終点]
    private readonly List<Point> _shapePoints = [];
    private bool _shapeDragging;       // マウスのボタンを押している間
    private Point? _shapeHover;        // 折れ線の、次の点の候補（マウスの位置）
    private int _bezierStep;           // 0: 両端を決める, 1: 1つ目の制御点, 2: 2つ目の制御点

    public ShapeKind CurrentShapeKind => _shapeKind;

    /// <summary>形を決めている途中か（確定・取り消しの前）。</summary>
    public bool IsShaping => _shapePoints.Count > 0;

    private void ShapeKind_Checked(object sender, RoutedEventArgs e)
    {
        if (_doc is null) return;
        var kind = sender == PolylineShape ? ShapeKind.Polyline
            : sender == BezierShape ? ShapeKind.Bezier
            : sender == RectangleShape ? ShapeKind.Rectangle
            : sender == EllipseShape ? ShapeKind.Ellipse
            : ShapeKind.Line;
        SetShapeKind(kind);
    }

    public void SetShapeKind(ShapeKind kind)
    {
        CommitShape();
        _shapeKind = kind;
        var button = kind switch
        {
            ShapeKind.Polyline => PolylineShape,
            ShapeKind.Bezier => BezierShape,
            ShapeKind.Rectangle => RectangleShape,
            ShapeKind.Ellipse => EllipseShape,
            _ => LineShape,
        };
        if (button.IsChecked != true) button.IsChecked = true;
    }

    private void ShapeDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(InputLayer);
        if (_doc.ActiveLayer is { IsVisible: false })
        {
            ShowHint("非表示のレイヤーには描けません");
            return;
        }
        switch (_shapeKind)
        {
            case ShapeKind.Polyline:
                if (e.ClickCount >= 2)
                {
                    CommitShape();
                    e.Handled = true;
                    return;
                }
                if (_shapePoints.Count == 0) _shapePoints.Add(p);
                else _shapePoints.Add(ConstrainFrom(_shapePoints[^1], p));
                _shapeHover = null;
                break;
            case ShapeKind.Bezier when _bezierStep > 0:
                SetBezierControl(p);
                _shapeDragging = true;
                InputLayer.CaptureMouse();
                break;
            default:
                _shapePoints.Clear();
                _shapePoints.Add(p);
                _shapePoints.Add(p);
                _bezierStep = 0;
                _shapeDragging = true;
                InputLayer.CaptureMouse();
                break;
        }
        UpdateShapePreview();
        e.Handled = true;
    }

    private void ShapeMove(Point p)
    {
        if (_shapeKind == ShapeKind.Polyline)
        {
            if (_shapePoints.Count == 0) return;
            _shapeHover = ConstrainFrom(_shapePoints[^1], p);
            UpdateShapePreview();
            return;
        }
        if (!_shapeDragging) return;
        if (_shapeKind == ShapeKind.Bezier && _bezierStep > 0) SetBezierControl(p);
        else _shapePoints[1] = Constrain(_shapePoints[0], p);
        UpdateShapePreview();
    }

    private void ShapeUp(Point p)
    {
        if (!_shapeDragging) return;
        ShapeMove(p);
        _shapeDragging = false;
        if (InputLayer.IsMouseCaptured) InputLayer.ReleaseMouseCapture();
        if (_shapeKind != ShapeKind.Bezier)
        {
            CommitShape();
            return;
        }
        // ベジェ曲線: 両端 → 1つ目の制御点 → 2つ目の制御点の順に決め、2つ目で確定する
        switch (_bezierStep)
        {
            case 0:
                if ((_shapePoints[1] - _shapePoints[0]).Length < 1)
                {
                    CancelShape();
                    return;
                }
                var a = _shapePoints[0];
                var b = _shapePoints[1];
                _shapePoints.Clear();
                _shapePoints.AddRange([a, a + (b - a) / 3, a + (b - a) * 2 / 3, b]);
                _bezierStep = 1;
                ShowHint("ドラッグして曲げる（Enter で確定）");
                break;
            case 1:
                _bezierStep = 2;
                ShowHint("もう一度ドラッグして曲げる（Enter で確定）");
                break;
            default:
                CommitShape();
                return;
        }
        UpdateShapePreview();
    }

    /// <summary>ベジェ曲線の制御点を動かす。1回目は始点側、2回目は終点側。</summary>
    private void SetBezierControl(Point p)
    {
        if (_shapePoints.Count < 4) return;
        _shapePoints[_bezierStep == 1 ? 1 : 2] = p;
        // 1回目は終点側も同じ位置にして、1回のドラッグで弧になるようにする
        if (_bezierStep == 1) _shapePoints[2] = p;
    }

    /// <summary>Shift を押している間の補正。直線・折れ線は 15° ごと、四角形・楕円は正方形・正円。</summary>
    private Point Constrain(Point start, Point p)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return p;
        return _shapeKind is ShapeKind.Rectangle or ShapeKind.Ellipse ? ShapePath.Square(start, p) : ShapePath.SnapAngle(start, p);
    }

    private static Point ConstrainFrom(Point start, Point p) =>
        Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? ShapePath.SnapAngle(start, p) : p;

    /// <summary>今の形を点の列にする。線にならない（点が1つ・大きさがない）ときは null。</summary>
    public List<Point>? ShapeStrokePoints()
    {
        var pts = _shapePoints;
        List<Point>? result = _shapeKind switch
        {
            ShapeKind.Line when pts.Count >= 2 => ShapePath.Line(pts[0], pts[1]),
            ShapeKind.Polyline when pts.Count >= 2 => ShapePath.Polyline(pts),
            ShapeKind.Bezier when pts.Count == 4 => ShapePath.Bezier(pts[0], pts[1], pts[2], pts[3]),
            ShapeKind.Bezier when pts.Count == 2 => ShapePath.Line(pts[0], pts[1]),
            ShapeKind.Rectangle when pts.Count >= 2 && pts[0].X != pts[1].X && pts[0].Y != pts[1].Y => ShapePath.Rectangle(pts[0], pts[1]),
            ShapeKind.Ellipse when pts.Count >= 2 && pts[0].X != pts[1].X && pts[0].Y != pts[1].Y => ShapePath.Ellipse(pts[0], pts[1]),
            _ => null,
        };
        return result is { Count: >= 2 } ? result : null;
    }

    /// <summary>形を確定して、今のブラシでなぞる。途中でなければ何もしない。</summary>
    public void CommitShape()
    {
        if (!IsShaping) return;
        var points = ShapeStrokePoints();
        ResetShape();
        if (points is null) return;
        _strokeHasPressure = false;
        ApplyPressureSize(1f);
        if (_doc.StrokePath(_brush, points, 0.6f)) UpdateUndoButtons();
        _brush.RadiusPixels = (float)_size;
    }

    public void CancelShape() => ResetShape();

    private void ResetShape()
    {
        _shapePoints.Clear();
        _shapeHover = null;
        _bezierStep = 0;
        var captured = _shapeDragging && InputLayer.IsMouseCaptured;
        _shapeDragging = false;
        if (captured) InputLayer.ReleaseMouseCapture();
        UpdateShapePreview();
    }

    /// <summary>下書きを描き直す。線の太さと色は、確定したときのブラシに合わせる。</summary>
    private void UpdateShapePreview()
    {
        if (!IsShaping)
        {
            ShapePreview.Visibility = Visibility.Collapsed;
            ShapeGuide.Visibility = Visibility.Collapsed;
            return;
        }
        var pts = _shapeHover is { } hover ? [.. _shapePoints, hover] : _shapePoints;
        var figure = new PathFigure { StartPoint = pts[0] };
        switch (_shapeKind)
        {
            case ShapeKind.Rectangle when pts.Count >= 2:
                figure.Segments.Add(new PolyLineSegment(
                    [new Point(pts[1].X, pts[0].Y), pts[1], new Point(pts[0].X, pts[1].Y)], true));
                figure.IsClosed = true;
                break;
            case ShapeKind.Ellipse when pts.Count >= 2:
                figure.StartPoint = new Point(pts[0].X, (pts[0].Y + pts[1].Y) / 2);
                var size = new Size(Math.Abs(pts[1].X - pts[0].X) / 2, Math.Abs(pts[1].Y - pts[0].Y) / 2);
                var other = new Point(pts[1].X, figure.StartPoint.Y);
                figure.Segments.Add(new ArcSegment(other, size, 0, false, SweepDirection.Clockwise, true));
                figure.Segments.Add(new ArcSegment(figure.StartPoint, size, 0, false, SweepDirection.Clockwise, true));
                break;
            case ShapeKind.Bezier when pts.Count == 4:
                figure.Segments.Add(new BezierSegment(pts[1], pts[2], pts[3], true));
                break;
            default:
                figure.Segments.Add(new PolyLineSegment(pts.Skip(1), true));
                break;
        }
        ShapePreview.Data = new PathGeometry([figure]);
        ShapePreview.Stroke = new SolidColorBrush(_color);
        ShapePreview.StrokeThickness = Math.Max(1, _size * 2);
        ShapePreview.Visibility = Visibility.Visible;

        // ベジェ曲線は、制御点と両端を結ぶ線を点線で出す
        if (_shapeKind == ShapeKind.Bezier && pts.Count == 4)
        {
            var guide = new PathGeometry();
            guide.Figures.Add(new PathFigure(pts[0], [new LineSegment(pts[1], true)], false));
            guide.Figures.Add(new PathFigure(pts[3], [new LineSegment(pts[2], true)], false));
            ShapeGuide.Data = guide;
            ShapeGuide.StrokeThickness = Math.Max(1, 1 / Math.Max(0.05, _zoom));
            ShapeGuide.Visibility = Visibility.Visible;
        }
        else
        {
            ShapeGuide.Visibility = Visibility.Collapsed;
        }
    }
}
