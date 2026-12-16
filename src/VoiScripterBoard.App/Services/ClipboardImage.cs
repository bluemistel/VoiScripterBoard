using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Services;

/// <summary>クリップボードやドロップされたデータから画像を取り出す。</summary>
public static class ClipboardImage
{
    public static BitmapSource? TryGet(IDataObject data)
    {
        try
        {
            // 透明を保つため、PNG のデータがあればそちらを使う
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png) return ImageImport.Load(png);
            return data.GetData(DataFormats.Bitmap) as BitmapSource;
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
