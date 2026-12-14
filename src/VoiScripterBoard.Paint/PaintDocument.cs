using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiScripterBoard.Paint;

/// <summary>保存・読み込み用のレイヤー情報（ファイルは絶対パス）。</summary>
public sealed record LayerFile(string Name, string Path, double Opacity, bool IsVisible);

/// <summary>
/// 1枚の絵（PICTURE）。レイヤーは下から順に並ぶ。紙は白で、レイヤーは透明から始まる。
/// ストロークは libmypaint で描き、ストローク単位でアンドゥできる。
/// </summary>
public sealed partial class PaintDocument : ObservableObject, IDisposable
{
    [ObservableProperty]
    private int _width;

    [ObservableProperty]
    private int _height;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndo), nameof(CanRedo))]
    private PaintLayer? _activeLayer;

    public ObservableCollection<PaintLayer> Layers { get; } = [];

    public UndoHistory History { get; } = new();

    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;

    /// <summary>レイヤー以外も含めて、開いてから変更があったか。</summary>
    [ObservableProperty]
    private bool _isDirty;

    private PaintLayer? _strokeLayer;
    private Int32Rect _strokeRect = Int32Rect.Empty;

    public PaintDocument(int width, int height)
    {
        _width = width;
        _height = height;
        History.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
        };
    }

    public static PaintDocument CreateBlank(int width, int height)
    {
        var doc = new PaintDocument(width, height);
        doc.AddLayer("線画");
        doc.IsDirty = false;
        return doc;
    }

    /// <summary>保存済みのレイヤー PNG から開く。PNG がキャンバスより小さい／大きい場合は左上基準で収める。</summary>
    public static PaintDocument Load(int width, int height, IReadOnlyList<LayerFile> layers)
    {
        var doc = new PaintDocument(width, height);
        foreach (var lf in layers)
        {
            var layer = new PaintLayer(lf.Name, width, height) { Opacity = lf.Opacity, IsVisible = lf.IsVisible };
            if (File.Exists(lf.Path))
            {
                var px = ImageIo.LoadPbgra(lf.Path);
                var rect = PaintLayer.Clip(new Int32Rect(0, 0, px.Width, px.Height), width, height);
                if (!rect.IsEmpty) layer.Surface.WriteBgra(rect, px.Pixels, px.Stride);
            }
            layer.RefreshAll();
            doc.Layers.Add(layer);
        }
        if (doc.Layers.Count == 0) doc.AddLayer("線画");
        doc.ActiveLayer = doc.Layers[^1];
        doc.IsDirty = false;
        return doc;
    }

    // ---------- ストローク ----------

    /// <summary>
    /// ストロークを (x, y) から始める。libmypaint はリセット直後の点を描かずに位置だけ合わせるが、
    /// 手ぶれ補正（slow_tracking）が前回の位置から補間してしまうため、経過時間を大きくして渡し
    /// 始点がずれないようにする。
    /// </summary>
    public void BeginStroke(MyPaintBrush brush, float x, float y, float pressure = 0f, float xtilt = 0f, float ytilt = 0f)
    {
        if (ActiveLayer is null || !ActiveLayer.IsVisible) return;
        _strokeLayer = ActiveLayer;
        _strokeRect = Int32Rect.Empty;
        _strokeLayer.Surface.Backup();
        brush.BeginStroke();
        _strokeLayer.Surface.StrokeTo(brush, x, y, pressure, xtilt, ytilt, 10.0);
    }

    public bool IsStroking => _strokeLayer is not null;

    public void StrokeTo(MyPaintBrush brush, float x, float y, float pressure, float xtilt, float ytilt, double dtime)
    {
        if (_strokeLayer is null) return;
        var dirty = _strokeLayer.Surface.StrokeTo(brush, x, y, pressure, xtilt, ytilt, dtime);
        if (dirty.IsEmpty) return;
        _strokeRect = Union(_strokeRect, dirty);
        _strokeLayer.Refresh(dirty);
    }

    public void EndStroke()
    {
        var layer = _strokeLayer;
        _strokeLayer = null;
        if (layer is null || _strokeRect.IsEmpty) return;
        var before = layer.Surface.ReadRaw(_strokeRect, fromBackup: true);
        var after = layer.Surface.ReadRaw(_strokeRect, fromBackup: false);
        History.Push(new UndoEntry(layer, _strokeRect, before, after));
        IsDirty = true;
    }

    public void Undo()
    {
        if (IsStroking) return;
        var e = History.TakeUndo();
        if (e is null || !Layers.Contains(e.Layer)) return;
        e.Layer.Surface.WriteRaw(e.Rect, e.Before);
        e.Layer.Refresh(e.Rect);
        IsDirty = true;
    }

    public void Redo()
    {
        if (IsStroking) return;
        var e = History.TakeRedo();
        if (e is null || !Layers.Contains(e.Layer)) return;
        e.Layer.Surface.WriteRaw(e.Rect, e.After);
        e.Layer.Refresh(e.Rect);
        IsDirty = true;
    }

    // ---------- レイヤー ----------

    public PaintLayer AddLayer(string? name = null)
    {
        var layer = new PaintLayer(name ?? $"レイヤー{Layers.Count + 1}", Width, Height);
        var index = ActiveLayer is null ? Layers.Count : Layers.IndexOf(ActiveLayer) + 1;
        Layers.Insert(index, layer);
        ActiveLayer = layer;
        IsDirty = true;
        return layer;
    }

    public void RemoveLayer(PaintLayer layer)
    {
        if (Layers.Count <= 1) return;
        var index = Layers.IndexOf(layer);
        if (index < 0) return;
        Layers.RemoveAt(index);
        History.RemoveLayer(layer);
        layer.Dispose();
        ActiveLayer = Layers[Math.Clamp(index - 1, 0, Layers.Count - 1)];
        IsDirty = true;
    }

    public void MoveLayer(PaintLayer layer, int delta)
    {
        var index = Layers.IndexOf(layer);
        var to = index + delta;
        if (index < 0 || to < 0 || to >= Layers.Count) return;
        Layers.Move(index, to);
        IsDirty = true;
    }

    /// <summary>レイヤーを透明に戻す（アンドゥできる）。</summary>
    public void ClearLayer(PaintLayer layer)
    {
        var rect = new Int32Rect(0, 0, Width, Height);
        layer.Surface.Backup();
        layer.Surface.Clear();
        var before = layer.Surface.ReadRaw(rect, fromBackup: true);
        var after = layer.Surface.ReadRaw(rect, fromBackup: false);
        History.Push(new UndoEntry(layer, rect, before, after));
        layer.RefreshAll();
        IsDirty = true;
    }

    // ---------- キャンバスサイズ ----------

    /// <summary>
    /// キャンバスサイズを変える。anchorX/anchorY は 0（左/上）〜 0.5（中央）〜 1（右/下）で、
    /// 元の絵をどこに寄せるかを表す。アンドゥ履歴は消える。
    /// </summary>
    public void Resize(int newWidth, int newHeight, double anchorX, double anchorY)
    {
        if (newWidth <= 0 || newHeight <= 0) throw new ArgumentOutOfRangeException(nameof(newWidth));
        if (newWidth == Width && newHeight == Height) return;

        var offsetX = (int)Math.Round((newWidth - Width) * anchorX);
        var offsetY = (int)Math.Round((newHeight - Height) * anchorY);

        foreach (var layer in Layers)
        {
            var old = layer.Surface;
            var px = new byte[old.Width * old.Height * 4];
            old.ReadBgra(new Int32Rect(0, 0, old.Width, old.Height), px, old.Width * 4);

            var surface = new MyPaintSurface(newWidth, newHeight);
            // 新しい面に収まる部分だけを書き込む
            var dst = PaintLayer.Clip(new Int32Rect(offsetX, offsetY, old.Width, old.Height), newWidth, newHeight);
            if (!dst.IsEmpty)
            {
                var srcX = dst.X - offsetX;
                var srcY = dst.Y - offsetY;
                var sub = new byte[dst.Width * dst.Height * 4];
                for (var y = 0; y < dst.Height; y++)
                    Buffer.BlockCopy(px, ((srcY + y) * old.Width + srcX) * 4, sub, y * dst.Width * 4, dst.Width * 4);
                surface.WriteBgra(dst, sub, dst.Width * 4);
            }
            layer.Replace(surface);
        }

        Width = newWidth;
        Height = newHeight;
        History.Clear();
        IsDirty = true;
    }

    // ---------- 保存・統合 ----------

    /// <summary>各レイヤーを PNG に保存する。保存したファイルを返す（下から順）。</summary>
    public List<LayerFile> SaveLayers(string directory)
    {
        Directory.CreateDirectory(directory);
        var files = new List<LayerFile>();
        for (var i = 0; i < Layers.Count; i++)
        {
            var layer = Layers[i];
            var path = Path.Combine(directory, $"layer_{i + 1}.png");
            var px = new byte[Width * Height * 4];
            layer.Surface.ReadBgra(new Int32Rect(0, 0, Width, Height), px, Width * 4);
            ImageIo.SavePng(ImageIo.ToBitmap(new ImageIo.PixelData(Width, Height, px)), path);
            files.Add(new LayerFile(layer.Name, path, layer.Opacity, layer.IsVisible));
        }
        // 減ったレイヤーの古いファイルを消す
        for (var i = Layers.Count + 1; File.Exists(Path.Combine(directory, $"layer_{i}.png")); i++)
            File.Delete(Path.Combine(directory, $"layer_{i}.png"));
        return files;
    }

    /// <summary>白い紙の上に見えているレイヤーを重ねた画像（不透明）。</summary>
    public BitmapSource Flatten()
    {
        var n = Width * Height * 4;
        var dst = new byte[n];
        Array.Fill(dst, (byte)255);
        var src = new byte[n];
        foreach (var layer in Layers)
        {
            if (!layer.IsVisible || layer.Opacity <= 0) continue;
            layer.Surface.ReadBgra(new Int32Rect(0, 0, Width, Height), src, Width * 4);
            var op = (int)Math.Round(Math.Clamp(layer.Opacity, 0, 1) * 255);
            for (var i = 0; i < n; i += 4)
            {
                int a = src[i + 3];
                if (a == 0) continue;
                // プリマルチプライドの over 合成（不透明度を掛ける）
                var sa = a * op / 255;
                var inv = 255 - sa;
                dst[i] = (byte)(src[i] * op / 255 + dst[i] * inv / 255);
                dst[i + 1] = (byte)(src[i + 1] * op / 255 + dst[i + 1] * inv / 255);
                dst[i + 2] = (byte)(src[i + 2] * op / 255 + dst[i + 2] * inv / 255);
                dst[i + 3] = 255;
            }
        }
        return ImageIo.ToBitmap(new ImageIo.PixelData(Width, Height, dst));
    }

    private static Int32Rect Union(Int32Rect a, Int32Rect b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        var x0 = Math.Min(a.X, b.X);
        var y0 = Math.Min(a.Y, b.Y);
        var x1 = Math.Max(a.X + a.Width, b.X + b.Width);
        var y1 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public void Dispose()
    {
        foreach (var layer in Layers) layer.Dispose();
        Layers.Clear();
        History.Clear();
    }
}
