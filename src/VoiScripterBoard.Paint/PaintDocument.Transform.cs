using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.Paint;

public sealed partial class ClipPixels
{
    /// <summary>左右反転（画素をそのまま入れ替えるので劣化しない）。</summary>
    public ClipPixels FlipHorizontal()
    {
        var raw = new ushort[Raw.Length];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                Array.Copy(Raw, (y * Width + x) * 4, raw, (y * Width + (Width - 1 - x)) * 4, 4);
        return new ClipPixels(Width, Height, raw);
    }

    /// <summary>上下反転。</summary>
    public ClipPixels FlipVertical()
    {
        var raw = new ushort[Raw.Length];
        var row = Width * 4;
        for (var y = 0; y < Height; y++) Array.Copy(Raw, y * row, raw, (Height - 1 - y) * row, row);
        return new ClipPixels(Width, Height, raw);
    }

    /// <summary>90° 回す（clockwise なら時計回り）。幅と高さが入れ替わる。</summary>
    public ClipPixels Rotate90(bool clockwise)
    {
        var w = Height;
        var h = Width;
        var raw = new ushort[Raw.Length];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (nx, ny) = clockwise ? (Height - 1 - y, x) : (y, Width - 1 - x);
                Array.Copy(Raw, (y * Width + x) * 4, raw, (ny * w + nx) * 4, 4);
            }
        return new ClipPixels(w, h, raw);
    }

    /// <summary>
    /// bounds の大きさに拡大縮小し、中心で degrees だけ回して描く。描いた画素と、その左上（キャンバスの整数座標）を返す。
    /// </summary>
    public (ClipPixels Pixels, int X, int Y) Transform(Rect bounds, double degrees)
    {
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var corners = new[] { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft }
            .Select(c => FloatingSelection.Rotate(c, center, degrees)).ToList();
        var x0 = (int)Math.Floor(corners.Min(c => c.X));
        var y0 = (int)Math.Floor(corners.Min(c => c.Y));
        var x1 = (int)Math.Ceiling(corners.Max(c => c.X));
        var y1 = (int)Math.Ceiling(corners.Max(c => c.Y));
        var w = Math.Max(1, x1 - x0);
        var h = Math.Max(1, y1 - y0);

        var source = ImageIo.ToBitmap(ToBgra());
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-x0, -y0));
            dc.PushTransform(new RotateTransform(degrees, center.X, center.Y));
            dc.DrawImage(source, bounds);
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var px = new ImageIo.PixelData(w, h, new byte[w * h * 4]);
        rtb.CopyPixels(px.Pixels, px.Stride, 0);
        return (FromBgra(px), x0, y0);
    }
}

/// <summary>選んだ範囲の反転・回転・自由変形と、塗りつぶし。</summary>
public sealed partial class PaintDocument
{
    /// <summary>浮いている画素を、置くときの形（拡大縮小・回転したもの）にする。</summary>
    private static (ClipPixels Pixels, int X, int Y) Rendered(FloatingSelection f)
    {
        if (f.IsRotated) return f.Pixels.Transform(f.Bounds, f.Rotation);
        var x = (int)Math.Round(f.Bounds.X);
        var y = (int)Math.Round(f.Bounds.Y);
        var w = Math.Max(1, (int)Math.Round(f.Bounds.Width));
        var h = Math.Max(1, (int)Math.Round(f.Bounds.Height));
        return (f.IsScaled ? f.Pixels.Scale(w, h) : f.Pixels, x, y);
    }

    /// <summary>
    /// 反転・回転の前に、浮いている画素を用意する。選択範囲があれば持ち上げ、なければ今のレイヤー全体を持ち上げる。
    /// </summary>
    private bool EnsureFloating()
    {
        if (IsFloating) return true;
        if (IsStroking || ActiveLayer is not { IsVisible: true }) return false;
        if (!HasSelection) SelectAll();
        return LiftSelection();
    }

