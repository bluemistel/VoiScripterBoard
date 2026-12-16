using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Ymmp;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Services;

public sealed record YmmpExportResult(string YmmpPath, string ImageFolder, IReadOnlyList<string> Warnings);

/// <summary>
/// 書き出し（カット画像・絵コンテシート・YMM4 プロジェクト）。
/// 描画に WPF を使うので UI スレッド（STA）から呼ぶ。
/// </summary>
public sealed partial class StoryboardExporter(StoryboardProject project, Func<string, string> toAbsolute)
{
    /// <summary>絵コンテシートの1ページ（A4 縦・約 200dpi）。</summary>
    public const int SheetWidth = 1654;
    public const int SheetHeight = 2339;
    public const int CutsPerPage = 5;

    public FontFamily Font { get; init; } = new("M PLUS 1p, Noto Sans JP, Yu Gothic UI, Meiryo UI");

    private ProjectVideoSettings Video => project.Video;

    public static string CutFileName(Cut cut) => $"C{cut.Number:000}.png";

    /// <summary>
    /// 書き出すカットの画像の名前: 「{元の名前}_S{シーン番号}_C{カット番号}.png」。
    /// シーン番号はプロジェクトの中での順（1から）、カット番号は表の CUT と同じ。
    /// </summary>
    public string CutImageFileName(string baseName, Cut cut)
    {
        var scene = project.Scenes.Select((s, i) => (s, i)).FirstOrDefault(x => x.s.Cuts.Contains(cut));
        var sceneNo = scene.s is null ? 0 : scene.i + 1;
        return $"{baseName}_S{sceneNo:00}_C{cut.Number:000}.png";
    }

    // ===================== カット画像 =====================

