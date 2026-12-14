using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Paint;

/// <summary>描画レイヤー。libmypaint の描画面と、表示用の WriteableBitmap を持つ。</summary>
public sealed partial class PaintLayer : ObservableObject, IDisposable
{
    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private double _opacity = 1.0;

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private MyPaintSurface _surface;

    [ObservableProperty]
    private WriteableBitmap _bitmap;

    public PaintLayer(string name, int width, int height)
    {
        _name = name;
        _surface = new MyPaintSurface(width, height);
        _bitmap = CreateBitmap(width, height);
    }

    internal static WriteableBitmap CreateBitmap(int width, int height) =>
        new(width, height, 96, 96, PixelFormats.Pbgra32, null);

    /// <summary>描画面の範囲を表示用ビットマップへ反映する。</summary>
    public void Refresh(Int32Rect rect)
    {
        rect = Clip(rect, Surface.Width, Surface.Height);
        if (rect.IsEmpty || rect.Width == 0 || rect.Height == 0) return;
        Bitmap.Lock();
        try
        {
            var dst = Bitmap.BackBuffer + rect.Y * Bitmap.BackBufferStride + rect.X * 4;
            Surface.ReadBgra(rect, dst, Bitmap.BackBufferStride);
            Bitmap.AddDirtyRect(rect);
        }
        finally
        {
            Bitmap.Unlock();
        }
    }

    public void RefreshAll() => Refresh(new Int32Rect(0, 0, Surface.Width, Surface.Height));

    /// <summary>描画面を差し替える（キャンバスサイズ変更）。古い面は破棄する。</summary>
    internal void Replace(MyPaintSurface surface)
    {
        var old = Surface;
        Surface = surface;
        Bitmap = CreateBitmap(surface.Width, surface.Height);
        old.Dispose();
        RefreshAll();
    }

    internal static Int32Rect Clip(Int32Rect r, int width, int height)
    {
        var x0 = Math.Max(0, r.X);
        var y0 = Math.Max(0, r.Y);
        var x1 = Math.Min(width, r.X + r.Width);
        var y1 = Math.Min(height, r.Y + r.Height);
        return x1 <= x0 || y1 <= y0 ? Int32Rect.Empty : new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public void Dispose() => Surface.Dispose();
}
