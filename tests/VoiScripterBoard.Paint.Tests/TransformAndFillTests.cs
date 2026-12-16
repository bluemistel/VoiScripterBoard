using System.Windows;
using System.Windows.Media;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

/// <summary>選んだ範囲の反転・回転・自由変形と、塗りつぶし。</summary>
public class TransformAndFillTests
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

    /// <summary>不透明な黒の画素を置く。</summary>
    private static void Put(PaintLayer layer, int x, int y, int w = 1, int h = 1)
    {
        var raw = new ushort[w * h * 4];
        for (var i = 3; i < raw.Length; i += 4) raw[i] = ClipPixels.One;
        layer.Surface.WriteRaw(new Int32Rect(x, y, w, h), raw);
        layer.Refresh(new Int32Rect(x, y, w, h));
    }

    private static ushort Alpha(PaintLayer layer, int x, int y) => layer.Surface.ReadRaw(new Int32Rect(x, y, 1, 1), fromBackup: false)[3];

    private static ushort Red(PaintLayer layer, int x, int y) => layer.Surface.ReadRaw(new Int32Rect(x, y, 1, 1), fromBackup: false)[0];

    [Fact]
    public void ClipPixels_flip_and_rotate_move_pixels_exactly()
    {
        // 3×2 で、左上だけ不透明
        var raw = new ushort[3 * 2 * 4];
        raw[3] = ClipPixels.One;
        var p = new ClipPixels(3, 2, raw);

        var h = p.FlipHorizontal();
        Assert.Equal(ClipPixels.One, h.Raw[(0 * 3 + 2) * 4 + 3]);
        var v = p.FlipVertical();
        Assert.Equal(ClipPixels.One, v.Raw[(1 * 3 + 0) * 4 + 3]);

        var cw = p.Rotate90(clockwise: true);
        Assert.Equal((2, 3), (cw.Width, cw.Height));
        Assert.Equal(ClipPixels.One, cw.Raw[(0 * 2 + 1) * 4 + 3]); // 右上へ
        var ccw = p.Rotate90(clockwise: false);
        Assert.Equal(ClipPixels.One, ccw.Raw[(2 * 2 + 0) * 4 + 3]); // 左下へ
        // 4回回すと元に戻る
        var back = cw.Rotate90(true).Rotate90(true).Rotate90(true);
        Assert.Equal(p.Raw, back.Raw);
    }

    [Fact]
    public void Flip_selection_mirrors_inside_the_selection_and_is_one_undo() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(40, 20);
        var layer = doc.ActiveLayer!;
        Put(layer, 10, 5);
        doc.Select(new Int32Rect(10, 0, 10, 20));
        Assert.True(doc.FlipFloating(horizontal: true));
        doc.CommitFloating();
        Assert.Equal(0, Alpha(layer, 10, 5));
        Assert.Equal(ClipPixels.One, Alpha(layer, 19, 5));
        doc.Undo();
        Assert.Equal(ClipPixels.One, Alpha(layer, 10, 5));
        Assert.Equal(0, Alpha(layer, 19, 5));
    });

    [Fact]
    public void Flip_without_selection_uses_the_whole_layer() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(40, 20);
        var layer = doc.ActiveLayer!;
        Put(layer, 0, 0);
        Assert.True(doc.FlipFloating(horizontal: false));
        doc.CommitFloating();
        Assert.Equal(ClipPixels.One, Alpha(layer, 0, 19));
    });

    [Fact]
    public void Rotate90_keeps_the_center() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(100, 100);
        Put(doc.ActiveLayer!, 20, 40, 40, 20);
        doc.Select(new Int32Rect(20, 40, 40, 20));
        Assert.True(doc.RotateFloating90(clockwise: true));
        var b = doc.Floating!.Bounds;
        Assert.Equal(new Rect(30, 30, 20, 40), b);
    });

    [Fact]
    public void Free_rotation_is_drawn_once_on_commit() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(100, 100);
        var layer = doc.ActiveLayer!;
        Put(layer, 40, 48, 20, 4); // 横長の棒
        doc.Select(new Int32Rect(40, 48, 20, 4));
        Assert.True(doc.LiftSelection());
        // 何度角度を変えても、元の画素は変わらない
        for (var a = 0; a <= 90; a += 15) doc.SetFloatingTransform(doc.Floating!.Bounds, a);
        Assert.Equal(20, doc.Floating!.Pixels.Width);
        doc.CommitFloating();
        // 縦の棒になる
        Assert.True(Alpha(layer, 50, 42) > ClipPixels.One / 2);
        Assert.True(Alpha(layer, 50, 57) > ClipPixels.One / 2);
        Assert.Equal(0, Alpha(layer, 42, 50));
    });

    [Fact]
    public void Fill_stops_at_lines_and_goes_under_them() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(60, 40);
        var lines = doc.ActiveLayer!;
        // 線画レイヤーに四角い枠 (10,10)-(30,30)
        Put(lines, 10, 10, 21, 1);
        Put(lines, 10, 30, 21, 1);
        Put(lines, 10, 10, 1, 21);
        Put(lines, 30, 10, 1, 21);
        var color = doc.AddLayer("色");
        doc.ActiveLayer = color;

        Assert.True(doc.Fill(20, 20, Colors.Red));
        Assert.Equal(ClipPixels.One, Alpha(color, 20, 20));
        Assert.Equal(ClipPixels.One, Red(color, 20, 20));
        // 線の下まで（2px 広げる）は塗るが、枠の外は塗らない
        Assert.Equal(ClipPixels.One, Alpha(color, 10, 20));
        Assert.Equal(0, Alpha(color, 5, 20));
        Assert.Equal(0, Alpha(color, 45, 20));
        // 線画レイヤーは変えない
        Assert.Equal(0, Alpha(lines, 20, 20));

        doc.Undo();
        Assert.Equal(0, Alpha(color, 20, 20));
    });

    [Fact]
    public void Fill_only_inside_the_selection() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(60, 40);
        doc.Select(new Int32Rect(0, 0, 20, 40));
        Assert.True(doc.Fill(5, 5, Colors.Blue, expand: 0));
        Assert.Equal(ClipPixels.One, Alpha(doc.ActiveLayer!, 19, 30));
        Assert.Equal(0, Alpha(doc.ActiveLayer!, 20, 30));
    });
}
