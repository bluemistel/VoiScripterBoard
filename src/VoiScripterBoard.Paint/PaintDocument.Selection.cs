using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.Paint;

/// <summary>
/// 切り取り・コピーした画素。描画面と同じ RGBA16（プリマルチプライド、1.0 = 1&lt;&lt;15）で持つので、
/// アプリの中でのコピー・移動では色が劣化しない。
/// </summary>
public sealed partial class ClipPixels
{
    public const int One = 1 << 15;

    public int Width { get; }
    public int Height { get; }
    public ushort[] Raw { get; }

    public ClipPixels(int width, int height, ushort[] raw)
    {
        if (raw.Length != width * height * 4) throw new ArgumentException("画素の数が大きさと合っていません。", nameof(raw));
        Width = width;
        Height = height;
        Raw = raw;
    }

    /// <summary>Pbgra32 の画像から作る（ほかのソフトからの貼り付け）。</summary>
    public static ClipPixels FromBgra(ImageIo.PixelData px)
    {
        var raw = new ushort[px.Width * px.Height * 4];
        var p = px.Pixels;
        for (var i = 0; i < raw.Length; i += 4)
        {
            raw[i] = (ushort)((p[i + 2] * One + 127) / 255);
            raw[i + 1] = (ushort)((p[i + 1] * One + 127) / 255);
            raw[i + 2] = (ushort)((p[i] * One + 127) / 255);
            raw[i + 3] = (ushort)((p[i + 3] * One + 127) / 255);
        }
        return new ClipPixels(px.Width, px.Height, raw);
    }

    public static ClipPixels FromBitmap(BitmapSource image)
    {
        BitmapSource src = image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var px = new ImageIo.PixelData(src.PixelWidth, src.PixelHeight, new byte[src.PixelWidth * src.PixelHeight * 4]);
        src.CopyPixels(px.Pixels, px.Stride, 0);
        return FromBgra(px);
    }

    /// <summary>Pbgra32 にする（表示・クリップボード用）。</summary>
    public ImageIo.PixelData ToBgra()
    {
        var px = new byte[Width * Height * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = To8(Raw[i + 2]);
            px[i + 1] = To8(Raw[i + 1]);
            px[i + 2] = To8(Raw[i]);
            px[i + 3] = To8(Raw[i + 3]);
        }
        return new ImageIo.PixelData(Width, Height, px);
    }

    private static byte To8(ushort v) => (byte)Math.Min(255, (v * 255 + One / 2) >> 15);

    /// <summary>何も描かれていない（すべて透明）か。</summary>
    public bool IsBlank()
    {
        for (var i = 3; i < Raw.Length; i += 4)
            if (Raw[i] != 0) return false;
        return true;
    }

    /// <summary>width×height に拡大・縮小する。</summary>
    public ClipPixels Scale(int width, int height)
    {
        if (width == Width && height == Height) return this;
        var source = ImageIo.ToBitmap(ToBgra());
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) dc.DrawImage(source, new Rect(0, 0, width, height));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var px = new ImageIo.PixelData(width, height, new byte[width * height * 4]);
        rtb.CopyPixels(px.Pixels, px.Stride, 0);
        return FromBgra(px);
    }
}

/// <summary>
/// 選択範囲を持ち上げた（または貼り付けた）まま、まだレイヤーに置いていない画素。
/// Bounds の位置・大きさに置かれ、Rotation だけ中心で回して、確定するとレイヤーに重ねて描かれる。
/// 確定するまで元の画素（Pixels）は変えないので、何度動かしても劣化しない（反転・90°回転は画素をそのまま入れ替える）。
/// </summary>
public sealed class FloatingSelection
{
    public ClipPixels Pixels { get; private set; }
    /// <summary>置く先のレイヤー。</summary>
    public PaintLayer Layer { get; }
    /// <summary>選択範囲から持ち上げたときの元の範囲（貼り付けなら Empty）。</summary>
    public Int32Rect LiftedFrom { get; }
    /// <summary>キャンバス上の位置と大きさ（回す前）。拡大・縮小すると Pixels の大きさと違う。</summary>
    public Rect Bounds { get; internal set; }
    /// <summary>Bounds の中心で回す角度（度、時計回り）。</summary>
    public double Rotation { get; internal set; }
    /// <summary>反転・回転した（なげなわの形をそのまま動かせない）。</summary>
    public bool IsTransformed { get; private set; }
    /// <summary>表示用。</summary>
    public BitmapSource Bitmap { get; private set; }

