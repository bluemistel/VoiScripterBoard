using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.Paint;

/// <summary>
/// ほかのソフトで描いた画像を PICTURE に取り込む。
/// 画像は WPF（WIC）で読める形式（PNG / JPEG / BMP / GIF / TIFF など）に対応する。
/// </summary>
public static class ImageImport
{
    /// <summary>取り込める画像の拡張子（ドロップの受け付け判定に使う）。</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff",
        ".webp", ".heic", ".heif", ".avif", ".jxr", ".wdp", ".hdp", ".ico",
    };

    public const int MaxCanvasSide = 16384;

    public static bool IsImageFile(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// 画像ファイルを読み込む。JPEG の回転情報（Exif Orientation）があれば向きを直す。
    /// 読めない形式なら NotSupportedException / FileFormatException などを投げる。
    /// </summary>
    public static BitmapSource Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    /// <summary>画像のデータ（クリップボードの PNG など）を読み込む。</summary>
    public static BitmapSource Load(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        frame = ApplyOrientation(frame, ReadOrientation(decoder.Frames[0]));
        if (frame.CanFreeze) frame.Freeze();
        return frame;
    }

    private static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort o) return o;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // メタデータを読めない形式は向きの補正をしない
        }
        return 1;
    }

    private static BitmapSource ApplyOrientation(BitmapSource src, int orientation)
    {
        Transform? t = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => null,
        };
        return t is null ? src : new TransformedBitmap(src, t);
    }

    /// <summary>
    /// 新しい絵として取り込むときのキャンバスサイズ。
    /// 画面（baseW×baseH）を覆う大きさを下限として、それより大きい画像は解像度を保つ
    /// （ズームしても粗くならないように）。16:9 でない画像は縦横比を保ち、パン用の絵になる。
    /// </summary>
    public static (int Width, int Height) CanvasSizeFor(int imageWidth, int imageHeight, int baseWidth, int baseHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0) return (baseWidth, baseHeight);
        // 画面とほぼ同じ縦横比（丸め誤差程度）なら、ちょうど画面の比にそろえる
        var aspect = (double)imageWidth / imageHeight;
        var baseAspect = (double)baseWidth / baseHeight;
        if (Math.Abs(aspect / baseAspect - 1) < 0.005)
        {
            var k = Math.Max(1.0, (double)imageWidth / baseWidth);
            k = Math.Min(k, (double)MaxCanvasSide / Math.Max(baseWidth, baseHeight));
            return ((int)Math.Round(baseWidth * k), (int)Math.Round(baseHeight * k));
        }

        var scale = Math.Max(1.0, Math.Max((double)baseWidth / imageWidth, (double)baseHeight / imageHeight));
        var w = imageWidth * scale;
        var h = imageHeight * scale;
        var shrink = Math.Min(1.0, MaxCanvasSide / Math.Max(w, h));
        return (Math.Max(1, (int)Math.Round(w * shrink)), Math.Max(1, (int)Math.Round(h * shrink)));
    }

    /// <summary>
    /// 画像を width×height の透明な面に、縦横比を保って収まるよう（はみ出さないよう）中央に置く。
    /// 戻り値は Pbgra32（プリマルチプライド BGRA）の画素。
    /// </summary>
    public static ImageIo.PixelData Fit(BitmapSource image, int width, int height)
    {
        var scale = Math.Min((double)width / image.PixelWidth, (double)height / image.PixelHeight);
        var dw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
        var dh = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
        var x = (width - dw) / 2;
        var y = (height - dh) / 2;

        BitmapSource source = image;
        if (dw == image.PixelWidth && dh == image.PixelHeight)
        {
            // 等倍なら補間せずそのまま写す
            if (source.Format != PixelFormats.Pbgra32) source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            var tmp = new byte[dw * dh * 4];
            source.CopyPixels(tmp, dw * 4, 0);
            var data = new ImageIo.PixelData(width, height, new byte[width * height * 4]);
            for (var row = 0; row < dh; row++)
                Buffer.BlockCopy(tmp, row * dw * 4, data.Pixels, ((y + row) * width + x) * 4, dw * 4);
            return data;
        }

        // 縮小・拡大は高品質な補間で描き直す（ピクセル単位で 96dpi として扱う）
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(source, new Rect(x, y, dw, dh));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var pixels = new byte[width * height * 4];
        rtb.CopyPixels(pixels, width * 4, 0);
        return new ImageIo.PixelData(width, height, pixels);
    }
}
