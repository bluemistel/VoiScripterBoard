using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// スポイト: 画面全体を撮っておき、画面を覆う透明なウィンドウでクリックを受けて、その位置の色を返す。
/// 座標と撮影は物理ピクセルでそろえる（スレッドを Per-Monitor v2 にして取る）。
/// </summary>
public static class ScreenColorPicker
{
    /// <summary>色を拾う。preview はマウスを動かすたびに呼ばれる。Esc・右クリックでやめたら null。</summary>
    public static Color? Pick(Window owner, Action<Color>? preview = null)
    {
        Snapshot? shot;
        using (PerMonitorScope.Enter())
        {
            shot = Snapshot.Capture();
        }
        if (shot is null) return null;

        Color? result = null;
        var chip = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(3),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.6 },
        };
        var layer = new Canvas();
        layer.Children.Add(chip);
        var overlay = new Window
        {
            Owner = owner,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            // 完全に透明だとクリックが下のウィンドウに抜けるので、ほぼ透明にする
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Left = SystemParameters.VirtualScreenLeft,
            Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth,
            Height = SystemParameters.VirtualScreenHeight,
            Cursor = Cursors.Cross,
            Content = layer,
        };

        Color? ColorAtCursor()
        {
            using (PerMonitorScope.Enter())
            {
                return GetCursorPos(out var pt) ? shot.ColorAt(pt.X, pt.Y) : null;
            }
        }

        overlay.MouseMove += (_, e) =>
        {
            if (ColorAtCursor() is not { } c) return;
            var p = e.GetPosition(layer);
            chip.Background = new SolidColorBrush(c);
            chip.Visibility = Visibility.Visible;
            Canvas.SetLeft(chip, p.X + 14);
            Canvas.SetTop(chip, p.Y + 14);
            preview?.Invoke(c);
        };
        overlay.MouseLeftButtonDown += (_, e) =>
        {
            result = ColorAtCursor();
            e.Handled = true;
            overlay.Close();
        };
        overlay.MouseRightButtonDown += (_, e) => { e.Handled = true; overlay.Close(); };
        overlay.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            overlay.Close();
        };
        overlay.Deactivated += (_, _) =>
        {
            if (overlay.IsVisible) overlay.Close();
        };
        overlay.ShowDialog();
        return result;
    }

    /// <summary>仮想画面全体（すべてのモニター）を撮った画像。</summary>
    private sealed class Snapshot
    {
        private readonly int _left, _top, _width, _height;
        private readonly byte[] _pixels;

        private Snapshot(int left, int top, int width, int height, byte[] pixels)
        {
            _left = left;
            _top = top;
            _width = width;
            _height = height;
            _pixels = pixels;
        }

        public static Snapshot? Capture()
        {
            int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
            if (width <= 0 || height <= 0) return null;
            var screen = GetDC(IntPtr.Zero);
            var mem = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, width, height);
            var old = SelectObject(mem, bitmap);
            try
            {
                if (!BitBlt(mem, 0, 0, width, height, screen, left, top, 0x00CC0020 /* SRCCOPY */)) return null;
                SelectObject(mem, old);
                var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[width * height * 4];
                bgra.CopyPixels(pixels, width * 4, 0);
                return new Snapshot(left, top, width, height, pixels);
            }
            finally
            {
                SelectObject(mem, old);
                DeleteObject(bitmap);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        public Color? ColorAt(int screenX, int screenY)
        {
            int x = screenX - _left, y = screenY - _top;
            if (x < 0 || y < 0 || x >= _width || y >= _height) return null;
            var i = (y * _width + x) * 4;
            return Color.FromRgb(_pixels[i + 2], _pixels[i + 1], _pixels[i]);
        }
    }

    /// <summary>この間だけスレッドの DPI の扱いを Per-Monitor v2 にする（座標・撮影を物理ピクセルにする）。</summary>
    private readonly struct PerMonitorScope : IDisposable
    {
        private readonly IntPtr _previous;

        private PerMonitorScope(IntPtr previous) => _previous = previous;

        public static PerMonitorScope Enter()
        {
            try
            {
                return new PerMonitorScope(SetThreadDpiAwarenessContext(new IntPtr(-4)));
            }
            catch (EntryPointNotFoundException)
            {
                return new PerMonitorScope(IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            if (_previous != IntPtr.Zero) SetThreadDpiAwarenessContext(_previous);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, int rop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);
}