    internal FloatingSelection(ClipPixels pixels, PaintLayer layer, Int32Rect liftedFrom, Rect bounds)
    {
        Pixels = pixels;
        Layer = layer;
        LiftedFrom = liftedFrom;
        Bounds = bounds;
        Bitmap = ImageIo.ToBitmap(pixels.ToBgra());
    }

    internal void ReplacePixels(ClipPixels pixels)
    {
        Pixels = pixels;
        Bitmap = ImageIo.ToBitmap(pixels.ToBgra());
        IsTransformed = true;
    }

    internal void MarkTransformed() => IsTransformed = true;

    public bool IsScaled => Math.Abs(Bounds.Width - Pixels.Width) > 0.5 || Math.Abs(Bounds.Height - Pixels.Height) > 0.5;

    public bool IsRotated => Math.Abs(NormalizeAngle(Rotation)) > 0.01;

    public Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);

    /// <summary>-180〜180 度にそろえる。</summary>
    public static double NormalizeAngle(double degrees)
    {
        var a = degrees % 360;
        if (a > 180) a -= 360;
        if (a <= -180) a += 360;
        return a;
    }

    /// <summary>キャンバスの点を、回す前の Bounds の座標に戻す（当たり判定用）。</summary>
    public Point ToLocal(Point p) => Rotate(p, Center, -Rotation);

    /// <summary>回す前の Bounds の座標の点を、キャンバスの点にする。</summary>
    public Point ToCanvas(Point local) => Rotate(local, Center, Rotation);

    public static Point Rotate(Point p, Point center, double degrees)
    {
        if (degrees == 0) return p;
        var r = degrees * Math.PI / 180;
        var (sin, cos) = Math.SinCos(r);
        var dx = p.X - center.X;
        var dy = p.Y - center.Y;
        return new Point(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
    }
}

/// <summary>範囲選択（矩形・なげなわ）、切り取り・コピー・貼り付け、選択範囲の移動・拡大縮小。</summary>
public sealed partial class PaintDocument
{
    /// <summary>選択範囲を囲む矩形。選択していなければ Empty。</summary>
    public Int32Rect SelectionRect { get; private set; } = Int32Rect.Empty;

    /// <summary>なげなわのとき、SelectionRect の中の各画素が選択範囲に入るか（行ごと）。矩形なら null。</summary>
    public bool[]? SelectionMask { get; private set; }

    /// <summary>なげなわの形（表示用。キャンバス座標）。矩形なら null。</summary>
    public IReadOnlyList<Point>? SelectionOutline { get; private set; }

    public bool HasSelection => !SelectionRect.IsEmpty;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private FloatingSelection? _floating;

    public bool IsFloating => Floating is not null;

    /// <summary>選択範囲・浮いている画素の位置が変わった。</summary>
    public event EventHandler? SelectionChanged;

