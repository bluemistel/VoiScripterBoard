using System.Windows;

namespace VoiScripterBoard.Paint;

/// <summary>図形ツールの種類。</summary>
public enum ShapeKind { Line, Polyline, Bezier, Rectangle, Ellipse }

/// <summary>
/// 図形の線を、ブラシでなぞる点の列にする。点の間隔は <see cref="Step"/> px 以下にそろえる
/// （libmypaint は点と点の間を補間するが、間隔が広いと速度で太さが変わるブラシが細くなるため）。
/// </summary>
public static class ShapePath
{
    public const double Step = 2.0;

    public static List<Point> Line(Point a, Point b) => Densify([a, b]);

    public static List<Point> Polyline(IReadOnlyList<Point> points) => Densify(points);

    /// <summary>3次ベジェ曲線（p0 → p3、制御点 c1・c2）。</summary>
    public static List<Point> Bezier(Point p0, Point c1, Point c2, Point p3)
    {
        var approx = (p0 - c1).Length + (c1 - c2).Length + (c2 - p3).Length;
        var n = Math.Max(8, (int)Math.Ceiling(approx / Step));
        var points = new List<Point>(n + 1);
        for (var i = 0; i <= n; i++)
        {
            var t = (double)i / n;
            var u = 1 - t;
            points.Add(new Point(
                u * u * u * p0.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * p3.X,
                u * u * u * p0.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * p3.Y));
        }
        return Densify(points);
    }

    /// <summary>a と b を対角にする四角形。始点に戻って閉じる。</summary>
    public static List<Point> Rectangle(Point a, Point b) =>
        Densify([a, new Point(b.X, a.Y), b, new Point(a.X, b.Y), a]);

    /// <summary>a と b を対角にする四角形に内接する楕円。始点に戻って閉じる。</summary>
    public static List<Point> Ellipse(Point a, Point b)
    {
        var cx = (a.X + b.X) / 2;
        var cy = (a.Y + b.Y) / 2;
        var rx = Math.Abs(b.X - a.X) / 2;
        var ry = Math.Abs(b.Y - a.Y) / 2;
        // 周の長さ（ラマヌジャンの近似）から点の数を決める
        var h = Math.Pow(rx - ry, 2) / Math.Max(1e-9, Math.Pow(rx + ry, 2));
        var perimeter = Math.PI * (rx + ry) * (1 + 3 * h / (10 + Math.Sqrt(4 - 3 * h)));
        var n = Math.Max(24, (int)Math.Ceiling(perimeter / Step));
        var points = new List<Point>(n + 1);
        for (var i = 0; i <= n; i++)
        {
            var t = 2 * Math.PI * i / n;
            points.Add(new Point(cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)));
        }
        // 角度で等分すると、細長い楕円では点の間隔が場所によって広がるため、間を埋める
        return Densify(points);
    }

    /// <summary>a から b への向きを angleStep 度ごとにそろえる（Shift で水平・垂直・斜めの線を引く）。</summary>
    public static Point SnapAngle(Point a, Point b, double angleStep = 15)
    {
        var v = b - a;
        if (v.Length < 1e-9) return b;
        var step = angleStep * Math.PI / 180;
        var angle = Math.Round(Math.Atan2(v.Y, v.X) / step) * step;
        return new Point(a.X + v.Length * Math.Cos(angle), a.Y + v.Length * Math.Sin(angle));
    }

    /// <summary>a と b を対角にする四角形を正方形にする（Shift で正方形・正円を描く）。長いほうの辺に合わせる。</summary>
    public static Point Square(Point a, Point b)
    {
        var size = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        return new Point(a.X + (b.X >= a.X ? size : -size), a.Y + (b.Y >= a.Y ? size : -size));
    }

    /// <summary>点と点の間が Step px を超えないように、間に点を足す。同じ位置の点は1つにする。</summary>
    public static List<Point> Densify(IReadOnlyList<Point> points)
    {
        var result = new List<Point>();
        if (points.Count == 0) return result;
        result.Add(points[0]);
        for (var i = 1; i < points.Count; i++)
        {
            var from = result[^1];
            var to = points[i];
            var length = (to - from).Length;
            if (length < 1e-6) continue;
            var n = (int)Math.Ceiling(length / Step);
            for (var k = 1; k <= n; k++) result.Add(from + (to - from) * ((double)k / n));
        }
        return result;
    }
}
