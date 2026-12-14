using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.Paint;

/// <summary>PNG の読み書き。内部は Pbgra32（プリマルチプライド BGRA）で扱う。</summary>
public static class ImageIo
{
    public sealed record PixelData(int Width, int Height, byte[] Pixels)
    {
        public int Stride => Width * 4;
    }

    public static PixelData LoadPbgra(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Pbgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        var data = new PixelData(frame.PixelWidth, frame.PixelHeight, new byte[frame.PixelWidth * frame.PixelHeight * 4]);
        frame.CopyPixels(data.Pixels, data.Stride, 0);
        return data;
    }

    public static void SavePng(BitmapSource source, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        BitmapSource bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bgra));
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp)) encoder.Save(fs);
        File.Move(tmp, path, overwrite: true);
    }

    public static BitmapSource ToBitmap(PixelData data)
    {
        var bmp = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Pbgra32, null, data.Pixels, data.Stride);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// 表示用に PNG を読み込む（ファイルをロックしない）。decodeWidth を指定すると縮小して読む。
    /// </summary>
    public static BitmapImage? LoadForDisplay(string path, int decodeWidth = 0)
    {
        if (!File.Exists(path)) return null;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        if (decodeWidth > 0) img.DecodePixelWidth = decodeWidth;
        img.UriSource = new Uri(path, UriKind.Absolute);
        img.EndInit();
        img.Freeze();
        return img;
    }

    internal static Int32Rect Full(int w, int h) => new(0, 0, w, h);
}
