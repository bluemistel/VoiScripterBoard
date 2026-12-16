using System.IO;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Storage;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Services;

/// <summary>コピーした絵を、貼り付け先のカットにどう入れるか。</summary>
public enum PicturePasteMode
{
    /// <summary>レイヤーごと複製する（今の絵は消える）。</summary>
    Replace,
    /// <summary>1枚のレイヤーにまとめて、今の絵の一番上に重ねる。</summary>
    Overlay,
    /// <summary>1枚のレイヤーにまとめ、薄くして一番下に敷く（下絵にして上から描き直す）。</summary>
    Underlay,
}

public sealed record PicturePasteOptions(PicturePasteMode Mode, double Opacity = 1.0, bool CopyDirection = false);

/// <summary>
/// コピーした絵。レイヤーの PNG は作業フォルダ内の絶対パスで持つ（絵は描き直すたびに別のファイルに
/// 保存して上書きしないので、コピーしたあとに元のカットを描き直しても、コピーした時点の絵のまま）。
/// </summary>
public sealed record CopiedPicture(
    string Token, int SourceNumber, int CanvasWidth, int CanvasHeight,
    IReadOnlyList<LayerFile> Layers, CameraMove Camera, CutTransition Transition);

/// <summary>取り込んだ画像を、すでに絵があるカットにどう入れるか。</summary>
public enum ImageImportMode
{
    /// <summary>今の絵を捨てて、画像で新しい絵にする。</summary>
    Replace,
    /// <summary>今の絵の一番上に、画像のレイヤーを足す（キャンバスの大きさは変えない）。</summary>
    AddLayer,
}

/// <summary>
/// カットの PICTURE（レイヤー PNG と統合 PNG）の読み書き。
/// 描画ウィンドウと、画像の取り込み（ドロップ・貼り付け）の両方から使う。
/// </summary>
public static class PictureStore
{
    /// <summary>カットの絵を開く。まだ描いていなければ白紙。</summary>
    public static PaintDocument Open(string folder, Cut cut)
    {
        var pic = cut.Picture;
        if (pic.Layers.Count == 0) return PaintDocument.CreateBlank(pic.CanvasWidth, pic.CanvasHeight);
        var files = pic.Layers.Select(l => new LayerFile(l.Name, ToAbsolute(folder, l.File), l.Opacity, l.IsVisible)).ToList();
        return PaintDocument.Load(pic.CanvasWidth, pic.CanvasHeight, files);
    }

