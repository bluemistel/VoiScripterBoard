using System.IO;
using System.Windows;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

/// <summary>vsb_mypaint.dll（libmypaint）を実際に呼ぶスモークテスト。</summary>
public class PaintSmokeTests
{
    private static MyPaintBrush PencilBrush()
    {
        var brush = new MyPaintBrush();
        var preset = BrushLibrary.Load().First(p => p.Name == "鉛筆 2B");
        Assert.True(brush.Load(preset.Json));
        brush.SetColor(System.Windows.Media.Colors.Black);
        brush.RadiusPixels = 4;
        return brush;
    }

    private static void Draw(PaintDocument doc, MyPaintBrush brush)
    {
        doc.BeginStroke(brush, 100, 100);
        for (var i = 1; i <= 40; i++) doc.StrokeTo(brush, 100 + i * 5, 100 + i * 2, 0.8f, 0, 0, 0.01);
        doc.EndStroke();
    }

    private static int OpaquePixels(PaintLayer layer)
    {
        var px = new byte[layer.Surface.Width * layer.Surface.Height * 4];
        layer.Surface.ReadBgra(new Int32Rect(0, 0, layer.Surface.Width, layer.Surface.Height), px, layer.Surface.Width * 4);
        var n = 0;
        for (var i = 3; i < px.Length; i += 4) if (px[i] > 0) n++;
        return n;
    }

    private static long AlphaSum(PaintLayer layer)
    {
        var px = new byte[layer.Surface.Width * layer.Surface.Height * 4];
        layer.Surface.ReadBgra(new Int32Rect(0, 0, layer.Surface.Width, layer.Surface.Height), px, layer.Surface.Width * 4);
        long sum = 0;
        for (var i = 3; i < px.Length; i += 4) sum += px[i];
        return sum;
    }

    [Fact]
    public void Second_stroke_does_not_connect_to_previous_one()
    {
        using var brush = PencilBrush();
        using var doc = PaintDocument.CreateBlank(640, 360);
        Draw(doc, brush); // (100,100)→(300,180)
        // 離れた場所に短い線を引く。前の終点からつながる線が出ないこと
        doc.BeginStroke(brush, 500, 300);
        for (var i = 1; i <= 10; i++) doc.StrokeTo(brush, 500 + i * 3, 300, 0.8f, 0, 0, 0.01);
        doc.EndStroke();

        var layer = doc.ActiveLayer!;
        var px = new byte[640 * 360 * 4];
        layer.Surface.ReadBgra(new Int32Rect(0, 0, 640, 360), px, 640 * 4);
        // 2本の間（x=400, y=200〜280）は塗られていない
        for (var y = 200; y < 280; y++) Assert.Equal(0, px[(y * 640 + 400) * 4 + 3]);
        // 左上の原点付近も塗られていない
        Assert.Equal(0, px[(10 * 640 + 10) * 4 + 3]);
    }

    [Fact]
    public void Brush_presets_are_bundled()
    {
        var presets = BrushLibrary.Load();
        Assert.True(presets.Count >= 10);
        Assert.Contains(presets, p => p.IsEraser);
    }

    [Fact]
    public void Stroke_paints_and_undo_restores()
    {
        using var brush = PencilBrush();
        using var doc = PaintDocument.CreateBlank(640, 360);
        var layer = doc.ActiveLayer!;

        Draw(doc, brush);
        var painted = OpaquePixels(layer);
        Assert.True(painted > 100, $"painted={painted}");
        Assert.True(doc.CanUndo);

        doc.Undo();
        Assert.Equal(0, OpaquePixels(layer));
        doc.Redo();
        Assert.Equal(painted, OpaquePixels(layer));
    }

    [Fact]
    public void Eraser_removes_paint()
    {
        using var brush = PencilBrush();
        using var doc = PaintDocument.CreateBlank(640, 360);
        Draw(doc, brush);
        var before = AlphaSum(doc.ActiveLayer!);
        Assert.True(before > 0);

        using var eraser = new MyPaintBrush();
        Assert.True(eraser.Load(BrushLibrary.Load().First(p => p.IsEraser).Json));
        eraser.RadiusPixels = 30;
        Draw(doc, eraser);
        var after = AlphaSum(doc.ActiveLayer!);
        Assert.True(after < before / 4, $"before={before} after={after}");
    }

    [Fact]
    public void Resize_keeps_paint_at_anchor_and_save_load_round_trips()
    {
        using var brush = PencilBrush();
        using var doc = PaintDocument.CreateBlank(640, 360);
        Draw(doc, brush);
        var painted = OpaquePixels(doc.ActiveLayer!);

        doc.Resize(1280, 360, 0, 0.5);
        Assert.Equal(1280, doc.ActiveLayer!.Surface.Width);
        Assert.Equal(painted, OpaquePixels(doc.ActiveLayer!));

        var dir = Path.Combine(Path.GetTempPath(), "vsb-paint-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = doc.SaveLayers(dir);
            var flat = doc.Flatten();
            Assert.Equal(1280, flat.PixelWidth);
            using var loaded = PaintDocument.Load(1280, 360, files);
            Assert.Equal(painted, OpaquePixels(loaded.Layers[0]));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Resize_with_offset_moves_and_crops()
    {
        using var doc = PaintDocument.CreateBlank(100, 50);
        var surface = doc.ActiveLayer!.Surface;
        surface.WriteBgra(new Int32Rect(10, 10, 1, 1), [0, 0, 255, 255], 4);   // 赤い点 (10,10)

        // 左に 30、上に 20 広げる → 点は (40,30) へ
        doc.ResizeWithOffset(130, 70, 30, 20);
        Assert.Equal((130, 70), (doc.Width, doc.Height));
        Assert.Equal(255, Pixel(doc, 40, 30)[2]);
        Assert.Equal(0, Pixel(doc, 10, 10)[3]);

        // 左を 35 削る → 点は (5,30)。さらに 10 削ると点は落ちる
        doc.ResizeWithOffset(95, 70, -35, 0);
        Assert.Equal(255, Pixel(doc, 5, 30)[2]);
        doc.ResizeWithOffset(85, 70, -10, 0);
        Assert.Equal(0, OpaquePixels(doc.ActiveLayer!));
    }

    private static byte[] Pixel(PaintDocument doc, int x, int y)
    {
        var px = new byte[4];
        doc.ActiveLayer!.Surface.ReadBgra(new Int32Rect(x, y, 1, 1), px, 4);
        return px;
    }
}
