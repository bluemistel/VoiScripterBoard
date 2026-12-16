using System.Windows;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

/// <summary>範囲選択・切り取り・コピー・貼り付け・移動。</summary>
public class SelectionTests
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

    /// <summary>赤い四角（x0..x0+w, y0..y0+h）を描いた 200×100 の絵。</summary>
    private static PaintDocument WithRedSquare(int x0 = 10, int y0 = 10, int w = 20, int h = 20)
    {
        var doc = PaintDocument.CreateBlank(200, 100);
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i + 2] = 255;
            px[i + 3] = 255;
        }
        doc.ActiveLayer!.Surface.WriteBgra(new Int32Rect(x0, y0, w, h), px, w * 4);
        doc.ActiveLayer.RefreshAll();
        return doc;
    }

    private static byte Alpha(PaintDocument doc, int x, int y)
    {
        var px = new byte[4];
        doc.ActiveLayer!.Surface.ReadBgra(new Int32Rect(x, y, 1, 1), px, 4);
        return px[3];
    }

    [Fact]
    public void Polygon_mask_covers_pixel_centers_inside()
    {
        // 直角三角形 (0,0)-(10,0)-(0,10)
        var (rect, mask) = PaintDocument.PolygonMask([new(0, 0), new(10, 0), new(0, 10)], 100, 100);
        Assert.Equal(new Int32Rect(0, 0, 11, 11), rect);
        Assert.NotNull(mask);
        Assert.True(mask[0 * 11 + 0]);   // 左上の角
        Assert.True(mask[0 * 11 + 8]);
        Assert.False(mask[9 * 11 + 9]);  // 斜辺の外
        Assert.Equal(45, mask.Count(m => m)); // 中心が三角形の内側にある画素 = 9+8+…+1

        // キャンバスの外は含めない・点が足りなければ選べない
        var (clipped, _) = PaintDocument.PolygonMask([new(-50, -50), new(5, -50), new(5, 5), new(-50, 5)], 100, 100);
        Assert.Equal(new Int32Rect(0, 0, 6, 6), clipped);
        Assert.True(PaintDocument.PolygonMask([new(0, 0), new(5, 5)], 100, 100).Rect.IsEmpty);
    }

    [Fact]
    public void Cut_and_paste_moves_pixels_with_one_undo_each() => RunSta(() =>
    {
        using var doc = WithRedSquare();
        doc.Select(new Int32Rect(5, 5, 30, 30));
        var clip = doc.CutSelection();
        Assert.NotNull(clip);
        Assert.Equal(30, clip.Width);
        Assert.False(clip.IsBlank());
        Assert.Equal(0, Alpha(doc, 15, 15));

        Assert.True(doc.PasteFloating(clip, new Point(100, 50)));
        Assert.True(doc.IsFloating);
        doc.MoveFloating(new Vector(10, 0));
        doc.CommitFloating();
        Assert.False(doc.IsFloating);
        Assert.Equal(255, Alpha(doc, 120, 60));  // (10,10) の四角が (110,50)+(5,5) に
        Assert.Equal(0, Alpha(doc, 112, 52));
        Assert.Equal(new Int32Rect(110, 50, 30, 30), doc.SelectionRect);

        doc.Undo(); // 貼り付けを戻す
        Assert.Equal(0, Alpha(doc, 120, 60));
        doc.Undo(); // 切り取りを戻す
        Assert.Equal(255, Alpha(doc, 15, 15));
    });

    [Fact]
    public void Lifting_moves_the_selection_and_cancel_puts_it_back() => RunSta(() =>
    {
        using var doc = WithRedSquare();
        doc.Select(new Int32Rect(10, 10, 20, 20));
        Assert.True(doc.LiftSelection());
        Assert.Equal(0, Alpha(doc, 15, 15)); // 持ち上げると元の場所は空く

        doc.Undo(); // 動かしている途中の「元に戻す」は持ち上げる前に戻す
        Assert.False(doc.IsFloating);
        Assert.Equal(255, Alpha(doc, 15, 15));
        Assert.False(doc.CanUndo);

        Assert.True(doc.LiftSelection());
        doc.MoveFloating(new Vector(50, 20));
        doc.CommitFloating();
        Assert.Equal(0, Alpha(doc, 15, 15));
        Assert.Equal(255, Alpha(doc, 65, 35));
        doc.Undo(); // 移動は1回で戻る
        Assert.Equal(255, Alpha(doc, 15, 15));
        Assert.Equal(0, Alpha(doc, 65, 35));
    });

    [Fact]
    public void Duplicate_keeps_the_source_and_scaling_resizes() => RunSta(() =>
    {
        using var doc = WithRedSquare();
        doc.Select(new Int32Rect(10, 10, 20, 20));
        Assert.True(doc.LiftSelection(keepSource: true));
        doc.SetFloatingBounds(new Rect(100, 20, 40, 40)); // 2倍にして置く
        doc.CommitFloating();
        Assert.Equal(255, Alpha(doc, 15, 15));   // 元は残る
        Assert.Equal(255, Alpha(doc, 102, 22));
        Assert.Equal(255, Alpha(doc, 137, 57));
        Assert.Equal(0, Alpha(doc, 145, 30));
        Assert.Equal(new Int32Rect(100, 20, 40, 40), doc.SelectionRect);
    });

    [Fact]
    public void Lasso_only_takes_pixels_inside_the_shape() => RunSta(() =>
    {
        using var doc = WithRedSquare(0, 0, 40, 40);
        // 左上半分の三角形だけ選ぶ
        doc.SelectPolygon([new(0, 0), new(40, 0), new(0, 40)]);
        var clip = doc.CopySelection()!;
        doc.EraseSelection();
        Assert.Equal(0, Alpha(doc, 5, 5));
        Assert.Equal(255, Alpha(doc, 35, 35)); // 三角形の外は残る

        var bgra = clip.ToBgra();
        Assert.Equal(255, bgra.Pixels[(5 * clip.Width + 5) * 4 + 3]);
        Assert.Equal(0, bgra.Pixels[(35 * clip.Width + 35) * 4 + 3]);
    });

    [Fact]
    public void Images_round_trip_through_bgra() => RunSta(() =>
    {
        var px = new ImageIo.PixelData(2, 1, [10, 20, 30, 255, 0, 0, 64, 128]);
        var clip = ClipPixels.FromBgra(px);
        Assert.Equal(px.Pixels, clip.ToBgra().Pixels);
    });
}