    /// <summary>各カットを動画サイズの PNG にする（カメラ枠の中を切り出す）。書き出したファイルのパスを返す。</summary>
    public List<string> ExportCutImages(IReadOnlyList<Scene> scenes, string folder, string baseName)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var cut in scenes.SelectMany(s => s.Cuts))
        {
            var path = Path.Combine(folder, CutImageFileName(baseName, cut));
            ImageIo.SavePng(RenderCameraFrame(cut), path);
            files.Add(path);
        }
        return files;
    }

    /// <summary>カメラの開始枠（未設定ならキャンバス中央の最大の 16:9）を動画サイズで描く。</summary>
    public BitmapSource RenderCameraFrame(Cut cut)
    {
        int vw = Video.Width, vh = Video.Height;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, vw, vh));
            FrameRenderer.DrawCut(dc, cut, LoadCanvas(cut), Video, 0, 1);
        }
        return Render(visual, vw, vh);
    }

    /// <summary>プレビューや動画で使う、キャンバス全体の絵（まだ描いていなければ null）。</summary>
    public BitmapSource? LoadCanvasImage(Cut cut) => LoadCanvas(cut);

    // ===================== VoiScripter との交換パッケージ =====================

    /// <summary>
    /// 交換パッケージ（.vsbx）を書き出す。台本の行と、カットの頭の行・カットの絵（カメラ枠の中、動画サイズの PNG）が入る。
    /// 書き出したカットの数を返す。
    /// </summary>
    public int ExportPackage(IReadOnlyList<Scene> scenes, string path, string appVersion)
    {
        var (manifest, files) = Core.Exchange.StoryboardPackage.Build(project, scenes,
            cut => cut.Picture.IsEmpty ? null : EncodePng(RenderCameraFrame(cut)),
            new Core.Exchange.PackageGenerator { App = "VoiScripterBoard", Version = appVersion });
        Core.Exchange.StoryboardPackage.Write(path, manifest, files);
        return manifest.Scenes.Sum(s => s.Cuts.Count);
    }

    private static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    // ===================== YMM4 =====================

    /// <summary>
    /// YMM4 のプロジェクトを書き出す。カットの絵は ymmp の隣の「{名前}_カット画像」フォルダにコピーし、
    /// ymmp からはそのコピーを参照する（あとで絵コンテを直しても YMM4 側は変わらない）。
    /// </summary>
    public YmmpExportResult ExportYmmp(IReadOnlyList<Scene> scenes, string ymmpPath, YmmpExportOptions options)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(ymmpPath))!;
        var imageFolder = Path.Combine(dir, Path.GetFileNameWithoutExtension(ymmpPath) + "_カット画像");
        Directory.CreateDirectory(imageFolder);
        foreach (var old in Directory.EnumerateFiles(imageFolder, "C*.png").Where(f => CutFilePattern().IsMatch(Path.GetFileName(f))))
            File.Delete(old);

        var ymmpScenes = new List<YmmpScene>();
        foreach (var scene in scenes)
        {
            var cuts = new List<YmmpCut>();
            foreach (var cut in scene.Cuts)
            {
                var dest = Path.Combine(imageFolder, CutFileName(cut));
                var src = FlatPath(cut);
                int cw, ch;
                if (src is not null)
                {
                    File.Copy(src, dest, overwrite: true);
                    cw = cut.Picture.CanvasWidth;
                    ch = cut.Picture.CanvasHeight;
                }
                else
                {
                    // まだ描いていないカットは白い画像にしておく（あとで差し替えやすいように1カット1ファイル）
                    ImageIo.SavePng(RenderBlank(Video.Width, Video.Height), dest);
                    cw = Video.Width;
                    ch = Video.Height;
                }
                cuts.Add(new YmmpCut(cut, dest, cw, ch));
            }
            ymmpScenes.Add(new YmmpScene(scene.Name, cuts));
        }

        var result = YmmpWriter.Build(ymmpScenes, Video, options, Path.GetFullPath(ymmpPath));
        YmmpWriter.Save(result.Document, ymmpPath);
        return new YmmpExportResult(ymmpPath, imageFolder, result.Warnings);
    }

    [GeneratedRegex(@"^C\d{3,}\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex CutFilePattern();

    // ===================== 絵コンテシート =====================

    public static int CountSheetPages(IReadOnlyList<Scene> scenes) =>
        scenes.Where(s => s.Cuts.Count > 0).Sum(s => (s.Cuts.Count + CutsPerPage - 1) / CutsPerPage);

    /// <summary>絵コンテシートを PDF にする（1ページ = 画像1枚）。</summary>
    public int ExportSheetPdf(IReadOnlyList<Scene> scenes, string path)
    {
        var pages = new List<SimplePdfWriter.Page>();
        foreach (var page in RenderSheetPages(scenes))
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(page));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            pages.Add(new SimplePdfWriter.Page(ms.ToArray(), page.PixelWidth, page.PixelHeight));
        }
        if (pages.Count == 0) throw new InvalidOperationException("書き出すカットがありません。");
        SimplePdfWriter.Write(path, pages, project.Name);
        return pages.Count;
    }

    /// <summary>絵コンテシートをページごとの PNG にする。</summary>
    public List<string> ExportSheetPngs(IReadOnlyList<Scene> scenes, string folder, string baseName)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        var i = 1;
        foreach (var page in RenderSheetPages(scenes))
        {
            var path = Path.Combine(folder, $"{baseName}_p{i++:00}.png");
            ImageIo.SavePng(page, path);
            files.Add(path);
        }
        return files;
    }

    /// <summary>
    /// 絵コンテシートを1ページずつ描く。日本の絵コンテ用紙と同じく CUT / PICTURE / ACTION / DIALOGUE / TIME の表で、
    /// 1ページ5カット。シーンが変わったらページを改める。
    /// </summary>
    public IEnumerable<BitmapSource> RenderSheetPages(IReadOnlyList<Scene> scenes)
    {
        var total = CountSheetPages(scenes);
        var pageNo = 0;
        long cumulativeMs = 0;
        foreach (var scene in scenes)
        {
            for (var i = 0; i < scene.Cuts.Count; i += CutsPerPage)
            {
                var cuts = scene.Cuts.Skip(i).Take(CutsPerPage).ToList();
                pageNo++;
                var pageMs = cuts.Sum(c => c.TotalMs);
                cumulativeMs += pageMs;
                yield return RenderSheetPage(scene, cuts, pageNo, total, pageMs, cumulativeMs);
            }
        }
    }

    private const double Margin = 72;
    private static readonly double[] ColumnWidths = [96, 584, 330, 360, 140];
    private static readonly string[] ColumnNames = ["CUT", "PICTURE", "ACTION", "DIALOGUE", "TIME"];
    private const double HeaderTop = 172;
    private const double HeaderHeight = 44;
    private const double PictureWidth = 560;
    private const double PicturePad = 12;
    private static double RowHeight => PictureWidth * 9 / 16 + PicturePad * 2;

    private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)));
    private static readonly Brush SubInk = Frozen(new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x6B)));
    private static readonly Brush HeaderFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF1, 0xF2, 0xF2)));
    private static readonly Brush Letterbox = Frozen(new SolidColorBrush(Color.FromRgb(0xE4, 0xE5, 0xE6)));
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), 1.5));
    private static readonly Brush AccentInk = Frozen(new SolidColorBrush(Color.FromRgb(0x00, 0x7B, 0x71)));
    private static readonly Pen EndFramePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x03, 0x7E, 0xC9)), 3) { DashStyle = new DashStyle([4, 3], 0) });
    private static readonly Pen ArrowPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x03, 0x7E, 0xC9)), 3));
    private static readonly Pen FramePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xD3, 0x39, 0x49)), 3) { DashStyle = new DashStyle([4, 3], 0) });

    private BitmapSource RenderSheetPage(Scene scene, List<Cut> cuts, int pageNo, int pageCount, long pageMs, long cumulativeMs)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, SheetWidth, SheetHeight));
            var inner = SheetWidth - Margin * 2;

            // 見出し: プロジェクト名・シーン名・ページ
            DrawText(dc, project.Name, Margin, Margin, inner * 0.7, 0, 34, bold: true);
            DrawText(dc, scene.Name, Margin, Margin + 50, inner * 0.7, 0, 22, brush: SubInk);
            DrawText(dc, $"No. {pageNo} / {pageCount}", Margin, Margin + 4, inner, 0, 22, align: TextAlignment.Right);

            // 表の見出し
            var x = Margin;
            for (var c = 0; c < ColumnWidths.Length; c++)
            {
                var rect = new Rect(x, HeaderTop, ColumnWidths[c], HeaderHeight);
                dc.DrawRectangle(HeaderFill, GridPen, rect);
                DrawText(dc, ColumnNames[c], x, HeaderTop + 9, ColumnWidths[c], 0, 20, bold: true, align: TextAlignment.Center);
                x += ColumnWidths[c];
            }

            // 行（空き行も枠だけ描いて用紙らしくする）
            for (var r = 0; r < CutsPerPage; r++)
            {
                var top = HeaderTop + HeaderHeight + r * RowHeight;
                x = Margin;
                for (var c = 0; c < ColumnWidths.Length; c++)
                {
                    dc.DrawRectangle(null, GridPen, new Rect(x, top, ColumnWidths[c], RowHeight));
                    x += ColumnWidths[c];
                }
                if (r < cuts.Count) DrawCutRow(dc, cuts[r], top);
            }

            // 秒数の合計（このページ・ここまで）
            var footerTop = HeaderTop + HeaderHeight + CutsPerPage * RowHeight + 16;
            DrawText(dc, $"このページ {FormatTime(pageMs)}　　ここまで {FormatTime(cumulativeMs)}", Margin, footerTop, inner, 0, 20, align: TextAlignment.Right);
        }
        return Render(visual, SheetWidth, SheetHeight);
    }

    private void DrawCutRow(DrawingContext dc, Cut cut, double top)
    {
        var x = Margin;
        DrawText(dc, $"C{cut.Number}", x, top + 14, ColumnWidths[0], 0, 26, bold: true, align: TextAlignment.Center);
        x += ColumnWidths[0];

        // PICTURE: キャンバス全体を枠に収め、16:9 でなければカメラ枠を点線で重ねる
        var box = new Rect(x + PicturePad, top + PicturePad, PictureWidth, PictureWidth * 9 / 16);
        var canvas = LoadCanvas(cut, decodeWidth: 1120);
        int cw = cut.Picture.CanvasWidth, ch = cut.Picture.CanvasHeight;
        if (canvas is not null)
        {
            var s = Math.Min(box.Width / cw, box.Height / ch);
            var img = new Rect(box.X + (box.Width - cw * s) / 2, box.Y + (box.Height - ch * s) / 2, cw * s, ch * s);
            if (img.Width < box.Width - 1 || img.Height < box.Height - 1) dc.DrawRectangle(Letterbox, null, box);
            dc.DrawImage(canvas, img);
            var aspect = (double)Video.Width / Video.Height;
            Rect FrameRect(CameraFrame f)
            {
                var fh = f.HeightFor(aspect);
                return new Rect(img.X + (f.Cx - f.Width / 2) * s, img.Y + (f.Cy - fh / 2) * s, f.Width * s, fh * s);
            }
            var camera = cut.Camera;
            if (camera.IsMoving)
            {
                // 開始枠（赤）→ 終了枠（青）。中心を矢印で結ぶ
                var a = FrameRect(camera.Start!.Value);
                var b = FrameRect(camera.End!.Value);
                dc.DrawRectangle(null, FramePen, a);
                dc.DrawRectangle(null, EndFramePen, b);
                DrawArrow(dc, new Point(a.X + a.Width / 2, a.Y + a.Height / 2), new Point(b.X + b.Width / 2, b.Y + b.Height / 2));
            }
            else if (camera.IsSet || Math.Abs((double)cw / ch - aspect) > 0.01)
            {
                dc.DrawRectangle(null, FramePen, FrameRect(camera.Start ?? CameraFraming.DefaultFrame(cw, ch, aspect)));
            }
        }
        dc.DrawRectangle(null, GridPen, box);
        x += ColumnWidths[1];

        const double pad = 12;
        var textHeight = RowHeight - pad * 2;
        DrawText(dc, cut.ActionText, x + pad, top + pad, ColumnWidths[2] - pad * 2, textHeight, 19);
        x += ColumnWidths[2];
        DrawText(dc, cut.DialogueText, x + pad, top + pad, ColumnWidths[3] - pad * 2, textHeight, 19);
        x += ColumnWidths[3];

        // TIME: アプリの表と同じ「分:秒.1/10秒」
        DrawText(dc, CutTiming.Format(cut.TotalMs), x, top + 14, ColumnWidths[4], 0, 26, bold: true, align: TextAlignment.Center);

        // カメラワーク・場面転換（PAN / T.U. / F.I. / O.L. など）
        var notes = DirectionNotes.Describe(cut, Video);
        if (notes.Count > 0)
            DrawText(dc, string.Join("\n", notes), x + 8, top + 60, ColumnWidths[4] - 16, RowHeight - 72, 18, bold: true, brush: AccentInk, align: TextAlignment.Center);
    }

    private static void DrawArrow(DrawingContext dc, Point from, Point to)
    {
        var v = to - from;
        if (v.Length < 8) return;
        dc.DrawLine(ArrowPen, from, to);
        v.Normalize();
        var n = new Vector(-v.Y, v.X);
        const double size = 14;
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(to, true, true);
            g.LineTo(to - v * size + n * size * 0.5, true, false);
            g.LineTo(to - v * size - n * size * 0.5, true, false);
        }
        head.Freeze();
        dc.DrawGeometry(ArrowPen.Brush, null, head);
    }

    private static string FormatTime(long ms) => CutTiming.Format(ms);

    private void DrawText(DrawingContext dc, string text, double x, double y, double maxWidth, double maxHeight, double size,
        bool bold = false, Brush? brush = null, TextAlignment align = TextAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0) return;
        var ft = new FormattedText(text, CultureInfo.GetCultureInfo("ja-JP"), FlowDirection.LeftToRight,
            new Typeface(Font, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            size, brush ?? Ink, 1.0)
        {
            MaxTextWidth = maxWidth,
            TextAlignment = align,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (maxHeight > 0) ft.MaxTextHeight = Math.Max(maxHeight, size * 1.5);
        dc.DrawText(ft, new Point(x, y));
    }

    // ===================== 共通 =====================

    private string? FlatPath(Cut cut)
    {
        if (cut.Picture.FlatFile is not { } rel) return null;
        var path = toAbsolute(rel);
        return File.Exists(path) ? path : null;
    }

    private BitmapSource? LoadCanvas(Cut cut, int decodeWidth = 0)
    {
        var path = FlatPath(cut);
        return path is null ? null : ImageIo.LoadForDisplay(path, decodeWidth);
    }

    private static BitmapSource RenderBlank(int w, int h)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
        return Render(visual, w, h);
    }

    private static BitmapSource Render(Visual visual, int w, int h)
    {
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