    /// <summary>
    /// レイヤーと統合画像を PNG に保存し、カットの PICTURE を更新する。
    /// 前の絵のファイルは上書きせず、新しい版のフォルダに書く（元に戻す・コピーした絵のため）。
    /// 使わなくなった古い版は、ファイルに保存するときに含めないことで消える。
    /// </summary>
    public static void Save(string folder, Cut cut, PaintDocument doc)
    {
        var dir = Path.Combine(ProjectStore.PictureDir(folder, cut), $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        var files = doc.SaveLayers(dir);
        var flatPath = Path.Combine(dir, "flat.png");
        ImageIo.SavePng(doc.Flatten(), flatPath);

        var pic = cut.Picture;
        pic.Layers = files.Select(f => new PictureLayer
        {
            Name = f.Name,
            File = ToRelative(folder, f.Path),
            Opacity = f.Opacity,
            IsVisible = f.IsVisible,
        }).ToList();
        // キャンバスの大きさが変わったら、前の大きさで決めたカメラ枠は意味がなくなるので外す
        if ((pic.CanvasWidth != doc.Width || pic.CanvasHeight != doc.Height) && cut.Camera.IsSet)
            cut.Camera = CameraMove.None;
        pic.CanvasWidth = doc.Width;
        pic.CanvasHeight = doc.Height;
        pic.FlatFile = ToRelative(folder, flatPath);
        pic.Revision++;
    }

    /// <summary>
    /// 画像をカットの絵として取り込む。
    /// 新しい絵にするときは、画面（1920×1080）を覆う大きさを下限に、画像の縦横比と解像度を保ったキャンバスにする。
    /// レイヤーとして足すときは、今のキャンバスに縦横比を保って収める。
    /// </summary>
    public static void Import(string folder, Cut cut, BitmapSource image, string layerName, ImageImportMode mode)
    {
        if (mode == ImageImportMode.AddLayer && !cut.Picture.IsEmpty)
        {
            using var doc = Open(folder, cut);
            doc.AddImageLayer(layerName, ImageImport.Fit(image, doc.Width, doc.Height));
            Save(folder, cut, doc);
            return;
        }

        var (w, h) = ImageImport.CanvasSizeFor(image.PixelWidth, image.PixelHeight, PictureInfo.DefaultWidth, PictureInfo.DefaultHeight);
        using (var doc = PaintDocument.FromImage(image, w, h, layerName))
            Save(folder, cut, doc);
    }

    // ===================== カットの絵のコピーと貼り付け =====================

    /// <summary>カットの絵をコピーする。まだ描いていなければ null。</summary>
    public static CopiedPicture? Copy(string folder, Cut cut)
    {
        var pic = cut.Picture;
        if (pic.IsEmpty || pic.Layers.Count == 0) return null;
        var layers = pic.Layers.Select(l => new LayerFile(l.Name, ToAbsolute(folder, l.File), l.Opacity, l.IsVisible)).ToList();
        return new CopiedPicture(Guid.NewGuid().ToString("N"), cut.Number, pic.CanvasWidth, pic.CanvasHeight, layers, cut.Camera, cut.Transition);
    }

    /// <summary>コピーした絵の PNG がまだ残っているか（別のプロジェクトを開くと作業フォルダごと消える）。</summary>
    public static bool IsAvailable(CopiedPicture copied) => copied.Layers.All(l => File.Exists(l.Path));

    /// <summary>コピーした絵を貼り付ける。</summary>
    public static void Paste(string folder, Cut target, CopiedPicture copied, PicturePasteOptions options)
    {
        using var source = PaintDocument.Load(copied.CanvasWidth, copied.CanvasHeight, copied.Layers);
        var name = $"カット{copied.SourceNumber}";
        var mode = options.Mode;
        if (mode == PicturePasteMode.Overlay && target.Picture.IsEmpty) mode = PicturePasteMode.Replace;

        if (mode == PicturePasteMode.Replace)
        {
            Save(folder, target, source);
            if (options.CopyDirection)
            {
                target.Camera = copied.Camera;
                target.Transition = copied.Transition;
            }
            return;
        }

        var image = ImageIo.ToBitmap(source.Composite(paper: false));
        if (target.Picture.IsEmpty)
        {
            // 下絵だけの新しい絵: 下に薄い下絵、上に描き込み用の空のレイヤー
            using var doc = new PaintDocument(copied.CanvasWidth, copied.CanvasHeight);
            doc.AddImageLayer($"下絵（{name}）", ImageImport.Fit(image, doc.Width, doc.Height), options.Opacity);
            doc.AddLayer("線画");
            Save(folder, target, doc);
            return;
        }

        using (var doc = Open(folder, target))
        {
            var pixels = ImageImport.Fit(image, doc.Width, doc.Height);
            if (mode == PicturePasteMode.Underlay) doc.InsertImageLayer(0, $"下絵（{name}）", pixels, options.Opacity);
            else doc.AddImageLayer(name, pixels, options.Opacity);
            Save(folder, target, doc);
        }
    }

    /// <summary>レイヤー名に使う、画像ファイル名（拡張子なし・長すぎれば切る）。</summary>
    public static string LayerNameFor(string? path)
    {
        var name = string.IsNullOrWhiteSpace(path) ? "" : Path.GetFileNameWithoutExtension(path).Trim();
        if (name.Length == 0) return "画像";
        return name.Length > 24 ? name[..24] + "…" : name;
    }

    private static string ToRelative(string folder, string fullPath) => Path.GetRelativePath(folder, fullPath).Replace('\\', '/');

    private static string ToAbsolute(string folder, string relativePath) => Path.GetFullPath(Path.Combine(folder, relativePath));
}
