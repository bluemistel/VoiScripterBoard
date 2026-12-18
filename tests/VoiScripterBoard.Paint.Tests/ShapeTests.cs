using System.Windows;
using System.Windows.Media;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

/// <summary>図形ツール: 図形の線を点の列にする処理と、ブラシでなぞる処理。</summary>
public class ShapeTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    private static void AssertSpacing(IReadOnlyList<Point> points)
    {
        for (var i = 1; i < points.Count; i++)
            Assert.True((points[i] - points[i - 1]).Length <= ShapePath.Step + 1e-6, $"点 {i} の間隔が広い");
    }

    [Fact]
    public void Line_and_polyline_keep_the_end_points_and_spacing()
    {
        var line = ShapePath.Line(new Point(10, 10), new Point(110, 10));
        Assert.Equal(new Point(10, 10), line[0]);
        Assert.Equal(new Point(110, 10), line[^1]);
        AssertSpacing(line);

        var poly = ShapePath.Polyline([new Point(0, 0), new Point(50, 0), new Point(50, 0), new Point(50, 40)]);
        Assert.Equal(new Point(50, 40), poly[^1]);
        Assert.Contains(new Point(50, 0), poly);   // 角の点を通る
        AssertSpacing(poly);
    }

    [Fact]
    public void Rectangle_and_ellipse_are_closed()
    {
        var rect = ShapePath.Rectangle(new Point(20, 30), new Point(120, 90));
        Assert.Equal(rect[0], rect[^1]);
        foreach (var corner in new[] { new Point(120, 30), new Point(120, 90), new Point(20, 90) }) Assert.Contains(corner, rect);
        AssertSpacing(rect);

        var ellipse = ShapePath.Ellipse(new Point(0, 0), new Point(200, 100));
        Assert.True((ellipse[0] - ellipse[^1]).Length < 1e-6);
        // どの点も楕円 (x-100)²/100² + (y-50)²/50² = 1 の上にある
        Assert.All(ellipse, p => Assert.InRange(Math.Pow((p.X - 100) / 100, 2) + Math.Pow((p.Y - 50) / 50, 2), 0.999, 1.001));
        AssertSpacing(ellipse);
    }

    [Fact]
    public void Bezier_starts_and_ends_at_the_end_points()
    {
        var curve = ShapePath.Bezier(new Point(0, 0), new Point(0, 100), new Point(100, 100), new Point(100, 0));
        Assert.Equal(new Point(0, 0), curve[0]);
        Assert.True((curve[^1] - new Point(100, 0)).Length < 1e-6);
        // 真ん中は制御点のほうへ曲がる（t = 0.5 で y = 75）
        Assert.Contains(curve, p => Math.Abs(p.X - 50) < 1.5 && Math.Abs(p.Y - 75) < 1.5);
        AssertSpacing(curve);
    }

    [Fact]
    public void Shift_snaps_angles_and_makes_squares()
    {
        var snapped = ShapePath.SnapAngle(new Point(0, 0), new Point(100, 3));
        Assert.Equal(0, snapped.Y, 6);
        Assert.Equal(Math.Sqrt(100 * 100 + 3 * 3), snapped.X, 6);
        var diagonal = ShapePath.SnapAngle(new Point(0, 0), new Point(100, 95));
        Assert.Equal(diagonal.X, diagonal.Y, 6);

        Assert.Equal(new Point(80, 80), ShapePath.Square(new Point(0, 0), new Point(80, 30)));
        Assert.Equal(new Point(-50, 50), ShapePath.Square(new Point(0, 0), new Point(-50, 20)));
    }

    [Fact]
    public void StrokePath_draws_the_outline_as_one_undo_step() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(300, 200);
        using var brush = new MyPaintBrush();
        brush.SetColor(Colors.Black);
        brush.RadiusPixels = 3;
        var tracking = brush["slow_tracking"];

        Assert.True(doc.StrokePath(brush, ShapePath.Rectangle(new Point(50, 50), new Point(250, 150)), 0.6f));
        var layer = doc.ActiveLayer!;
        ushort Alpha(int x, int y) => layer.Surface.ReadRaw(new Int32Rect(x, y, 1, 1), fromBackup: false)[3];

        // 4つの辺の上には描かれ、内側と外側には描かれない
        Assert.True(Alpha(150, 50) > ClipPixels.One / 2, $"(150,50) {Alpha(150, 50)}");
        Assert.True(Alpha(250, 100) > ClipPixels.One / 2, $"(250,100) {Alpha(250, 100)}");
        Assert.True(Alpha(150, 150) > ClipPixels.One / 2, $"(150,150) {Alpha(150, 150)}");
        Assert.True(Alpha(50, 100) > ClipPixels.One / 2, $"(50,100) {Alpha(50, 100)}");
        // 手ぶれ補正を切っても、角まで届く
        Assert.True(Alpha(250, 150) > ClipPixels.One / 4, $"(250,150) {Alpha(250, 150)}");
        Assert.Equal(0, Alpha(150, 100));
        Assert.Equal(0, Alpha(10, 10));
        // ブラシの手ぶれ補正は元の値に戻っている
        Assert.Equal(tracking, brush["slow_tracking"]);

        Assert.True(doc.CanUndo);
        doc.Undo();
        Assert.Equal(0, Alpha(150, 50));
        Assert.False(doc.CanUndo);
    });

    [Fact]
    public void StrokePath_does_not_draw_on_a_hidden_layer() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(100, 100);
        using var brush = new MyPaintBrush();
        doc.ActiveLayer!.IsVisible = false;
        Assert.False(doc.StrokePath(brush, ShapePath.Line(new Point(10, 10), new Point(90, 90)), 0.6f));
        Assert.False(doc.CanUndo);
    });
}