    /// <summary>左右（horizontal）または上下に反転する。</summary>
    public bool FlipFloating(bool horizontal)
    {
        if (!EnsureFloating()) return false;
        var f = Floating!;
        f.ReplacePixels(horizontal ? f.Pixels.FlipHorizontal() : f.Pixels.FlipVertical());
        // 回していたら、反転した見た目に合うよう角度も反対にする
        f.Rotation = FloatingSelection.NormalizeAngle(-f.Rotation);
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>90° 回す。大きさ（Bounds）は中心を変えずに縦横を入れ替える。</summary>
    public bool RotateFloating90(bool clockwise)
    {
        if (!EnsureFloating()) return false;
        var f = Floating!;
        var c = f.Center;
        f.ReplacePixels(f.Pixels.Rotate90(clockwise));
        var w = f.Bounds.Height;
        var h = f.Bounds.Width;
        f.Bounds = new Rect(Math.Round(c.X - w / 2), Math.Round(c.Y - h / 2), w, h);
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>浮いている画素の角度（度、時計回り）を決める。</summary>
    public bool SetFloatingRotation(double degrees)
    {
        if (!EnsureFloating()) return false;
        var f = Floating!;
        f.Rotation = FloatingSelection.NormalizeAngle(degrees);
        f.MarkTransformed();
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>浮いている画素の位置・大きさ・角度をまとめて変える（自由変形）。</summary>
    public void SetFloatingTransform(Rect bounds, double degrees)
    {
        if (Floating is not { } f || bounds.Width < 1 || bounds.Height < 1) return;
        f.Bounds = bounds;
        if (Math.Abs(FloatingSelection.NormalizeAngle(degrees) - f.Rotation) > 1e-9)
        {
            f.Rotation = FloatingSelection.NormalizeAngle(degrees);
            f.MarkTransformed();
        }
        RaiseSelectionChanged();
    }

    // ===================== 塗りつぶし =====================

    /// <summary>
    /// (x, y) から、線で閉じた領域を color で塗る（今のレイヤーに、今ある絵の下へ塗る）。
    /// sampleAllLayers なら見えている全レイヤーの線を境にする。expand だけ外へ広げ、線との隙間を残さない。
    /// 選択範囲があれば、その中だけを塗る。元に戻す1回で戻る。塗ったら true。
    /// </summary>
    public bool Fill(int x, int y, Color color, bool sampleAllLayers = true, int expand = 2, double tolerance = 0.12)
    {
        if (IsFloating) CommitFloating();
        if (IsStroking || ActiveLayer is not { IsVisible: true } layer) return false;
        if (x < 0 || y < 0 || x >= Width || y >= Height) return false;
        if (HasSelection && !InSelectionAt(x, y)) return false;

        var reference = ReferenceImage(sampleAllLayers ? Layers.Where(l => l.IsVisible).ToList() : [layer]);
        var mask = FloodMask(reference, Width, Height, x, y, (int)(tolerance * ClipPixels.One));
        Dilate(mask, Width, Height, expand);
        if (HasSelection)
            for (var i = 0; i < mask.Length; i++)
                if (mask[i] && !InSelectionAt(i % Width, i / Width)) mask[i] = false;

        var bounds = MaskBounds(mask, Width, Height);
        if (bounds.IsEmpty) return false;

        var before = layer.Surface.ReadRaw(bounds, fromBackup: false);
        var after = (ushort[])before.Clone();
        // 塗る色（不透明、プリマルチプライド）
        ushort r = (ushort)((color.R * ClipPixels.One + 127) / 255), g = (ushort)((color.G * ClipPixels.One + 127) / 255), b = (ushort)((color.B * ClipPixels.One + 127) / 255);
        var changed = false;
        for (var row = 0; row < bounds.Height; row++)
        {
            var my = (bounds.Y + row) * Width + bounds.X;
            for (var col = 0; col < bounds.Width; col++)
            {
                if (!mask[my + col]) continue;
                var i = (row * bounds.Width + col) * 4;
                int a = after[i + 3];
                if (a >= ClipPixels.One) continue;
                // 今ある絵の下に塗る（線の縁の半透明を残す）
                var inv = ClipPixels.One - a;
                after[i] = (ushort)Math.Min(ClipPixels.One, after[i] + ((r * inv + ClipPixels.One / 2) >> 15));
                after[i + 1] = (ushort)Math.Min(ClipPixels.One, after[i + 1] + ((g * inv + ClipPixels.One / 2) >> 15));
                after[i + 2] = (ushort)Math.Min(ClipPixels.One, after[i + 2] + ((b * inv + ClipPixels.One / 2) >> 15));
                after[i + 3] = ClipPixels.One;
                changed = true;
            }
        }
        if (!changed) return false;
        layer.Surface.WriteRaw(bounds, after);
        layer.Refresh(bounds);
        History.Push(new UndoEntry(layer, bounds, before, after));
        IsDirty = true;
        return true;
    }

    private bool InSelectionAt(int x, int y)
    {
        var r = SelectionRect;
        if (x < r.X || y < r.Y || x >= r.X + r.Width || y >= r.Y + r.Height) return false;
        return SelectionMask is not { } m || m[(y - r.Y) * r.Width + (x - r.X)];
    }

    /// <summary>境を探すための画像: レイヤーを重ねて白い紙に置いた色（RGB、1.0 = One）。</summary>
    private int[] ReferenceImage(IReadOnlyList<PaintLayer> layers)
    {
        var n = Width * Height;
        var rgb = new int[n * 3];
        Array.Fill(rgb, ClipPixels.One);
        var full = new Int32Rect(0, 0, Width, Height);
        foreach (var layer in layers)
        {
            var raw = layer.Surface.ReadRaw(full, fromBackup: false);
            var op = (int)Math.Round(Math.Clamp(layer.Opacity, 0, 1) * ClipPixels.One);
            for (var i = 0; i < n; i++)
            {
                int a = raw[i * 4 + 3];
                if (a == 0) continue;
                a = (a * op) >> 15;
                var inv = ClipPixels.One - a;
                for (var c = 0; c < 3; c++)
                    rgb[i * 3 + c] = ((raw[i * 4 + c] * op) >> 15) + ((rgb[i * 3 + c] * inv) >> 15);
            }
        }
        return rgb;
    }

    /// <summary>(x, y) の色と近い画素のうち、つながっているもの（4近傍）。</summary>
    public static bool[] FloodMask(int[] rgb, int width, int height, int x, int y, int tolerance)
    {
        var mask = new bool[width * height];
        var seed = y * width + x;
        int r0 = rgb[seed * 3], g0 = rgb[seed * 3 + 1], b0 = rgb[seed * 3 + 2];
        bool Near(int i) =>
            Math.Abs(rgb[i * 3] - r0) <= tolerance && Math.Abs(rgb[i * 3 + 1] - g0) <= tolerance && Math.Abs(rgb[i * 3 + 2] - b0) <= tolerance;

        // 行ごとに左右へ広げる塗りつぶし
        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        while (stack.Count > 0)
        {
            var (px, py) = stack.Pop();
            var row = py * width;
            if (mask[row + px] || !Near(row + px)) continue;
            var left = px;
            while (left > 0 && !mask[row + left - 1] && Near(row + left - 1)) left--;
            var right = px;
            while (right < width - 1 && !mask[row + right + 1] && Near(row + right + 1)) right++;
            for (var i = left; i <= right; i++)
            {
                mask[row + i] = true;
                if (py > 0 && !mask[row - width + i] && Near(row - width + i)) stack.Push((i, py - 1));
                if (py < height - 1 && !mask[row + width + i] && Near(row + width + i)) stack.Push((i, py + 1));
            }
        }
        return mask;
    }

    /// <summary>塗る範囲を radius px だけ外へ広げる（線の縁の下まで塗る）。</summary>
    public static void Dilate(bool[] mask, int width, int height, int radius)
    {
        for (var step = 0; step < radius; step++)
        {
            var src = (bool[])mask.Clone();
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (src[row + x]) continue;
                    if ((x > 0 && src[row + x - 1]) || (x < width - 1 && src[row + x + 1])
                        || (y > 0 && src[row - width + x]) || (y < height - 1 && src[row + width + x]))
                        mask[row + x] = true;
                }
            }
        }
    }

    private static Int32Rect MaskBounds(bool[] mask, int width, int height)
    {
        int x0 = width, y0 = height, x1 = -1, y1 = -1;
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                if (!mask[row + x]) continue;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                y1 = y;
            }
        }
        return x1 < 0 ? Int32Rect.Empty : new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }
}
