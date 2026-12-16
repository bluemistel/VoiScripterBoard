using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

/// <summary>ほかのソフトで描いた画像の取り込み。</summary>
public class ImageImportTests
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

    private static BitmapSource Solid(int w, int h, Color color)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = color.B;
            px[i + 1] = color.G;
            px[i + 2] = color.R;
            px[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static byte Alpha(ImageIo.PixelData d, int x, int y) => d.Pixels[(y * d.Width + x) * 4 + 3];
    private static byte Red(ImageIo.PixelData d, int x, int y) => d.Pixels[(y * d.Width + x) * 4 + 2];

    [Theory]
    [InlineData(1920, 1080, 1920, 1080)] // 16:9 はそのまま
    [InlineData(1366, 768, 1920, 1080)]  // ほぼ 16:9 は画面の比にそろえて拡大
    [InlineData(960, 540, 1920, 1080)]   // 小さい絵は画面いっぱいまで拡大
    [InlineData(3840, 2160, 3840, 2160)] // 大きい絵は解像度を保つ（ズーム用）
    [InlineData(3000, 1000, 3240, 1080)] // 横長はパン用の横長キャンバス
    [InlineData(1600, 1200, 1920, 1440)] // 4:3 は縦に余る（カメラ枠で切り取る）
    [InlineData(1000, 1000, 1920, 1920)]
    [InlineData(40000, 1000, 16384, 410)] // 大きすぎる絵は上限に収める
    public void Canvas_covers_the_screen_and_keeps_aspect(int iw, int ih, int cw, int ch)
    {
        Assert.Equal((cw, ch), ImageImport.CanvasSizeFor(iw, ih, 1920, 1080));
    }

    [Fact]
    public void Fit_scales_and_centers_without_overflowing() => RunSta(() =>
    {
        var data = ImageImport.Fit(Solid(100, 50, Colors.Red), 200, 200);
        Assert.Equal(200, data.Width);
        // 200×100 に拡大され、上下に 50px ずつ透明が残る
        Assert.Equal(0, Alpha(data, 100, 20));
        Assert.Equal(0, Alpha(data, 100, 180));
        Assert.Equal(255, Alpha(data, 100, 100));
        Assert.Equal(255, Red(data, 100, 100));
        Assert.Equal(255, Alpha(data, 2, 60));
    });

    [Fact]
    public void Fit_at_same_scale_copies_pixels_into_the_middle() => RunSta(() =>
    {
        var data = ImageImport.Fit(Solid(100, 50, Colors.Red), 300, 50);
        Assert.Equal(0, Alpha(data, 99, 25));
        Assert.Equal(255, Alpha(data, 100, 25));
        Assert.Equal(255, Alpha(data, 199, 25));
        Assert.Equal(0, Alpha(data, 200, 25));
    });

    [Fact]
    public void Load_rotates_jpeg_by_exif_orientation() => RunSta(() =>
    {
        // 横 80 × 縦 40 で保存し「右に 90° 回して見る」（Orientation=6）の印を付ける
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Solid(80, 40, Colors.Green), null, meta, null));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        ms.Position = 0;

        var image = ImageImport.Load(ms);
        Assert.Equal(40, image.PixelWidth);
        Assert.Equal(80, image.PixelHeight);
    });

    [Fact]
    public void Document_from_image_has_image_layer_under_an_empty_drawing_layer() => RunSta(() =>
    {
        using var doc = PaintDocument.FromImage(Solid(1920, 1080, Colors.Red), 1920, 1080, "背景");
        Assert.Equal(["背景", "線画"], doc.Layers.Select(l => l.Name));
        Assert.Same(doc.Layers[1], doc.ActiveLayer);
        Assert.False(doc.IsDirty);

        var flat = doc.Flatten();
        var px = new byte[4];
        new FormatConvertedBitmap(flat, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(960, 540, 1, 1), px, 4, 0);
        Assert.True(px[2] > 240 && px[1] < 15 && px[0] < 15, $"赤のはず: {px[2]},{px[1]},{px[0]}");
    });

    [Fact]
    public void Image_files_are_recognized_by_extension()
    {
        Assert.True(ImageImport.IsImageFile(@"C:\a\b.PNG"));
        Assert.True(ImageImport.IsImageFile("x.jpeg"));
        Assert.False(ImageImport.IsImageFile("voice.wav"));
        Assert.False(ImageImport.IsImageFile("drawing.clip"));
    }
}