    private void RaiseSelectionChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);

    public void Select(Int32Rect rect)
    {
        rect = PaintLayer.Clip(rect, Width, Height);
        SelectionRect = rect;
        SelectionMask = null;
        SelectionOutline = null;
        RaiseSelectionChanged();
    }

    public void SelectAll() => Select(new Int32Rect(0, 0, Width, Height));

    /// <summary>なげなわ（多角形）で選ぶ。点が少なすぎる・面積がなければ選択を外す。</summary>
    public void SelectPolygon(IReadOnlyList<Point> points)
    {
        var (rect, mask) = PolygonMask(points, Width, Height);
        if (rect.IsEmpty || mask is null)
        {
            Deselect();
            return;
        }
        SelectionRect = rect;
        SelectionMask = mask;
        SelectionOutline = points.ToList();
        RaiseSelectionChanged();
    }

    public void Deselect()
    {
        if (SelectionRect.IsEmpty && SelectionMask is null) return;
        SelectionRect = Int32Rect.Empty;
        SelectionMask = null;
        SelectionOutline = null;
        RaiseSelectionChanged();
    }

    /// <summary>
    /// 多角形の内側（偶奇規則、画素の中心で判定）を、囲む矩形と行ごとのマスクにする。
    /// キャンバスの外は含めない。内側がなければ (Empty, null)。
    /// </summary>
    public static (Int32Rect Rect, bool[]? Mask) PolygonMask(IReadOnlyList<Point> points, int width, int height)
    {
        if (points.Count < 3) return (Int32Rect.Empty, null);
        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        var rect = PaintLayer.Clip(new Int32Rect((int)Math.Floor(minX), (int)Math.Floor(minY),
            (int)Math.Ceiling(maxX) - (int)Math.Floor(minX) + 1, (int)Math.Ceiling(maxY) - (int)Math.Floor(minY) + 1), width, height);
        if (rect.IsEmpty) return (Int32Rect.Empty, null);

        var mask = new bool[rect.Width * rect.Height];
        var xs = new List<double>();
        var any = false;
        for (var row = 0; row < rect.Height; row++)
        {
            var y = rect.Y + row + 0.5;
            xs.Clear();
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var a = points[i];
                var b = points[j];
                if ((a.Y > y) == (b.Y > y)) continue;
                xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
            }
            xs.Sort();
            for (var k = 0; k + 1 < xs.Count; k += 2)
            {
                // 画素の中心 (x + 0.5) が [xs[k], xs[k+1]) に入る画素
                var from = Math.Max(rect.X, (int)Math.Ceiling(xs[k] - 0.5));
                var to = Math.Min(rect.X + rect.Width - 1, (int)Math.Ceiling(xs[k + 1] - 0.5) - 1);
                for (var x = from; x <= to; x++)
                {
                    mask[row * rect.Width + (x - rect.X)] = true;
                    any = true;
                }
            }
        }
        return any ? (rect, mask) : (Int32Rect.Empty, null);
    }

    private bool InMask(int index) => SelectionMask is null || SelectionMask[index];

    /// <summary>選択範囲の中の、今のレイヤーの画素（範囲の外は透明）。選択がなければ null。</summary>
    public ClipPixels? CopySelection()
    {
        if (!HasSelection || ActiveLayer is null || IsStroking) return null;
        var raw = ActiveLayer.Surface.ReadRaw(SelectionRect, fromBackup: false);
        if (SelectionMask is not null)
            for (var i = 0; i < SelectionMask.Length; i++)
                if (!SelectionMask[i]) Array.Clear(raw, i * 4, 4);
        return new ClipPixels(SelectionRect.Width, SelectionRect.Height, raw);
    }

    /// <summary>選択範囲の中を今のレイヤーから消す（元に戻せる）。</summary>
    public void EraseSelection()
    {
        if (!HasSelection || ActiveLayer is not { } layer || IsStroking) return;
        var rect = SelectionRect;
        var before = layer.Surface.ReadRaw(rect, fromBackup: false);
        var after = (ushort[])before.Clone();
        for (var i = 0; i < rect.Width * rect.Height; i++)
            if (InMask(i)) Array.Clear(after, i * 4, 4);
        layer.Surface.WriteRaw(rect, after);
        layer.Refresh(rect);
        History.Push(new UndoEntry(layer, rect, before, after));
        IsDirty = true;
    }

    /// <summary>切り取り = コピーしてから消す。</summary>
    public ClipPixels? CutSelection()
    {
        var copied = CopySelection();
        if (copied is not null) EraseSelection();
        return copied;
    }

    /// <summary>
    /// 選択範囲を今のレイヤーから持ち上げて、動かせるようにする。
    /// keepSource なら元の絵を残す（複製して動かす）。
    /// </summary>
    public bool LiftSelection(bool keepSource = false)
    {
        if (IsFloating || !HasSelection || ActiveLayer is not { IsVisible: true } layer || IsStroking) return false;
        var rect = SelectionRect;
        var pixels = CopySelection()!;
        layer.Surface.Backup();
        if (!keepSource)
        {
            var after = layer.Surface.ReadRaw(rect, fromBackup: false);
            for (var i = 0; i < rect.Width * rect.Height; i++)
                if (InMask(i)) Array.Clear(after, i * 4, 4);
            layer.Surface.WriteRaw(rect, after);
            layer.Refresh(rect);
        }
        Floating = new FloatingSelection(pixels, layer, keepSource ? Int32Rect.Empty : rect, new Rect(rect.X, rect.Y, rect.Width, rect.Height));
        RaiseSelectionChanged();
        return true;
    }

    /// <summary>画素を今のレイヤーの上に浮かせて置く（左上が at）。確定するまで動かせる。</summary>
    public bool PasteFloating(ClipPixels pixels, Point at)
    {
        if (IsStroking || ActiveLayer is not { IsVisible: true } layer) return false;
        if (IsFloating) CommitFloating();
        layer.Surface.Backup();
        Floating = new FloatingSelection(pixels, layer, Int32Rect.Empty, new Rect(Math.Round(at.X), Math.Round(at.Y), pixels.Width, pixels.Height));
        Select(new Int32Rect((int)Floating.Bounds.X, (int)Floating.Bounds.Y, pixels.Width, pixels.Height));
        return true;
    }

    /// <summary>浮いている画素の位置・大きさを変える。</summary>
    public void SetFloatingBounds(Rect bounds)
    {
        if (Floating is null || bounds.Width < 1 || bounds.Height < 1) return;
        Floating.Bounds = bounds;
        RaiseSelectionChanged();
    }

    public void MoveFloating(Vector delta)
    {
        if (Floating is null) return;
        var b = Floating.Bounds;
        SetFloatingBounds(new Rect(b.X + delta.X, b.Y + delta.Y, b.Width, b.Height));
    }

    /// <summary>浮いている画素をレイヤーに描く。持ち上げてから確定までが1回のアンドゥになる。</summary>
    public void CommitFloating()
    {
        if (Floating is not { } f) return;
        Floating = null;
        var layer = f.Layer;
        if (!Layers.Contains(layer))
        {
            RaiseSelectionChanged();
            return;
        }

        var (src, x, y) = Rendered(f);
        var w = src.Width;
        var h = src.Height;

        var dest = PaintLayer.Clip(new Int32Rect(x, y, w, h), Width, Height);
        if (!dest.IsEmpty)
        {
            var dst = layer.Surface.ReadRaw(dest, fromBackup: false);
            for (var row = 0; row < dest.Height; row++)
            {
                var sy = dest.Y - y + row;
                for (var col = 0; col < dest.Width; col++)
                {
                    var sx = dest.X - x + col;
                    var si = (sy * w + sx) * 4;
                    int sa = src.Raw[si + 3];
                    if (sa == 0) continue;
                    var di = (row * dest.Width + col) * 4;
                    var inv = ClipPixels.One - sa;
                    for (var c = 0; c < 4; c++)
                        dst[di + c] = (ushort)Math.Min(ClipPixels.One, src.Raw[si + c] + ((dst[di + c] * inv + ClipPixels.One / 2) >> 15));
                }
            }
            layer.Surface.WriteRaw(dest, dst);
            layer.Refresh(dest);
        }

        var changed = Union(f.LiftedFrom, dest);
        if (!changed.IsEmpty)
        {
            var before = layer.Surface.ReadRaw(changed, fromBackup: true);
            var after = layer.Surface.ReadRaw(changed, fromBackup: false);
            History.Push(new UndoEntry(layer, changed, before, after));
            IsDirty = true;
        }

        // 置いたところを選択範囲にする（なげなわの形は、拡大縮小していなければそのまま動かす）
        if (dest.IsEmpty) Deselect();
        else if (!f.IsScaled && !f.IsTransformed && !f.IsRotated && SelectionMask is not null && f.LiftedFrom.Width == w && f.LiftedFrom.Height == h)
        {
            var dx = x - f.LiftedFrom.X;
            var dy = y - f.LiftedFrom.Y;
            SelectPolygon(SelectionOutline!.Select(p => new Point(p.X + dx, p.Y + dy)).ToList());
        }
        else Select(dest);
    }

    /// <summary>
    /// 浮いている画素を置かずに捨てる（Delete）。持ち上げたときは元の場所が空いたままになる（元に戻せる）。
    /// </summary>
    public void DropFloating()
    {
        if (Floating is not { } f) return;
        Floating = null;
        if (!f.LiftedFrom.IsEmpty && Layers.Contains(f.Layer))
        {
            var before = f.Layer.Surface.ReadRaw(f.LiftedFrom, fromBackup: true);
            var after = f.Layer.Surface.ReadRaw(f.LiftedFrom, fromBackup: false);
            History.Push(new UndoEntry(f.Layer, f.LiftedFrom, before, after));
            IsDirty = true;
        }
        Deselect();
        RaiseSelectionChanged();
    }

    /// <summary>浮いている画素を捨てる。持ち上げたときは元に戻す。</summary>
    public void CancelFloating()
    {
        if (Floating is not { } f) return;
        Floating = null;
        if (!f.LiftedFrom.IsEmpty && Layers.Contains(f.Layer))
        {
            f.Layer.Surface.WriteRaw(f.LiftedFrom, f.Layer.Surface.ReadRaw(f.LiftedFrom, fromBackup: true));
            f.Layer.Refresh(f.LiftedFrom);
        }
        RaiseSelectionChanged();
    }
}
