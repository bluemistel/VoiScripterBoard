using System.Windows;
using VoiScripterBoard.Paint.Interop;

namespace VoiScripterBoard.Paint;

/// <summary>libmypaint の描画面（1レイヤー分）。ピクセルは Pbgra32 でやり取りする。</summary>
public sealed unsafe class MyPaintSurface : IDisposable
{
    private IntPtr _handle;

    public int Width { get; }
    public int Height { get; }

    internal IntPtr Handle => _handle != IntPtr.Zero ? _handle : throw new ObjectDisposedException(nameof(MyPaintSurface));

    public MyPaintSurface(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        _handle = NativeMethods.vsb_surface_new(width, height);
        if (_handle == IntPtr.Zero) throw new OutOfMemoryException("描画面を作れませんでした。");
        Width = width;
        Height = height;
    }

    public void Clear() => NativeMethods.vsb_surface_clear(Handle);

    public void ReadBgra(Int32Rect rect, IntPtr dst, int stride) =>
        NativeMethods.vsb_surface_read_bgra(Handle, rect.X, rect.Y, rect.Width, rect.Height, (byte*)dst, stride);

    public void ReadBgra(Int32Rect rect, byte[] dst, int stride)
    {
        fixed (byte* p = dst) NativeMethods.vsb_surface_read_bgra(Handle, rect.X, rect.Y, rect.Width, rect.Height, p, stride);
    }

    public void WriteBgra(Int32Rect rect, byte[] src, int stride)
    {
        fixed (byte* p = src) NativeMethods.vsb_surface_write_bgra(Handle, rect.X, rect.Y, rect.Width, rect.Height, p, stride);
    }

    /// <summary>現在の状態をバックアップする（ストロークの直前に呼ぶ）。</summary>
    public void Backup()
    {
        if (NativeMethods.vsb_surface_backup(Handle) == 0) throw new OutOfMemoryException("アンドゥ用のバックアップを作れませんでした。");
    }

    /// <summary>範囲を RGBA16 で取り出す。fromBackup なら直前の Backup() の時点の状態。</summary>
    public ushort[] ReadRaw(Int32Rect rect, bool fromBackup)
    {
        var buf = new ushort[rect.Width * rect.Height * 4];
        fixed (ushort* p = buf)
        {
            if (NativeMethods.vsb_surface_read_raw(Handle, fromBackup ? 1 : 0, rect.X, rect.Y, rect.Width, rect.Height, p) == 0)
                throw new InvalidOperationException("範囲を読み出せませんでした。");
        }
        return buf;
    }

    public void WriteRaw(Int32Rect rect, ushort[] data)
    {
        fixed (ushort* p = data)
        {
            if (NativeMethods.vsb_surface_write_raw(Handle, rect.X, rect.Y, rect.Width, rect.Height, p) == 0)
                throw new InvalidOperationException("範囲を書き戻せませんでした。");
        }
    }

    /// <summary>ストロークを伸ばし、変更された範囲を返す（変更なしなら Empty）。</summary>
    public Int32Rect StrokeTo(MyPaintBrush brush, float x, float y, float pressure, float xtilt, float ytilt, double dtime)
    {
        var dirty = stackalloc int[4];
        NativeMethods.vsb_stroke_to(Handle, brush.Handle, x, y, pressure, xtilt, ytilt, dtime, dirty);
        return dirty[2] > 0 && dirty[3] > 0 ? new Int32Rect(dirty[0], dirty[1], dirty[2], dirty[3]) : Int32Rect.Empty;
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        NativeMethods.vsb_surface_free(_handle);
        _handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~MyPaintSurface()
    {
        if (_handle != IntPtr.Zero) NativeMethods.vsb_surface_free(_handle);
    }
}
